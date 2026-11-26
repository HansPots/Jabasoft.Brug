using System.Globalization;
using System.Text.Json;
using Jabasoft.Brug.App.Data;
using Jabasoft.Brug.App.Diensten;
using Microsoft.Data.SqlClient;

namespace Jabasoft.Brug.App.Modules.TabStudio;

/// <summary>
/// Zet TabStudio eenmalig over van de oude omgeving naar de Brug, vóór de Tabservice voor het eerst start:
/// 1. bestanden: TabStudio.Audio\jobs, leerdata en modellen naar de gegevensmap (TabStudio\taken, leerdata, modellen);
/// 2. database: tabstudio.Taken uit de meta.json van elke taak, en de andere tabellen uit JabaSoftTabStudio.
/// De oude mappen en de oude database blijven ongewijzigd staan, om tijdens het ombouwen te kunnen vergelijken.
/// Of het gebeurd is, staat in dbo.Overgezet; daarna doet deze klasse niets meer.
/// </summary>
public static class Overstap
{
    private const string Onderdeel = "TabStudio";
    private const string OudeDatabase = "JabaSoftTabStudio";

    private static readonly (string Oud, string Nieuw)[] Mappen = [("jobs", "taken"), ("leerdata", "leerdata"), ("modellen", "modellen")];

    private static readonly SemaphoreSlim Slot = new(1, 1);
    private static readonly TimeSpan WachtNaFout = TimeSpan.FromMinutes(1);
    private static bool _klaar;

    // Na een mislukte poging niet bij elke peilronde van een scherm opnieuw: een minuut lang dezelfde melding.
    private static string? _fout;
    private static DateTime _foutOp;

    /// <summary>Doet de overstap als die nog niet gedaan is. Null = klaar (nu of eerder), anders wat er misging.</summary>
    public static async Task<string?> ZorgVoorAsync(IProgress<string>? melding = null)
    {
        if (_klaar)
        {
            return null;
        }

        await Slot.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_klaar)
            {
                return null;
            }

            if (_fout is not null && DateTime.UtcNow - _foutOp < WachtNaFout)
            {
                return _fout;
            }

            if (!BrugDatabase.Beschikbaar)
            {
                return $"De database van de Brug is niet bereikbaar: {BrugDatabase.Fout}";
            }

            await using var verbinding = new SqlConnection(BrugDatabase.Verbinding);
            await verbinding.OpenAsync().ConfigureAwait(false);
            if (await AlGedaanAsync(verbinding).ConfigureAwait(false))
            {
                _klaar = true;
                return null;
            }

            melding?.Report("TabStudio wordt overgezet naar de Brug: bestanden kopiëren…");
            var (bestanden, bytes) = await Task.Run(KopieerMappen).ConfigureAwait(false);
            App.AppLog.Schrijf("tabstudio", $"Overstap: {bestanden} bestanden ({bytes / 1_048_576.0:0} MB) gekopieerd naar {Tabservice.Gegevens}");

            melding?.Report("TabStudio wordt overgezet naar de Brug: database…");
            var toelichting = await ZetDatabaseOverAsync(verbinding).ConfigureAwait(false);
            App.AppLog.Schrijf("tabstudio", $"Overstap klaar: {toelichting}");

            _klaar = true;
            _fout = null;
            return null;
        }
        catch (Exception fout)
        {
            App.AppLog.Schrijf("tabstudio", $"Overstap mislukt: {fout.Message}");
            _fout = $"TabStudio kon niet worden overgezet: {fout.Message}";
            _foutOp = DateTime.UtcNow;
            return _fout;
        }
        finally
        {
            Slot.Release();
        }
    }

    private static async Task<bool> AlGedaanAsync(SqlConnection verbinding)
    {
        await using var opdracht = new SqlCommand("SELECT COUNT(*) FROM dbo.Overgezet WHERE Onderdeel = @onderdeel", verbinding);
        opdracht.Parameters.AddWithValue("@onderdeel", Onderdeel);
        return Convert.ToInt32(await opdracht.ExecuteScalarAsync().ConfigureAwait(false)) > 0;
    }

    /// <summary>Kopieert wat er nog niet staat (een afgebroken overstap gaat dus verder waar hij was).</summary>
    private static (int Bestanden, long Bytes) KopieerMappen()
    {
        var bestanden = 0;
        long bytes = 0;
        foreach (var (oud, nieuw) in Mappen)
        {
            var bron = new DirectoryInfo(Path.Combine(Tabservice.ServiceMap, oud));
            if (!bron.Exists)
            {
                continue;
            }

            var doel = Gegevensmap.Map("TabStudio", nieuw);
            foreach (var bestand in bron.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                var naar = Path.Combine(doel, Path.GetRelativePath(bron.FullName, bestand.FullName));
                if (File.Exists(naar) && new FileInfo(naar).Length == bestand.Length)
                {
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(naar)!);
                bestand.CopyTo(naar, overwrite: true);
                bestanden++;
                bytes += bestand.Length;
            }
        }

        return (bestanden, bytes);
    }

    private static async Task<string> ZetDatabaseOverAsync(SqlConnection verbinding)
    {
        await using var transactie = (SqlTransaction)await verbinding.BeginTransactionAsync().ConfigureAwait(false);

        // Taken: stonden alleen als meta.json in de map van elke taak (alleen de geslaagde).
        var taken = 0;
        foreach (var meta in Directory.EnumerateDirectories(Gegevensmap.Map("TabStudio", "taken")).Select(d => Path.Combine(d, "meta.json")).Where(File.Exists))
        {
            if (LeesMeta(meta) is not { } taak)
            {
                continue;
            }

            await using var opdracht = new SqlCommand("""
                IF NOT EXISTS (SELECT 1 FROM tabstudio.Taken WHERE JobId = @id)
                INSERT INTO tabstudio.Taken (JobId, Titel, Bron, Status, Nagekeken, CreatedAtUtc, UpdatedAtUtc)
                VALUES (@id, @titel, @bron, 'klaar', @nagekeken, @gemaakt, @gemaakt)
                """, verbinding, transactie);
            opdracht.Parameters.AddWithValue("@id", taak.JobId);
            opdracht.Parameters.AddWithValue("@titel", Kort(taak.Titel, 400));
            opdracht.Parameters.AddWithValue("@bron", Kort(taak.Bron, 800));
            opdracht.Parameters.AddWithValue("@nagekeken", taak.Nagekeken);
            opdracht.Parameters.AddWithValue("@gemaakt", taak.GemaaktOp);
            taken += await opdracht.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        var tellingen = new List<string> { $"{taken} taken" };
        await using (var bestaat = new SqlCommand($"SELECT DB_ID('{OudeDatabase}')", verbinding, transactie))
        {
            if (await bestaat.ExecuteScalarAsync().ConfigureAwait(false) is DBNull or null)
            {
                tellingen.Add($"geen database {OudeDatabase}");
                await MarkeerAsync(verbinding, transactie, string.Join(", ", tellingen)).ConfigureAwait(false);
                await transactie.CommitAsync().ConfigureAwait(false);
                return string.Join(", ", tellingen);
            }
        }

        // De oude database heeft een andere sortering (SQL_Latin1_General_CP1_CI_AS) dan JabasoftBrug
        // (Latin1_General_CI_AS): tekst uit de twee vergelijken mag alleen met COLLATE erbij. Invoegen gaat vanzelf goed.
        const string Oud = $"[{OudeDatabase}].dbo";
        (string Naam, string Sql)[] tabellen =
        [
            ("leervideo's", $"""
                INSERT INTO tabstudio.LeerVideos (VideoId, Bron, Url, Titel, Status, Stap, Afgekeurd, AantalOcrNoten, AantalLeerNoten, DuurS, Foutmelding, CreatedAtUtc, UpdatedAtUtc)
                SELECT VideoId, Bron, Url, Titel, Status, Stap, Afgekeurd, AantalOcrNoten, AantalLeerNoten, DuurS, Foutmelding, CreatedAtUtc, UpdatedAtUtc FROM {Oud}.LeerVideos
                """),
            ("leernoten", $"""
                INSERT INTO tabstudio.LeerNoten (Id, VideoId, Tijd, Midi, Snaar, Fret, CreatedAtUtc, UpdatedAtUtc)
                SELECT n.Id, n.VideoId, n.Tijd, n.Midi, n.Snaar, n.Fret, n.CreatedAtUtc, n.UpdatedAtUtc FROM {Oud}.LeerNoten n
                WHERE EXISTS (SELECT 1 FROM tabstudio.LeerVideos v WHERE v.VideoId = n.VideoId COLLATE DATABASE_DEFAULT)
                """),
            ("meetstukken", $"""
                INSERT INTO tabstudio.Meetstukken (VideoId, CreatedAtUtc, UpdatedAtUtc)
                SELECT m.VideoId, m.CreatedAtUtc, m.UpdatedAtUtc FROM {Oud}.Meetstukken m
                WHERE EXISTS (SELECT 1 FROM tabstudio.LeerVideos v WHERE v.VideoId = m.VideoId COLLATE DATABASE_DEFAULT)
                """),
            ("meetruns", $"""
                INSERT INTO tabstudio.MeetRuns (Id, Label, AantalSongs, AantalLeerNoten, AantalStukken, CreatedAtUtc, UpdatedAtUtc)
                SELECT Id, Label, AantalSongs, AantalLeerNoten, AantalStukken, CreatedAtUtc, UpdatedAtUtc FROM {Oud}.MeetRuns
                """),
            ("meetresultaten", $"""
                INSERT INTO tabstudio.MeetResultaten (Id, RunId, Methode, StukId, StukNaam, Bron, AantalNoten, PitchRecall, PitchPrecisie, TabRecall, TabPrecisie, CreatedAtUtc, UpdatedAtUtc)
                SELECT r.Id, r.RunId, r.Methode, r.StukId, r.StukNaam, r.Bron, r.AantalNoten, r.PitchRecall, r.PitchPrecisie, r.TabRecall, r.TabPrecisie, r.CreatedAtUtc, r.UpdatedAtUtc
                FROM {Oud}.MeetResultaten r WHERE EXISTS (SELECT 1 FROM tabstudio.MeetRuns m WHERE m.Id = r.RunId)
                """),
            ("correcties", $"""
                INSERT INTO tabstudio.Correcties (Id, JobId, Tijd, Midi, VoorgesteldeSnaar, VoorgesteldeFret, GekozenSnaar, GekozenFret, CreatedAtUtc, UpdatedAtUtc)
                SELECT c.Id, c.JobId, c.Tijd, c.Midi, c.VoorgesteldeSnaar, c.VoorgesteldeFret, c.GekozenSnaar, c.GekozenFret, c.CreatedAtUtc, c.UpdatedAtUtc
                FROM {Oud}.Correcties c WHERE EXISTS (SELECT 1 FROM tabstudio.Taken t WHERE t.JobId = c.JobId COLLATE DATABASE_DEFAULT)
                """),
            ("extra noten", $"""
                INSERT INTO tabstudio.ExtraNoten (Id, JobId, Tijd, MelodieMidi, Midi, Snaar, Fret, CreatedAtUtc, UpdatedAtUtc)
                SELECT e.Id, e.JobId, e.Tijd, e.MelodieMidi, e.Midi, e.Snaar, e.Fret, e.CreatedAtUtc, e.UpdatedAtUtc
                FROM {Oud}.ExtraNoten e WHERE EXISTS (SELECT 1 FROM tabstudio.Taken t WHERE t.JobId = e.JobId COLLATE DATABASE_DEFAULT)
                """),
            ("weggehaalde noten", $"""
                INSERT INTO tabstudio.VerwijderdeNoten (Id, JobId, Tijd, Midi, CreatedAtUtc, UpdatedAtUtc)
                SELECT w.Id, w.JobId, w.Tijd, w.Midi, w.CreatedAtUtc, w.UpdatedAtUtc
                FROM {Oud}.VerwijderdeNoten w WHERE EXISTS (SELECT 1 FROM tabstudio.Taken t WHERE t.JobId = w.JobId COLLATE DATABASE_DEFAULT)
                """),
        ];

        foreach (var (naam, sql) in tabellen)
        {
            await using var opdracht = new SqlCommand(sql, verbinding, transactie) { CommandTimeout = 300 };
            tellingen.Add($"{await opdracht.ExecuteNonQueryAsync().ConfigureAwait(false)} {naam}");
        }

        var toelichting = $"{string.Join(", ", tellingen)} uit {OudeDatabase}";
        await MarkeerAsync(verbinding, transactie, toelichting).ConfigureAwait(false);
        await transactie.CommitAsync().ConfigureAwait(false);
        return toelichting;
    }

    private static async Task MarkeerAsync(SqlConnection verbinding, SqlTransaction transactie, string toelichting)
    {
        await using var opdracht = new SqlCommand("INSERT INTO dbo.Overgezet (Onderdeel, Toelichting) VALUES (@onderdeel, @toelichting)", verbinding, transactie);
        opdracht.Parameters.AddWithValue("@onderdeel", Onderdeel);
        opdracht.Parameters.AddWithValue("@toelichting", Kort(toelichting, 1000));
        await opdracht.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private sealed record Meta(string JobId, string Bron, string Titel, bool Nagekeken, DateTime GemaaktOp);

    private static Meta? LeesMeta(string pad)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(pad));
            var wortel = doc.RootElement;
            var id = wortel.GetProperty("job_id").GetString();
            var bron = wortel.GetProperty("bron").GetString();
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(bron))
            {
                return null;
            }

            var titel = wortel.TryGetProperty("titel", out var t) ? t.GetString() ?? bron : bron;
            var nagekeken = wortel.TryGetProperty("nagekeken", out var n) && n.ValueKind == JsonValueKind.True;
            var gemaakt = wortel.TryGetProperty("gemaakt_op", out var g)
                          && DateTimeOffset.TryParse(g.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var tijd)
                ? tijd.UtcDateTime
                : File.GetCreationTimeUtc(pad);
            return new Meta(id, bron, titel, nagekeken, gemaakt);
        }
        catch (Exception fout) when (fout is IOException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            App.AppLog.Schrijf("tabstudio", $"Overstap: {pad} overgeslagen ({fout.Message})");
            return null;
        }
    }

    private static string Kort(string tekst, int lengte) => tekst.Length <= lengte ? tekst : tekst[..lengte];
}
