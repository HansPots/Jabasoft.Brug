using System.Text.Json;
using Jabasoft.Brug.App.Data;
using Microsoft.Data.SqlClient;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>Een meetvraag: de vraag en de bestanden die er echt bij horen (relatief aan de projectmap).</summary>
public sealed record Meetvraag(int Id, string Vraag, IReadOnlyList<string> Bestanden, bool Nagekeken);

/// <summary>De uitslag van één meetvraag: welke verwachte bestanden waar terechtkwamen.</summary>
public sealed record Vraaguitslag(
    string Vraag, IReadOnlyList<string> Verwacht, IReadOnlyList<string> EersteRonde, IReadOnlyList<string> Context,
    IReadOnlyList<int> Rangen, double ScoreEersteRonde, double ScoreContext, double ScoreTop10, double Rr);

/// <summary>Eén meting over alle meetvragen van een project.</summary>
public sealed record Meetronde(
    int Id, DateTime Datum, string Embeddingmodel, int Vragen, int Nagekeken,
    double EersteRonde, double Context, double Top10, double Mrr, IReadOnlyList<Vraaguitslag> Details);

/// <summary>
/// De zoek-meetlat van AI Studio: meet hoe goed het zoeken de juiste bestanden vindt, met vragen waarvan vaststaat
/// welke bestanden erbij horen. Elke vraag gaat door precies hetzelfde zoeken als de Assistent
/// (<see cref="Projectgesprek.ContextVoorAsync"/>). Vier maten, elk gemiddeld over de vragen:
/// <list type="bullet">
/// <item>Eerste ronde: welk deel van de juiste bestanden in de eerste ronde meegaat (meestal de beste drie).</item>
/// <item>Context: welk deel in de hele context staat (hoogstens zes, met de extra rondes).</item>
/// <item>Top 10: welk deel het embeddingmodel zelf bij de beste tien zet, los van de grenzen van de Assistent.</item>
/// <item>MRR: 1 gedeeld door de plek van het eerste juiste bestand in die top 10 (1 = bovenaan, 0 = er niet in).</item>
/// </list>
/// Zo zie je of een verandering aan het zoeken (een ander model, bestanden in stukken) echt beter is.
/// </summary>
public static class Meetlat
{
    private const int Diepte = 10;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<List<Meetvraag>> VragenAsync(string project)
    {
        var vragen = new List<Meetvraag>();
        if (!BrugDatabase.Beschikbaar)
        {
            return vragen;
        }

        try
        {
            await using var verbinding = new SqlConnection(BrugDatabase.Verbinding);
            await verbinding.OpenAsync();
            await using var opdracht = new SqlCommand(
                "SELECT Id, Vraag, Bestanden, Nagekeken FROM aistudio.Meetvragen WHERE Project = @project ORDER BY Id", verbinding);
            opdracht.Parameters.AddWithValue("@project", project);
            await using var lezer = await opdracht.ExecuteReaderAsync();
            while (await lezer.ReadAsync())
            {
                vragen.Add(new Meetvraag(lezer.GetInt32(0), lezer.GetString(1), Regels(lezer.GetString(2)), lezer.GetBoolean(3)));
            }
        }
        catch (SqlException fout)
        {
            App.AppLog.Schrijf("aistudio", $"Meetvragen lezen mislukt: {fout.Message}");
        }

        return vragen;
    }

    /// <summary>Nieuw (id 0) of bijwerken. Geeft het id terug, of null als het niet lukte.</summary>
    public static async Task<int?> BewaarAsync(string project, Meetvraag vraag)
    {
        if (!BrugDatabase.Beschikbaar)
        {
            return null;
        }

        try
        {
            await using var verbinding = new SqlConnection(BrugDatabase.Verbinding);
            await verbinding.OpenAsync();
            await using var opdracht = new SqlCommand(vraag.Id == 0
                ? "INSERT INTO aistudio.Meetvragen (Project, Vraag, Bestanden, Nagekeken) OUTPUT INSERTED.Id VALUES (@project, @vraag, @bestanden, @nagekeken)"
                : "UPDATE aistudio.Meetvragen SET Vraag = @vraag, Bestanden = @bestanden, Nagekeken = @nagekeken OUTPUT INSERTED.Id WHERE Id = @id AND Project = @project",
                verbinding);
            opdracht.Parameters.AddWithValue("@id", vraag.Id);
            opdracht.Parameters.AddWithValue("@project", project);
            opdracht.Parameters.AddWithValue("@vraag", vraag.Vraag.Trim());
            opdracht.Parameters.AddWithValue("@bestanden", string.Join("\n", vraag.Bestanden));
            opdracht.Parameters.AddWithValue("@nagekeken", vraag.Nagekeken);
            return await opdracht.ExecuteScalarAsync() is int id ? id : null;
        }
        catch (SqlException fout)
        {
            App.AppLog.Schrijf("aistudio", $"Meetvraag bewaren mislukt: {fout.Message}");
            return null;
        }
    }

    public static async Task VerwijderAsync(int id)
    {
        if (!BrugDatabase.Beschikbaar)
        {
            return;
        }

        try
        {
            await using var verbinding = new SqlConnection(BrugDatabase.Verbinding);
            await verbinding.OpenAsync();
            await using var opdracht = new SqlCommand("DELETE FROM aistudio.Meetvragen WHERE Id = @id", verbinding);
            opdracht.Parameters.AddWithValue("@id", id);
            await opdracht.ExecuteNonQueryAsync();
        }
        catch (SqlException fout)
        {
            App.AppLog.Schrijf("aistudio", $"Meetvraag verwijderen mislukt: {fout.Message}");
        }
    }

    /// <summary>De laatste meetrondes van dit project, nieuwste eerst.</summary>
    public static async Task<List<Meetronde>> RondesAsync(string project, int aantal = 20)
    {
        var rondes = new List<Meetronde>();
        if (!BrugDatabase.Beschikbaar)
        {
            return rondes;
        }

        try
        {
            await using var verbinding = new SqlConnection(BrugDatabase.Verbinding);
            await verbinding.OpenAsync();
            await using var opdracht = new SqlCommand($"""
                SELECT TOP ({aantal}) Id, CreatedAtUtc, Embeddingmodel, Vragen, Nagekeken, EersteRonde, Context, Top10, Mrr, Details
                FROM aistudio.Meetrondes WHERE Project = @project ORDER BY CreatedAtUtc DESC
                """, verbinding);
            opdracht.Parameters.AddWithValue("@project", project);
            await using var lezer = await opdracht.ExecuteReaderAsync();
            while (await lezer.ReadAsync())
            {
                List<Vraaguitslag> details;
                try
                {
                    details = JsonSerializer.Deserialize<List<Vraaguitslag>>(lezer.GetString(9), Json) ?? [];
                }
                catch (JsonException)
                {
                    details = [];
                }

                rondes.Add(new Meetronde(lezer.GetInt32(0), DateTime.SpecifyKind(lezer.GetDateTime(1), DateTimeKind.Utc), lezer.GetString(2),
                    lezer.GetInt32(3), lezer.GetInt32(4), lezer.GetDouble(5), lezer.GetDouble(6), lezer.GetDouble(7), lezer.GetDouble(8), details));
            }
        }
        catch (SqlException fout)
        {
            App.AppLog.Schrijf("aistudio", $"Meetrondes lezen mislukt: {fout.Message}");
        }

        return rondes;
    }

    /// <summary>
    /// Meet alle meetvragen van dit project en bewaart de ronde. Werkt eerst de zoekindex bij, zodat er gemeten wordt
    /// op wat er nu in het project staat. Null met een reden als er niet gemeten kon worden.
    /// </summary>
    public static async Task<(Meetronde? Ronde, string? Fout)> MeetAsync(string project, Action<string> meld, CancellationToken stop = default)
    {
        var vragen = await VragenAsync(project);
        if (vragen.Count == 0)
        {
            return (null, "Er zijn nog geen meetvragen voor dit project.");
        }

        var (model, modelFout) = await Zoekindex.ModelAsync();
        if (model is null)
        {
            return (null, modelFout);
        }

        meld("Zoekindex bijwerken…");
        var index = await Zoekindex.BijwerkenAsync(project);
        if (!index.Gelukt)
        {
            return (null, $"De zoekindex kon niet bijgewerkt worden: {index.Fout}");
        }

        var wortel = Path.GetDirectoryName(project) ?? project;
        var uitslagen = new List<Vraaguitslag>();
        for (var i = 0; i < vragen.Count; i++)
        {
            stop.ThrowIfCancellationRequested();
            var vraag = vragen[i];
            meld($"Vraag {i + 1} van {vragen.Count}: {Kort(vraag.Vraag)}");
            var verwacht = vraag.Bestanden.Select(b => Path.GetFullPath(Path.Combine(wortel, b))).ToList();

            // Elke vraag met een nieuw gesprek: geen vorige vraag die de zoektekst kleurt.
            var (context, eersteRonde) = await new Projectgesprek().ContextVoorAsync(project, vraag.Vraag);
            var (treffers, _) = await Zoekindex.ZoekAsync(project, vraag.Vraag, Diepte);
            var top = treffers.OrderByDescending(t => t.Score).Select(t => t.Pad).ToList();

            var eerste = context.Take(eersteRonde).ToList();
            var rangen = verwacht.Select(v => top.FindIndex(p => Gelijk(p, v)) + 1).ToList();
            var beste = rangen.Where(r => r > 0).DefaultIfEmpty(0).Min();
            uitslagen.Add(new Vraaguitslag(
                vraag.Vraag,
                vraag.Bestanden,
                [.. eerste.Select(p => Path.GetRelativePath(wortel, p))],
                [.. context.Select(p => Path.GetRelativePath(wortel, p))],
                rangen,
                Deel(verwacht, eerste),
                Deel(verwacht, context),
                Deel(verwacht, top),
                beste > 0 ? 1.0 / beste : 0));
        }

        var ronde = new Meetronde(0, DateTime.UtcNow, model.Model, vragen.Count, vragen.Count(v => v.Nagekeken),
            uitslagen.Average(u => u.ScoreEersteRonde), uitslagen.Average(u => u.ScoreContext),
            uitslagen.Average(u => u.ScoreTop10), uitslagen.Average(u => u.Rr), uitslagen);
        var id = await BewaarRondeAsync(project, ronde);
        App.AppLog.Schrijf("aistudio", $"Meetlat {Path.GetFileName(project)} ({model.Model}): eerste ronde {ronde.EersteRonde:P0}, context {ronde.Context:P0}, top 10 {ronde.Top10:P0}, MRR {ronde.Mrr:0.00}");
        return (ronde with { Id = id ?? 0 }, null);
    }

    private static async Task<int?> BewaarRondeAsync(string project, Meetronde ronde)
    {
        if (!BrugDatabase.Beschikbaar)
        {
            return null;
        }

        try
        {
            await using var verbinding = new SqlConnection(BrugDatabase.Verbinding);
            await verbinding.OpenAsync();
            await using var opdracht = new SqlCommand("""
                INSERT INTO aistudio.Meetrondes (Project, Embeddingmodel, Vragen, Nagekeken, EersteRonde, Context, Top10, Mrr, Details)
                OUTPUT INSERTED.Id VALUES (@project, @model, @vragen, @nagekeken, @eerste, @context, @top10, @mrr, @details)
                """, verbinding);
            opdracht.Parameters.AddWithValue("@project", project);
            opdracht.Parameters.AddWithValue("@model", ronde.Embeddingmodel);
            opdracht.Parameters.AddWithValue("@vragen", ronde.Vragen);
            opdracht.Parameters.AddWithValue("@nagekeken", ronde.Nagekeken);
            opdracht.Parameters.AddWithValue("@eerste", ronde.EersteRonde);
            opdracht.Parameters.AddWithValue("@context", ronde.Context);
            opdracht.Parameters.AddWithValue("@top10", ronde.Top10);
            opdracht.Parameters.AddWithValue("@mrr", ronde.Mrr);
            opdracht.Parameters.AddWithValue("@details", JsonSerializer.Serialize(ronde.Details, Json));
            return await opdracht.ExecuteScalarAsync() is int id ? id : null;
        }
        catch (SqlException fout)
        {
            App.AppLog.Schrijf("aistudio", $"Meetronde bewaren mislukt: {fout.Message}");
            return null;
        }
    }

    private static double Deel(IReadOnlyList<string> verwacht, IReadOnlyList<string> gevonden) =>
        verwacht.Count == 0 ? 0 : (double)verwacht.Count(v => gevonden.Any(g => Gelijk(g, v))) / verwacht.Count;

    private static bool Gelijk(string a, string b)
    {
        try
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception fout) when (fout is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static List<string> Regels(string tekst) =>
        [.. tekst.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    private static string Kort(string tekst) => tekst.Length > 60 ? tekst[..60] + "…" : tekst;
}
