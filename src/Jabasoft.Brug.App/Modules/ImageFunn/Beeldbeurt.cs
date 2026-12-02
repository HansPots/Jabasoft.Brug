using System.Net.Http.Json;
using System.Text.Json;
using Jabasoft.Brug.App.Diensten;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// De beurt op de videokaart die de Brug bij de broker vraagt voordat de beeldservice aan de slag gaat (zie
/// Jabasoft.Broker BeeldBeurten). Zo staan beeldopdrachten in Nu bezig, wachten ze op ander werk (ook een open
/// ComfyUI-werkplaats) en komt er geen taalmodel tussendoor.
/// </summary>
public static class Beeldbeurt
{
    private static readonly TimeSpan Peilen = TimeSpan.FromSeconds(1);

    private static readonly HttpClient Http = new() { BaseAddress = new Uri(BrokerApi.BasisUrl), Timeout = TimeSpan.FromSeconds(20) };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Stand(string Id, string Status, long WachtrijId, int Plek, string? Fout);

    /// <summary>
    /// Vraagt een beurt en wacht tot hij er is. Geeft het id terug; gooit een <see cref="BeeldserviceFout"/> als de
    /// broker niet meedoet, de beurt geannuleerd wordt of <paramref name="stop"/> afgaat.
    /// </summary>
    public static async Task<string> WachtAsync(string onderdeel, string model, IProgress<string>? melding, CancellationToken stop)
    {
        melding?.Report("Opdracht naar de broker…");
        Stand stand;
        try
        {
            using var antwoord = await Http.PostAsJsonAsync("/api/beurt", new { applicatie = "Brug", onderdeel, model }, Json).ConfigureAwait(false);
            if (antwoord.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                throw new BeeldserviceFout("De broker kent nog geen beurten voor beelden. Start de nieuwe versie van de broker.");
            }

            antwoord.EnsureSuccessStatusCode();
            stand = await antwoord.Content.ReadFromJsonAsync<Stand>(Json).ConfigureAwait(false)
                    ?? throw new BeeldserviceFout("De broker gaf geen beurt terug.");
        }
        catch (Exception fout) when (fout is HttpRequestException or TaskCanceledException or JsonException)
        {
            throw new BeeldserviceFout("De broker is niet bereikbaar. Beelden lopen via de broker: start hem en probeer het opnieuw.", fout);
        }

        var gemist = 0;
        while (stand.Status == "wachtend")
        {
            melding?.Report(stand.Plek > 0
                ? $"Wacht op de videokaart · plek {stand.Plek} (zie Nu bezig)…"
                : "Wacht op de videokaart (zie Nu bezig)…");
            try
            {
                await Task.Delay(Peilen, stop).ConfigureAwait(false);
                stand = await Http.GetFromJsonAsync<Stand>($"/api/beurt/{stand.Id}", Json, stop).ConfigureAwait(false)
                        ?? throw new BeeldserviceFout("De broker gaf geen stand terug.");
                gemist = 0;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                await KlaarAsync(stand.Id).ConfigureAwait(false);
                throw new BeeldserviceFout("Gestopt.");
            }
            catch (Exception fout) when (fout is HttpRequestException or TaskCanceledException or JsonException)
            {
                if (++gemist >= 5 || fout is HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound })
                {
                    throw new BeeldserviceFout("De broker is tijdens het wachten weggevallen. Probeer het opnieuw.", fout);
                }
            }
        }

        if (stand.Status != "bezig")
        {
            throw new BeeldserviceFout(stand.Fout ?? "De broker gaf de beurt niet.");
        }

        if (stop.IsCancellationRequested)
        {
            await KlaarAsync(stand.Id).ConfigureAwait(false);
            throw new BeeldserviceFout("Gestopt.");
        }

        return stand.Id;
    }

    /// <summary>
    /// De opdracht staat bij de beeldservice: vanaf nu volgt de broker hem en geeft hij zelf de beurt terug. False als
    /// de beurt intussen vervallen is (geannuleerd in Nu bezig terwijl de service startte): dan moet de opdracht stoppen.
    /// </summary>
    public static async Task<bool> MeldOpdrachtAsync(string beurt, string jobId)
    {
        try
        {
            using var antwoord = await Http.PostAsJsonAsync($"/api/beurt/{beurt}/opdracht", new { jobId }, Json).ConfigureAwait(false);
            if (!antwoord.IsSuccessStatusCode)
            {
                App.AppLog.Schrijf("imagefunn", "De beurt bij de broker is vervallen: de beeldopdracht wordt gestopt.");
                return false;
            }
        }
        catch (Exception fout) when (fout is HttpRequestException or TaskCanceledException)
        {
            // De opdracht loopt al; zonder broker valt er niets te melden.
            App.AppLog.Schrijf("imagefunn", $"Opdracht niet aan de broker gemeld: {fout.Message}");
        }

        return true;
    }

    /// <summary>Toch niet gestart: de beurt teruggeven.</summary>
    public static async Task KlaarAsync(string beurt)
    {
        try
        {
            using var _ = await Http.PostAsync($"/api/beurt/{beurt}/klaar", null).ConfigureAwait(false);
        }
        catch (Exception fout) when (fout is HttpRequestException or TaskCanceledException)
        {
            // De broker laat een beurt zonder opdracht vanzelf vervallen.
        }
    }
}
