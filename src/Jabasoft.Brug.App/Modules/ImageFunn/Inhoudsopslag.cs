using Jabasoft.Brug.App.Data;
using Microsoft.Data.SqlClient;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>Een groep van ImageFunn › Content. Staat hij uit, dan tonen de andere schermen zijn inhoud niet.</summary>
public sealed record Inhoudsgroep(int Id, string Naam, bool Zichtbaar);

/// <summary>De groepen, en per sleutel (pad in de uitvoermap) de groep en de labels.</summary>
public sealed record Inhoudsindeling(
    IReadOnlyList<Inhoudsgroep> Groepen,
    IReadOnlyDictionary<string, int> Groep,
    IReadOnlyDictionary<string, List<string>> Labels);

/// <summary>
/// Groepen en labels in JabasoftBrug (schema imagefunn). Alle methoden gooien bij een fout van de database: een scherm
/// dat niet kan nagaan wat verborgen is, toont liever niets dan te veel.
/// </summary>
public static class Inhoudsopslag
{
    public static async Task<Inhoudsindeling> LeesAsync()
    {
        await using var verbinding = await OpenAsync();
        var groepen = new List<Inhoudsgroep>();
        var indeling = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var labels = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        await using var opdracht = new SqlCommand("""
            SELECT Id, Naam, Zichtbaar FROM imagefunn.Groepen ORDER BY Naam;
            SELECT Pad, GroepId FROM imagefunn.Indeling;
            SELECT Pad, Label FROM imagefunn.Labels ORDER BY Label;
            """, verbinding);
        await using var lezer = await opdracht.ExecuteReaderAsync();
        while (await lezer.ReadAsync())
        {
            groepen.Add(new Inhoudsgroep(lezer.GetInt32(0), lezer.GetString(1), lezer.GetBoolean(2)));
        }

        await lezer.NextResultAsync();
        while (await lezer.ReadAsync())
        {
            indeling[lezer.GetString(0)] = lezer.GetInt32(1);
        }

        await lezer.NextResultAsync();
        while (await lezer.ReadAsync())
        {
            var pad = lezer.GetString(0);
            if (!labels.TryGetValue(pad, out var lijst))
            {
                labels[pad] = lijst = [];
            }

            lijst.Add(lezer.GetString(1));
        }

        return new Inhoudsindeling(groepen, indeling, labels);
    }

    /// <summary>De volledige paden van alles in een groep die uit staat; de andere ImageFunn-schermen slaan die over.</summary>
    public static async Task<HashSet<string>> VerborgenAsync()
    {
        await using var verbinding = await OpenAsync();
        await using var opdracht = new SqlCommand("""
            SELECT i.Pad FROM imagefunn.Indeling i
            JOIN imagefunn.Groepen g ON g.Id = i.GroepId
            WHERE g.Zichtbaar = 0
            """, verbinding);
        await using var lezer = await opdracht.ExecuteReaderAsync();

        var paden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (await lezer.ReadAsync())
        {
            paden.Add(Path.GetFullPath(Path.Combine(Beeldservice.Uitvoermap, lezer.GetString(0))));
        }

        return paden;
    }

    /// <summary>Of dit bestand in <paramref name="verborgen"/> (van <see cref="VerborgenAsync"/>) zit.</summary>
    public static bool IsVerborgen(this HashSet<string> verborgen, string? bestand) =>
        !string.IsNullOrEmpty(bestand) && verborgen.Contains(Path.GetFullPath(bestand));

    public static Task MaakGroepAsync(string naam) =>
        VoerAsync("INSERT INTO imagefunn.Groepen (Naam) VALUES (@naam)", ("@naam", naam));

    public static Task HernoemGroepAsync(int id, string naam) =>
        VoerAsync("UPDATE imagefunn.Groepen SET Naam = @naam WHERE Id = @id", ("@id", id), ("@naam", naam));

    public static Task ZetZichtbaarAsync(int id, bool zichtbaar) =>
        VoerAsync("UPDATE imagefunn.Groepen SET Zichtbaar = @zichtbaar WHERE Id = @id", ("@id", id), ("@zichtbaar", zichtbaar));

    /// <summary>Haalt de groep weg; wat erin zat blijft bestaan en komt zonder groep (de database ruimt de indeling op).</summary>
    public static Task VerwijderGroepAsync(int id) =>
        VoerAsync("DELETE FROM imagefunn.Groepen WHERE Id = @id", ("@id", id));

    /// <summary>Zet items in een groep; null = uit hun groep.</summary>
    public static async Task ZetGroepAsync(IEnumerable<string> sleutels, int? groep)
    {
        foreach (var pad in sleutels)
        {
            if (groep is { } id)
            {
                await VoerAsync("""
                    UPDATE imagefunn.Indeling SET GroepId = @groep WHERE Pad = @pad;
                    IF @@ROWCOUNT = 0 INSERT INTO imagefunn.Indeling (Pad, GroepId) VALUES (@pad, @groep);
                    """, ("@pad", pad), ("@groep", id));
            }
            else
            {
                await VoerAsync("DELETE FROM imagefunn.Indeling WHERE Pad = @pad", ("@pad", pad));
            }
        }
    }

    public static async Task VoegLabelToeAsync(IEnumerable<string> sleutels, string label)
    {
        foreach (var pad in sleutels)
        {
            await VoerAsync("""
                IF NOT EXISTS (SELECT 1 FROM imagefunn.Labels WHERE Pad = @pad AND Label = @label)
                    INSERT INTO imagefunn.Labels (Pad, Label) VALUES (@pad, @label);
                """, ("@pad", pad), ("@label", label));
        }
    }

    public static async Task HaalLabelWegAsync(IEnumerable<string> sleutels, string label)
    {
        foreach (var pad in sleutels)
        {
            await VoerAsync("DELETE FROM imagefunn.Labels WHERE Pad = @pad AND Label = @label", ("@pad", pad), ("@label", label));
        }
    }

    /// <summary>Ruimt groep en labels op van een verwijderd bestand, of (eindigt op een backslash) van een hele map.</summary>
    public static Task VergeetAsync(string padOfMap) => VoerAsync("""
        DELETE FROM imagefunn.Indeling WHERE Pad = @pad OR (RIGHT(@pad, 1) = '\' AND LEFT(Pad, LEN(@pad)) = @pad);
        DELETE FROM imagefunn.Labels WHERE Pad = @pad OR (RIGHT(@pad, 1) = '\' AND LEFT(Pad, LEN(@pad)) = @pad);
        """, ("@pad", padOfMap));

    private static async Task<SqlConnection> OpenAsync()
    {
        var verbinding = new SqlConnection(BrugDatabase.Verbinding);
        try
        {
            await verbinding.OpenAsync();
            return verbinding;
        }
        catch
        {
            await verbinding.DisposeAsync();
            throw;
        }
    }

    private static async Task VoerAsync(string sql, params (string Naam, object Waarde)[] parameters)
    {
        await using var verbinding = await OpenAsync();
        await using var opdracht = new SqlCommand(sql, verbinding);
        foreach (var (naam, waarde) in parameters)
        {
            opdracht.Parameters.AddWithValue(naam, waarde);
        }

        await opdracht.ExecuteNonQueryAsync();
    }
}
