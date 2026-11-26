using Jabasoft.Brug.App.Data;
using Microsoft.Data.SqlClient;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>Een bewaard gesprek: soort (project, afbeelding, chat), titel, bij welk project, en wanneer het laatst bijgewerkt.</summary>
public sealed record GesprekInfo(int Id, string Soort, string Titel, string? Project, DateTime Bijgewerkt);

/// <summary>Een beurt: wie (user, assistant, melding), wat er op het scherm stond, en wat er naar het model ging als dat anders was.</summary>
public sealed record Beurt(string Rol, string Tekst, string? ModelTekst = null, string? Model = null, long? Tokens = null);

/// <summary>
/// Bewaart de gesprekken van AI Studio in JabasoftBrug (schema aistudio, zie BrugDatabase stap 4), zodat een gesprek
/// na afsluiten terug te halen is. Zonder database werkt alles door, alleen wordt er dan niets bewaard.
/// </summary>
public static class Gesprekopslag
{
    /// <summary>De laatste gesprekken van deze soort (bij project/afbeelding alleen van dit project), nieuwste eerst.</summary>
    public static async Task<List<GesprekInfo>> LijstAsync(string soort, string? project, int aantal = 50)
    {
        var lijst = new List<GesprekInfo>();
        if (!BrugDatabase.Beschikbaar)
        {
            return lijst;
        }

        try
        {
            await using var verbinding = new SqlConnection(BrugDatabase.Verbinding);
            await verbinding.OpenAsync();
            await using var opdracht = new SqlCommand($"""
                SELECT TOP ({aantal}) Id, Soort, Titel, Project, UpdatedAtUtc FROM aistudio.Gesprekken
                WHERE Soort = @soort AND (@project IS NULL OR Project = @project)
                ORDER BY UpdatedAtUtc DESC
                """, verbinding);
            opdracht.Parameters.AddWithValue("@soort", soort);
            opdracht.Parameters.AddWithValue("@project", (object?)project ?? DBNull.Value);
            await using var lezer = await opdracht.ExecuteReaderAsync();
            while (await lezer.ReadAsync())
            {
                lijst.Add(new GesprekInfo(lezer.GetInt32(0), lezer.GetString(1), lezer.GetString(2),
                    lezer.IsDBNull(3) ? null : lezer.GetString(3), DateTime.SpecifyKind(lezer.GetDateTime(4), DateTimeKind.Utc)));
            }
        }
        catch (SqlException fout)
        {
            App.AppLog.Schrijf("aistudio", $"Gesprekken lezen mislukt: {fout.Message}");
        }

        return lijst;
    }

    /// <summary>Alle beurten van een gesprek, in volgorde.</summary>
    public static async Task<List<Beurt>> BeurtenAsync(int gesprekId)
    {
        var beurten = new List<Beurt>();
        if (!BrugDatabase.Beschikbaar)
        {
            return beurten;
        }

        try
        {
            await using var verbinding = new SqlConnection(BrugDatabase.Verbinding);
            await verbinding.OpenAsync();
            await using var opdracht = new SqlCommand(
                "SELECT Rol, Tekst, ModelTekst, Model, Tokens FROM aistudio.Beurten WHERE GesprekId = @id ORDER BY Volgnummer", verbinding);
            opdracht.Parameters.AddWithValue("@id", gesprekId);
            await using var lezer = await opdracht.ExecuteReaderAsync();
            while (await lezer.ReadAsync())
            {
                beurten.Add(new Beurt(lezer.GetString(0), lezer.GetString(1), lezer.IsDBNull(2) ? null : lezer.GetString(2),
                    lezer.IsDBNull(3) ? null : lezer.GetString(3), lezer.IsDBNull(4) ? null : lezer.GetInt32(4)));
            }
        }
        catch (SqlException fout)
        {
            App.AppLog.Schrijf("aistudio", $"Gesprek lezen mislukt: {fout.Message}");
        }

        return beurten;
    }

    /// <summary>
    /// Zet een beurt bij een gesprek; zonder gesprek (null) wordt er eerst een aangemaakt, met de eerste vraag als
    /// titel. Geeft het id van het gesprek terug (null als de database er niet is).
    /// </summary>
    public static async Task<int?> VoegToeAsync(int? gesprekId, string soort, string? project, Beurt beurt)
    {
        if (!BrugDatabase.Beschikbaar)
        {
            return gesprekId;
        }

        try
        {
            await using var verbinding = new SqlConnection(BrugDatabase.Verbinding);
            await verbinding.OpenAsync();
            await using var transactie = (SqlTransaction)await verbinding.BeginTransactionAsync();
            if (gesprekId is null)
            {
                await using var nieuw = new SqlCommand(
                    "INSERT INTO aistudio.Gesprekken (Soort, Titel, Project) OUTPUT INSERTED.Id VALUES (@soort, @titel, @project)",
                    verbinding, transactie);
                nieuw.Parameters.AddWithValue("@soort", soort);
                nieuw.Parameters.AddWithValue("@titel", Titel(beurt.Tekst));
                nieuw.Parameters.AddWithValue("@project", (object?)project ?? DBNull.Value);
                gesprekId = (int)(await nieuw.ExecuteScalarAsync())!;
            }

            await using (var opdracht = new SqlCommand("""
                INSERT INTO aistudio.Beurten (GesprekId, Volgnummer, Rol, Tekst, ModelTekst, Model, Tokens)
                SELECT @id, ISNULL(MAX(Volgnummer), 0) + 1, @rol, @tekst, @modelTekst, @model, @tokens FROM aistudio.Beurten WHERE GesprekId = @id;
                UPDATE aistudio.Gesprekken SET Titel = Titel WHERE Id = @id;
                """, verbinding, transactie))
            {
                opdracht.Parameters.AddWithValue("@id", gesprekId);
                opdracht.Parameters.AddWithValue("@rol", beurt.Rol);
                opdracht.Parameters.AddWithValue("@tekst", beurt.Tekst);
                opdracht.Parameters.AddWithValue("@modelTekst", (object?)beurt.ModelTekst ?? DBNull.Value);
                opdracht.Parameters.AddWithValue("@model", (object?)beurt.Model ?? DBNull.Value);
                opdracht.Parameters.AddWithValue("@tokens", beurt.Tokens is { } t ? (int)Math.Min(t, int.MaxValue) : DBNull.Value);
                await opdracht.ExecuteNonQueryAsync();
            }

            await transactie.CommitAsync();
            return gesprekId;
        }
        catch (SqlException fout)
        {
            App.AppLog.Schrijf("aistudio", $"Gesprek bewaren mislukt: {fout.Message}");
            return gesprekId;
        }
    }

    /// <summary>Verwijdert een gesprek met al zijn beurten.</summary>
    public static async Task VerwijderAsync(int gesprekId)
    {
        if (!BrugDatabase.Beschikbaar)
        {
            return;
        }

        try
        {
            await using var verbinding = new SqlConnection(BrugDatabase.Verbinding);
            await verbinding.OpenAsync();
            await using var opdracht = new SqlCommand("DELETE FROM aistudio.Gesprekken WHERE Id = @id", verbinding);
            opdracht.Parameters.AddWithValue("@id", gesprekId);
            await opdracht.ExecuteNonQueryAsync();
        }
        catch (SqlException fout)
        {
            App.AppLog.Schrijf("aistudio", $"Gesprek verwijderen mislukt: {fout.Message}");
        }
    }

    /// <summary>De eerste regel van de eerste vraag, ingekort: zo herken je het gesprek in de lijst.</summary>
    private static string Titel(string tekst)
    {
        var regel = tekst.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        return regel.Length > 120 ? regel[..120] + "…" : regel;
    }
}
