using System.Net.Http.Json;
using System.Text.Json;

namespace Jabasoft.Brug.App.Diensten;

/// <summary>Hoe het met ComfyUI staat volgens de broker (GET /api/comfy/status).</summary>
public sealed record ComfyStatus(
    bool Draait,
    bool GestartDoorBroker,
    bool WerkplaatsOpen,
    DateTimeOffset? WerkplaatsSinds,
    DateTimeOffset? LaatsteActiviteit,
    bool BuitenomBezig,
    bool DraaitBuitenom,
    int LopendeTaken,
    string Adres,
    string Map);

/// <summary>Een ComfyUI-taak bij de broker (GET /api/comfy/taak/{id}).</summary>
public sealed record ComfyTaak(
    string Id,
    string Werkstroom,
    string Status,
    string Stand,
    double? Voortgang,
    List<string> Bestanden,
    string? Fout,
    long? WachtrijId,
    DateTimeOffset Aangemeld,
    DateTimeOffset? Gestart,
    DateTimeOffset? Afgerond)
{
    public bool IsKlaar => Status == "klaar";

    public bool IsAfgelopen => Status is "klaar" or "mislukt" or "geannuleerd";
}

/// <summary>
/// ComfyUI via de broker (zie Jabasoft.Broker ComfyBeheer): de Brug praat nooit rechtstreeks met ComfyUI, zodat de
/// broker de videokaart kan regelen. Taken (een werkstroom met invoer), de status, en de werkplaats (de gebruiker
/// werkt zelf in de ComfyUI-app terwijl de broker de kaart vasthoudt).
/// </summary>
public static class ComfyApi
{
    private static readonly HttpClient Http = new() { BaseAddress = new Uri(BrokerApi.BasisUrl), Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>Werkplaats openen wacht op de beurt en het opstarten van ComfyUI: dat kan minuten duren.</summary>
    private static readonly HttpClient Lang = new() { BaseAddress = new Uri(BrokerApi.BasisUrl), Timeout = TimeSpan.FromMinutes(10) };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Task<Meting<ComfyStatus>> StatusAsync() => MeetAsync(() => Http.GetFromJsonAsync<ComfyStatus>("/api/comfy/status", Json));

    /// <summary>Start een taak; gooit een fout met de melding van de broker als hij niet aangenomen wordt.</summary>
    public static async Task<ComfyTaak> StartAsync(string werkstroom, IReadOnlyDictionary<string, object?> invoer, string onderdeel)
    {
        using var antwoord = await Http.PostAsJsonAsync("/api/comfy/taak", new
        {
            werkstroom,
            invoer,
            applicatie = "Brug",
            onderdeel,
        }, Json);
        if (!antwoord.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"De broker nam de ComfyUI-taak niet aan: {(await antwoord.Content.ReadAsStringAsync()).Trim()}");
        }

        return await antwoord.Content.ReadFromJsonAsync<ComfyTaak>(Json)
               ?? throw new InvalidOperationException("De broker gaf geen taak terug.");
    }

    public static async Task<ComfyTaak> TaakAsync(string id) =>
        await Http.GetFromJsonAsync<ComfyTaak>($"/api/comfy/taak/{id}", Json)
        ?? throw new InvalidOperationException("De broker kent deze taak niet (meer).");

    public static async Task<bool> AnnuleerAsync(string id)
    {
        try
        {
            using var antwoord = await Http.PostAsync($"/api/comfy/taak/{id}/annuleren", null);
            return antwoord.IsSuccessStatusCode;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Opent de werkplaats en geeft het adres van de ComfyUI-app, of een foutmelding.</summary>
    public static async Task<(string? Adres, string? Fout)> OpenWerkplaatsAsync()
    {
        try
        {
            using var antwoord = await Lang.PostAsync("/api/comfy/werkplaats/openen", null);
            var tekst = await antwoord.Content.ReadAsStringAsync();
            if (!antwoord.IsSuccessStatusCode)
            {
                using var fout = JsonDocument.Parse(tekst);
                return (null, fout.RootElement.TryGetProperty("detail", out var d) ? d.GetString() : tekst);
            }

            using var doc = JsonDocument.Parse(tekst);
            return (doc.RootElement.GetProperty("adres").GetString(), null);
        }
        catch (Exception fout) when (fout is HttpRequestException or TaskCanceledException or JsonException)
        {
            return (null, $"De broker is niet bereikbaar ({fout.Message}).");
        }
    }

    public static async Task<bool> SluitWerkplaatsAsync()
    {
        try
        {
            using var antwoord = await Http.PostAsync("/api/comfy/werkplaats/sluiten", null);
            return antwoord.IsSuccessStatusCode;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static async Task<Meting<T>> MeetAsync<T>(Func<Task<T?>> werk)
    {
        var klok = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            return new Meting<T>(await werk(), klok.Elapsed, null);
        }
        catch (Exception fout) when (fout is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new Meting<T>(default, klok.Elapsed, fout is HttpRequestException { StatusCode: { } code }
                ? $"de broker gaf een fout ({(int)code})"
                : "de broker is niet bereikbaar");
        }
    }
}
