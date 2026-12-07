using System.Text.Json.Nodes;
using Jabasoft.Brug.App.Diensten;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// Een vraag aan een taalmodel via de broker (via Diensten\Modelvraag), voor
/// ImageFunn: omschrijvingen vertalen naar een Engelse prompt, een beeld laten
/// lezen, een verhaal in scènes laten schrijven. Altijd via de stroomroute:
/// dat is de enige die afbeeldingen aan het model meegeeft. De broker telt de
/// tokens (onder "ImageFunn" met het onderdeel erbij).
///
/// Welk model: het model dat in de broker voor die taak staat (chatModel of
/// beeldModel), op de actieve server, tenzij <c>model</c> een eigen keuze meegeeft.
/// </summary>
public static class Taalvraag
{
    public const string Applicatie = "ImageFunn";

    /// <summary>Een bericht: rol "system" of "user", tekst, en eventueel afbeeldingen (base64).</summary>
    public sealed record Bericht(string Role, string Content, IReadOnlyList<string>? Images = null);

    /// <summary>
    /// Stelt de vraag aan het model voor <paramref name="taak"/> ("chatModel" of "beeldModel"; is beeldModel leeg,
    /// dan het chatmodel). Geeft het antwoord zonder denkblokken, of een fout die zo op het scherm kan.
    /// </summary>
    public static async Task<(string? Antwoord, string? Fout, string Model)> VraagAsync(
        string taak,
        IReadOnlyList<Bericht> berichten,
        string onderdeel,
        double temperatuur = 0.4,
        TimeSpan? limiet = null,
        CancellationToken stop = default,
        string? model = null)
    {
        // Om en om: de beeldservice en het taalmodel passen samen niet in het werkgeheugen.
        await Beeldservice.MaakRuimteVoorTaalmodelAsync().ConfigureAwait(false);

        var instellingen = await BrokerApi.InstellingenAsync().ConfigureAwait(false);
        if (instellingen.Waarde is not { } geheel)
        {
            return (null, $"De broker is niet bereikbaar ({instellingen.Fout}).", "");
        }

        var provider = geheel["provider"]?.GetValue<string>() ?? "LmStudio";
        var sectie = geheel[provider == "Ollama" ? "ollama" : "lmStudio"] as JsonObject;
        var url = sectie?["url"]?.GetValue<string>() ?? "";
        // Een eigen modelkeuze (bijvoorbeeld bij ImageFunn › Prompt) gaat voor het model dat voor de taak is ingesteld.
        model = string.IsNullOrWhiteSpace(model) ? sectie?[taak]?.GetValue<string>() : model;
        if (string.IsNullOrWhiteSpace(model) && taak != "chatModel")
        {
            model = sectie?["chatModel"]?.GetValue<string>();
        }

        if (string.IsNullOrWhiteSpace(model))
        {
            return (null, "Er is geen model voor deze taak ingesteld (Instellingen).", "");
        }

        if (taak == "beeldModel" && model.Contains("embed", StringComparison.OrdinalIgnoreCase))
        {
            return (null, $"{model} is een embeddingmodel en kan geen beelden lezen. Kies een beeldmodel bij Instellingen.", model);
        }

        var uitkomst = await Modelvraag.VraagAsync(
            new Modelvraag.Keuze(provider, url, model),
            berichten.Select(b => new Modelvraag.Bericht(b.Role, b.Content, b.Images)).ToList(),
            Applicatie, onderdeel, temperatuur: temperatuur, limiet: limiet ?? TimeSpan.FromMinutes(5), stop: stop).ConfigureAwait(false);

        // Zoals vroeger: gestopt door de aanroeper is een OperationCanceledException, geen foutmelding.
        stop.ThrowIfCancellationRequested();
        return (uitkomst.Antwoord, uitkomst.Fout, model);
    }

    /// <summary>Haalt &lt;think&gt;…&lt;/think&gt;-blokken weg (zie Modelvraag).</summary>
    public static string ZonderDenken(string antwoord) => Modelvraag.ZonderDenken(antwoord);
}
