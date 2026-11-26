using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jabasoft.Brug.App.Diensten;
using Jabasoft.Brug.App.Modules.AiStudio.Analyse;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>
/// De zoekindex van AI Studio in de broker (/api/search/index en /api/search/semantic): elk tekstbestand van het
/// project als één vector van het embeddingmodel. Bijwerken stuurt het hele project; de broker embedt alleen wat
/// veranderde en haalt verdwenen bestanden eruit (RemoveMissing). Welk model en welke server: zoals ingesteld in
/// Broker › Instellingen (zoekProvider, embedModel).
/// </summary>
public static class Zoekindex
{
    /// <summary>Wat er in het tokenoverzicht als aanroeper staat.</summary>
    public const string Applicatie = "AI Studio";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(30) };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Het embeddingmodel van de zoekserver, of een reden waarom er geen is.</summary>
    public sealed record Zoekmodel(string Provider, string ServerUrl, string Model);

    public sealed record Uitslag(bool Gelukt, int Opnieuw, int Ongewijzigd, int Overgeslagen, int Verwijderd, string? Fout);

    public sealed record Treffer(string Pad, double Score, bool HaaltGrens);

    /// <summary>Het ingestelde embeddingmodel; null met een reden als de broker weg is of er geen model is.</summary>
    public static async Task<(Zoekmodel? Model, string? Fout)> ModelAsync()
    {
        var instellingen = await BrokerApi.InstellingenAsync();
        if (instellingen.Waarde is not { } geheel)
        {
            return (null, "De broker is niet bereikbaar.");
        }

        var provider = geheel["zoekProvider"]?.GetValue<string>() ?? geheel["provider"]?.GetValue<string>() ?? "LmStudio";
        var sectie = geheel[provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase) ? "ollama" : "lmStudio"];
        var url = sectie?["url"]?.GetValue<string>() ?? "";
        var model = sectie?["embedModel"]?.GetValue<string>() ?? "";
        return string.IsNullOrWhiteSpace(model)
            ? (null, "Er staat nog geen embeddingmodel ingesteld (Broker › Instellingen, Zoeken).")
            : (new Zoekmodel(provider, url, model), null);
    }

    /// <summary>Werkt de index van dit project bij. Leest alle tekstbestanden (zie Projectbestanden) en stuurt ze naar de broker.</summary>
    public static async Task<Uitslag> BijwerkenAsync(string projectPad)
    {
        var (model, fout) = await ModelAsync();
        if (model is null)
        {
            return new Uitslag(false, 0, 0, 0, 0, fout);
        }

        try
        {
            var bestanden = await Task.Run(() => Projectbestanden.Lees(projectPad).Select(b => new { path = b.Pad, content = b.Inhoud }).ToList());
            using var antwoord = await Http.PostAsJsonAsync($"{BrokerApi.BasisUrl}/api/search/index", new
            {
                provider = model.Provider,
                serverUrl = model.ServerUrl,
                model = model.Model,
                project = projectPad,
                files = bestanden,
                application = Applicatie,
                removeMissing = true,
            }, Json);
            var lijf = await antwoord.Content.ReadFromJsonAsync<IndexAntwoord>(Json);
            return lijf is { Success: true }
                ? new Uitslag(true, lijf.Indexed, lijf.Unchanged, lijf.Skipped, lijf.Removed, null)
                : new Uitslag(false, 0, 0, 0, 0, lijf?.ErrorMessage ?? $"De broker gaf {(int)antwoord.StatusCode}.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new Uitslag(false, 0, 0, 0, 0, $"Indexeren mislukt: {e.Message}");
        }
    }

    /// <summary>Zoekt op betekenis; geeft de treffers of een reden.</summary>
    public static async Task<(List<Treffer> Treffers, string? Fout)> ZoekAsync(string projectPad, string vraag, int maximaal)
    {
        var (model, fout) = await ModelAsync();
        if (model is null)
        {
            return ([], fout);
        }

        try
        {
            using var antwoord = await Http.PostAsJsonAsync($"{BrokerApi.BasisUrl}/api/search/semantic", new
            {
                provider = model.Provider,
                serverUrl = model.ServerUrl,
                model = model.Model,
                project = projectPad,
                query = vraag,
                application = Applicatie,
                maxResults = maximaal,
            }, Json);
            var lijf = await antwoord.Content.ReadFromJsonAsync<ZoekAntwoord>(Json);
            return lijf is { Success: true }
                ? (lijf.Hits.Select(h => new Treffer(h.FilePath, h.Score, h.MeetsThreshold)).ToList(), null)
                : ([], lijf?.ErrorMessage ?? $"De broker gaf {(int)antwoord.StatusCode}.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            return ([], $"Zoeken op betekenis mislukt: {e.Message}");
        }
    }

    private sealed class IndexAntwoord
    {
        [JsonPropertyName("success")] public bool Success { get; set; }
        [JsonPropertyName("indexed")] public int Indexed { get; set; }
        [JsonPropertyName("skipped")] public int Skipped { get; set; }
        [JsonPropertyName("unchanged")] public int Unchanged { get; set; }
        [JsonPropertyName("removed")] public int Removed { get; set; }
        [JsonPropertyName("errorMessage")] public string? ErrorMessage { get; set; }
    }

    private sealed class ZoekAntwoord
    {
        [JsonPropertyName("success")] public bool Success { get; set; }
        [JsonPropertyName("hits")] public List<Hit> Hits { get; set; } = [];
        [JsonPropertyName("errorMessage")] public string? ErrorMessage { get; set; }
    }

    private sealed class Hit
    {
        [JsonPropertyName("filePath")] public string FilePath { get; set; } = "";
        [JsonPropertyName("score")] public double Score { get; set; }
        [JsonPropertyName("meetsThreshold")] public bool MeetsThreshold { get; set; }
    }
}
