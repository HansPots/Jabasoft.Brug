using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jabasoft.Brug.App.Data;
using Jabasoft.Brug.App.Diensten;
using Jabasoft.Brug.App.Layout;
using Jabasoft.Brug.App.Modules.ImageFunn;

namespace Jabasoft.Brug.App.Modules.TabStudio;

/// <summary>
/// De audio-service van TabStudio (Python, TabStudio.Audio\service.py op poort 5320): van audio naar tab, leerdata,
/// meting. De code blijft tot fase 9 in de TabStudio-repo; de Brug start hem zelf, met zijn eigen database (schema
/// tabstudio in JabasoftBrug), zijn bestanden in de gegevensmap en de gekozen browser voor YouTube-cookies (zie
/// omgeving.py daar). Draait er nog een service van de oude TabStudio-app, dan wordt die gestopt.
/// Vóór de eerste start zet <see cref="Overstap"/> de oude gegevens over.
/// </summary>
public static class Tabservice
{
    public const int Poort = 5320;
    public const string Adres = "http://127.0.0.1:5320";

    /// <summary>De Python-code (en zijn .venv).</summary>
    public const string ServiceMap = @"D:\Repos\JabaSoft.TabStudio\TabStudio.Audio";

    /// <summary>Voorkeur: browser voor YouTube-cookies (firefox, edge, chrome), leeg = geen.</summary>
    public const string VoorkeurCookies = "TabStudio.Cookies";

    public static readonly (string Tag, string Naam)[] Browsers =
    [
        ("", "Geen cookies"),
        ("firefox", "Firefox"),
        ("edge", "Edge"),
        ("chrome", "Chrome"),
    ];

    /// <summary>Taken, leerdata en modellen van TabStudio.</summary>
    public static string Gegevens => Gegevensmap.Map("TabStudio");

    private static string LogPad => Gegevensmap.Bestand("TabStudio", "service.log");

    private static readonly TimeSpan Opstarttijd = TimeSpan.FromMinutes(2);

    private static readonly SemaphoreSlim StartSlot = new(1, 1);

    private static Process? _gestart;

    public static string CookieBrowser => Layout.Voorkeuren.Lees(VoorkeurCookies, "");

    // ---------------------------------------------------------------- aanroepen: taken

    /// <summary>Start een nieuwe tab van een YouTube-link of een bestand; geeft de job-id.</summary>
    public static Task<string> StartTaakAsync(string bron, int stemming = 0) => MetServiceAsync(async http =>
    {
        using var antwoord = await http.PostAsJsonAsync("/jobs", new { bron, stemming }).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(await LeesAsync(antwoord).ConfigureAwait(false));
        return doc.RootElement.GetProperty("job_id").GetString() ?? throw new TabserviceFout("De tabservice gaf geen job-id terug.");
    });

    public static Task<TaakStatus> StatusAsync(string jobId) =>
        MetServiceAsync(http => KrijgAsync<TaakStatus>(http, $"/jobs/{Uri.EscapeDataString(jobId)}"));

    /// <summary>De bibliotheek, nieuwste eerst.</summary>
    public static Task<List<TaakSamenvatting>> TakenAsync() =>
        MetServiceAsync(http => KrijgAsync<List<TaakSamenvatting>>(http, "/jobs"));

    /// <summary>Het pad van de originele video (bij een YouTube-link de eerste keer opgehaald, tot 1080p), of null.</summary>
    public static Task<string?> VideoPadAsync(string jobId) => MetServiceAsync(async http =>
    {
        using var antwoord = await http.PostAsync($"/jobs/{Uri.EscapeDataString(jobId)}/video", null).ConfigureAwait(false);
        if (antwoord.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        using var doc = JsonDocument.Parse(await LeesAsync(antwoord).ConfigureAwait(false));
        return doc.RootElement.TryGetProperty("pad", out var pad) ? pad.GetString() : null;
    }, TimeSpan.FromMinutes(10));

    public static Task<TaakStatus> CorrigeerAsync(string jobId, Correctie c) => StuurAsync<TaakStatus>("/correcties", new
    {
        job_id = jobId, tijd = c.Tijd, midi = c.Midi,
        voorgestelde_snaar = c.VoorgesteldeSnaar, voorgestelde_fret = c.VoorgesteldeFret,
        gekozen_snaar = c.GekozenSnaar, gekozen_fret = c.GekozenFret,
    });

    public static Task<TaakStatus> NootErbijAsync(string jobId, NootErbij n) => StuurAsync<TaakStatus>("/extra-noten", new
    {
        job_id = jobId, tijd = n.Tijd, melodie_midi = n.MelodieMidi, midi = n.Midi, snaar = n.Snaar, fret = n.Fret,
    });

    public static Task<TaakStatus> NootWegAsync(string jobId, NootWeg n) =>
        StuurAsync<TaakStatus>("/extra-noten/verwijder", new { job_id = jobId, tijd = n.Tijd, midi = n.Midi });

    /// <summary>Een andere stemming: de tab wordt opnieuw opgebouwd uit dezelfde gehoorde noten.</summary>
    public static Task<TaakStatus> ZetStemmingAsync(string jobId, int stemming) =>
        StuurAsync<TaakStatus>($"/jobs/{Uri.EscapeDataString(jobId)}/stemming", new { stemming });

    /// <summary>Een eigen opname als volledig nagekeken markeren (dan wordt hij leerdata), of dat terugdraaien.</summary>
    public static Task<TaakStatus> ZetNagekekenAsync(string jobId, bool nagekeken) =>
        StuurAsync<TaakStatus>($"/jobs/{Uri.EscapeDataString(jobId)}/nagekeken", new { nagekeken });

    // ---------------------------------------------------------------- aanroepen: leerdata en referenties

    public static Task<LeerdataOverzicht> LeerdataAsync() =>
        MetServiceAsync(http => KrijgAsync<LeerdataOverzicht>(http, "/leerdata"));

    /// <summary>Zet video's (losse links, playlists, kanalen) in de wachtrij, als trainingssong of als referentie.</summary>
    public static Task<LeerToevoegAntwoord> VoegLeerVideosToeAsync(IEnumerable<string> links, bool referentie) => MetServiceAsync(async http =>
    {
        using var antwoord = await http.PostAsJsonAsync("/leerdata", new { links, referentie }).ConfigureAwait(false);
        return JsonSerializer.Deserialize<LeerToevoegAntwoord>(await LeesAsync(antwoord).ConfigureAwait(false)) ?? new LeerToevoegAntwoord();
    }, TimeSpan.FromMinutes(5));

    public static Task<LeerVideoDetail> LeerVideoAsync(string videoId) =>
        MetServiceAsync(http => KrijgAsync<LeerVideoDetail>(http, $"/leerdata/{Uri.EscapeDataString(videoId)}"));

    public static Task<object> ZetAfgekeurdAsync(string videoId, bool afgekeurd) =>
        StuurAsync<object>($"/leerdata/{Uri.EscapeDataString(videoId)}/afgekeurd", new { afgekeurd });

    /// <summary>
    /// Verbetert de uit beeld gelezen tab: in de kolom op <paramref name="tijd"/> gaat <paramref name="weg"/> (of de noot
    /// met toonhoogte <paramref name="wegMidi"/>) eruit en/of komt <paramref name="erbij"/> erin.
    /// </summary>
    public static Task<LeerVideoDetail> VerbeterLeerTabAsync(string videoId, double tijd, (int Snaar, int Fret)? weg, (int Snaar, int Fret)? erbij, int? wegMidi = null) =>
        StuurAsync<LeerVideoDetail>($"/leerdata/{Uri.EscapeDataString(videoId)}/tab", new
        {
            tijd,
            weg = weg is { } w ? new[] { w.Snaar, w.Fret } : null,
            erbij = erbij is { } e ? new[] { e.Snaar, e.Fret } : null,
            weg_midi = wegMidi,
        });

    /// <summary>Laat de service een leervideo tijdelijk ophalen en in sporen scheiden, om af te spelen.</summary>
    public static Task<LeerAfspeelStatus> StartLeerAfspelenAsync(string videoId) =>
        StuurAsync<LeerAfspeelStatus>($"/leerdata/{Uri.EscapeDataString(videoId)}/afspelen", new { });

    public static Task<LeerAfspeelStatus> LeerAfspelenAsync(string videoId) =>
        MetServiceAsync(http => KrijgAsync<LeerAfspeelStatus>(http, $"/leerdata/{Uri.EscapeDataString(videoId)}/afspelen"));

    public static Task<string?> LeerVideoPadAsync(string videoId) => MetServiceAsync(async http =>
    {
        using var antwoord = await http.PostAsync($"/leerdata/{Uri.EscapeDataString(videoId)}/video", null).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(await LeesAsync(antwoord).ConfigureAwait(false));
        return doc.RootElement.TryGetProperty("pad", out var pad) ? pad.GetString() : null;
    }, TimeSpan.FromMinutes(10));

    /// <summary>Pauzeert of hervat de trainingssongs, of met <paramref name="referenties"/> de referenties.</summary>
    public static Task<object> ZetPauzeAsync(bool referenties, bool pauze) =>
        StuurAsync<object>($"/leerdata/{(pauze ? "pauze" : "hervat")}?referenties={(referenties ? "true" : "false")}", new { });

    /// <summary>Verwijdert een video met zijn tab en leervoorbeelden. False als hij nu verwerkt wordt.</summary>
    public static Task<bool> VerwijderLeerVideoAsync(string videoId) => MetServiceAsync(async http =>
    {
        using var antwoord = await http.DeleteAsync($"/leerdata/{Uri.EscapeDataString(videoId)}").ConfigureAwait(false);
        if (antwoord.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            return false;
        }

        await LeesAsync(antwoord).ConfigureAwait(false);
        return true;
    });

    public static Task<ModelStatus> ModelAsync() =>
        MetServiceAsync(http => KrijgAsync<ModelStatus>(http, "/model"));

    // ---------------------------------------------------------------- zonder de service te starten

    /// <summary>Het leerdata-overzicht als de service al draait; null als hij niet draait (dan wordt hij ook niet gestart).</summary>
    public static async Task<LeerdataOverzicht?> LeerdataAlsHijDraaitAsync()
    {
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri(Adres), Timeout = TimeSpan.FromSeconds(5) };
            return await http.GetFromJsonAsync<LeerdataOverzicht>("/leerdata").ConfigureAwait(false);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Pauzeert (met een reden) of hervat een soort als de service al draait. False als dat niet lukte.</summary>
    public static async Task<bool> ZetPauzeZonderStartAsync(bool referenties, bool pauze, string reden = "")
    {
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri(Adres), Timeout = TimeSpan.FromSeconds(10) };
            var pad = $"/leerdata/{(pauze ? "pauze" : "hervat")}?referenties={(referenties ? "true" : "false")}"
                      + (reden.Length > 0 ? $"&reden={Uri.EscapeDataString(reden)}" : "");
            using var antwoord = await http.PostAsync(pad, null).ConfigureAwait(false);
            return antwoord.IsSuccessStatusCode;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // ---------------------------------------------------------------- aanroepen: meting

    public static Task<MetingOverzicht> MetingAsync() =>
        MetServiceAsync(http => KrijgAsync<MetingOverzicht>(http, "/meting"));

    public static Task<Leercurve> LeercurveAsync() =>
        MetServiceAsync(http => KrijgAsync<Leercurve>(http, "/meting/curve"));

    public static Task<MeetDetails> MeetDetailsAsync(string runId) =>
        MetServiceAsync(http => KrijgAsync<MeetDetails>(http, $"/meting/{Uri.EscapeDataString(runId)}"));

    /// <summary>Draait één meting (alle methodes, hele testset); duurt seconden tot een paar minuten.</summary>
    public static Task<MeetRun?> DraaiMetingAsync(string label) => MetServiceAsync(async http =>
    {
        using var antwoord = await http.PostAsJsonAsync("/meting", new { label }).ConfigureAwait(false);
        return JsonSerializer.Deserialize<MeetRun>(await LeesAsync(antwoord).ConfigureAwait(false));
    }, TimeSpan.FromMinutes(10));

    /// <summary>Meet alle bewaarde modellen opnieuw (op de achtergrond). False als er al een hermeting loopt.</summary>
    public static Task<bool> HermeetAlleModellenAsync() => StartAchtergrondAsync("/meting/hermeten");

    /// <summary>Traint elke mijlpaal opnieuw in drie runs en meet ze (op de achtergrond, lang). False als er al iets loopt.</summary>
    public static Task<bool> HerbouwLeercurveAsync() => StartAchtergrondAsync("/meting/herbouwen");

    private static Task<bool> StartAchtergrondAsync(string pad) => MetServiceAsync(async http =>
    {
        using var antwoord = await http.PostAsync(pad, null).ConfigureAwait(false);
        if (antwoord.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            return false;
        }

        await LeesAsync(antwoord).ConfigureAwait(false);
        return true;
    });

    // ---------------------------------------------------------------- aanroepen: hulp

    private static bool _draait;

    /// <summary>
    /// Voert een aanroep uit; de eerste keer (en na een verbroken verbinding) eerst <see cref="ZorgDatHijDraaitAsync"/>.
    /// Een fout van de service komt terug als <see cref="TabserviceFout"/> met zijn eigen melding.
    /// </summary>
    private static async Task<T> MetServiceAsync<T>(Func<HttpClient, Task<T>> actie, TimeSpan? wachttijd = null)
    {
        using var http = new HttpClient { BaseAddress = new Uri(Adres), Timeout = wachttijd ?? TimeSpan.FromMinutes(2) };
        if (!_draait)
        {
            await StartOfMeldAsync().ConfigureAwait(false);
        }

        try
        {
            return await actie(http).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            // Service weg (gestopt, of een andere service op de poort): opnieuw starten en één keer opnieuw proberen.
            _draait = false;
            await StartOfMeldAsync().ConfigureAwait(false);
            return await actie(http).ConfigureAwait(false);
        }
    }

    private static async Task StartOfMeldAsync()
    {
        if (await ZorgDatHijDraaitAsync().ConfigureAwait(false) is { } fout)
        {
            throw new TabserviceFout(fout);
        }

        _draait = true;

        // Na een herstart van de Brug kan er nog een pauze van de videokaartdeling staan: die zo nodig opheffen.
        _ = Videokaartdeling.HervatAlsBeeldKlaarIsAsync();
    }

    private static Task<T> KrijgAsync<T>(HttpClient http, string pad) => Task.Run(async () =>
    {
        using var antwoord = await http.GetAsync(pad).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(await LeesAsync(antwoord).ConfigureAwait(false))
               ?? throw new TabserviceFout($"De tabservice gaf een leeg antwoord op {pad}.");
    });

    private static Task<T> StuurAsync<T>(string pad, object inhoud) => MetServiceAsync(async http =>
    {
        using var antwoord = await http.PostAsJsonAsync(pad, inhoud).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(await LeesAsync(antwoord).ConfigureAwait(false))
               ?? throw new TabserviceFout($"De tabservice gaf een leeg antwoord op {pad}.");
    });

    /// <summary>De tekst van een antwoord, of een <see cref="TabserviceFout"/> met de melding van de service (FastAPI: "detail").</summary>
    private static async Task<string> LeesAsync(HttpResponseMessage antwoord)
    {
        var tekst = await antwoord.Content.ReadAsStringAsync().ConfigureAwait(false);
        if (antwoord.IsSuccessStatusCode)
        {
            return tekst;
        }

        try
        {
            using var doc = JsonDocument.Parse(tekst);
            if (doc.RootElement.TryGetProperty("detail", out var detail))
            {
                throw new TabserviceFout(detail.ValueKind == JsonValueKind.String ? detail.GetString()! : detail.ToString());
            }
        }
        catch (JsonException)
        {
        }

        throw new TabserviceFout($"De tabservice gaf {(int)antwoord.StatusCode}: {Onderdelen.Kort(tekst, 200)}");
    }

    // ---------------------------------------------------------------- aanroepen: instellingen

    /// <summary>Of de service antwoordt, en met welke instellingen; null als hij niet draait.</summary>
    public static async Task<TabServiceGezondheid?> GezondheidAsync()
    {
        try
        {
            using var korteLijn = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            return await korteLijn.GetFromJsonAsync<TabServiceGezondheid>($"{Adres}/health").ConfigureAwait(false);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Probeert YouTube met de cookies van deze browser (leeg = zonder), zonder iets te downloaden.</summary>
    public static async Task<(bool Gelukt, string Melding)> TestCookiesAsync(string browser, IProgress<string>? melding = null)
    {
        if (await ZorgDatHijDraaitAsync(melding).ConfigureAwait(false) is { } fout)
        {
            return (false, fout);
        }

        try
        {
            using var lijn = new HttpClient { BaseAddress = new Uri(Adres), Timeout = TimeSpan.FromSeconds(90) };
            using var antwoord = await lijn.PostAsJsonAsync("/cookies/test", new { browser }).ConfigureAwait(false);
            var tekst = await antwoord.Content.ReadAsStringAsync().ConfigureAwait(false);
            using var doc = JsonDocument.Parse(tekst);
            if (!antwoord.IsSuccessStatusCode)
            {
                return (false, doc.RootElement.TryGetProperty("detail", out var d) ? d.ToString() : tekst);
            }

            return (doc.RootElement.GetProperty("gelukt").GetBoolean(), doc.RootElement.GetProperty("melding").GetString() ?? "");
        }
        catch (Exception fout2)
        {
            return (false, $"De test lukte niet: {fout2.Message}");
        }
    }

    /// <summary>
    /// Stopt de service als hij draait (bijvoorbeeld na een andere cookie-keuze); de volgende aanroep start hem
    /// opnieuw met de nieuwe instellingen.
    /// </summary>
    public static async Task HerstartBijVolgendGebruikAsync()
    {
        await StartSlot.WaitAsync().ConfigureAwait(false);
        try
        {
            _draait = false;
            await StopPoortAsync().ConfigureAwait(false);
        }
        finally
        {
            StartSlot.Release();
        }
    }

    // ---------------------------------------------------------------- starten

    /// <summary>
    /// Zorgt dat de service draait met de code van nu en de instellingen van de Brug (eerst de overstap, de eerste
    /// keer). Null = gelukt, anders wat er misging.
    /// </summary>
    public static async Task<string?> ZorgDatHijDraaitAsync(IProgress<string>? melding = null)
    {
        if (await Overstap.ZorgVoorAsync(melding).ConfigureAwait(false) is { } overstapFout)
        {
            return overstapFout;
        }

        await StartSlot.WaitAsync().ConfigureAwait(false);
        try
        {
            if (await GezondheidAsync().ConfigureAwait(false) is { } gezond)
            {
                if (gezond.Brug && gezond.Versie == CodeVersie() && ZelfdeMap(gezond.Data, Gegevens)
                    && string.Equals(gezond.Database, BrugDatabase.Naam, StringComparison.OrdinalIgnoreCase)
                    && gezond.Cookies == CookieBrowser)
                {
                    return null;
                }

                App.AppLog.Schrijf("tabstudio", gezond.Brug
                    ? "De tabservice draait met oude code of andere instellingen - opnieuw starten."
                    : "Er draait nog een tabservice van de oude TabStudio-app - die wordt gestopt.");
                await StopPoortAsync().ConfigureAwait(false);
            }

            var python = Path.Combine(ServiceMap, ".venv", "Scripts", "python.exe");
            if (!File.Exists(python))
            {
                return Meld($"De Python-omgeving van de tabservice ontbreekt ({python}).");
            }

            melding?.Report("De tabservice start op…");
            if (_gestart is not { HasExited: false })
            {
                BereidLogVoor();
                var start = new ProcessStartInfo
                {
                    // Via cmd, zodat de uitvoer rechtstreeks naar het logbestand gaat, ook als de Brug wegvalt.
                    FileName = "cmd.exe",
                    Arguments = $"/d /s /c \"\"{python}\" -m uvicorn service:app --host 127.0.0.1 --port {Poort} >> \"{LogPad}\" 2>&1\"",
                    WorkingDirectory = ServiceMap,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                start.Environment["PYTHONUNBUFFERED"] = "1";
                start.Environment["PYTHONIOENCODING"] = "utf-8";
                start.Environment["TABSTUDIO_DB"] = BrugDatabase.Naam;
                start.Environment["TABSTUDIO_DATA"] = Gegevens;
                start.Environment["TABSTUDIO_COOKIES"] = CookieBrowser;

                try
                {
                    _gestart = Process.Start(start);
                    App.AppLog.Schrijf("tabstudio", "Tabservice gestart");
                }
                catch (Exception fout)
                {
                    return Meld($"De tabservice kon niet gestart worden: {fout.Message}");
                }
            }

            var tot = DateTime.UtcNow + Opstarttijd;
            while (DateTime.UtcNow < tot)
            {
                if (await GezondheidAsync().ConfigureAwait(false) is not null)
                {
                    return null;
                }

                if (_gestart is null or { HasExited: true })
                {
                    return Meld($"De tabservice stopte tijdens het opstarten. {LaatsteLogregels()}");
                }

                await Task.Delay(500).ConfigureAwait(false);
            }

            return Meld($"De tabservice is na {Opstarttijd.TotalMinutes:0} minuten nog niet opgestart. {LaatsteLogregels()}");
        }
        finally
        {
            StartSlot.Release();
        }
    }

    private static bool ZelfdeMap(string? a, string b) =>
        a is not null && string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>De versie van de code op schijf: de laatste wijziging van een .py-bestand naast service.py (zoals omgeving.py hem meldt).</summary>
    private static long CodeVersie()
    {
        var bestanden = Directory.Exists(ServiceMap) ? Directory.GetFiles(ServiceMap, "*.py") : [];
        return bestanden.Length == 0 ? 0 : new DateTimeOffset(bestanden.Max(File.GetLastWriteTimeUtc)).ToUnixTimeSeconds();
    }

    private static async Task StopPoortAsync()
    {
        if (_gestart is { HasExited: false })
        {
            try
            {
                _gestart.Kill(entireProcessTree: true);
            }
            catch (Exception)
            {
                // Al gestopt.
            }
        }

        _gestart = null;
        Poorten.Stop(Poort);
        for (var i = 0; i < 20 && await GezondheidAsync().ConfigureAwait(false) is not null; i++)
        {
            await Task.Delay(250).ConfigureAwait(false);
        }
    }

    private static string Meld(string fout)
    {
        App.AppLog.Schrijf("tabstudio", fout);
        return fout;
    }

    private static void BereidLogVoor()
    {
        try
        {
            if (File.Exists(LogPad) && new FileInfo(LogPad).Length > 5_000_000)
            {
                File.Delete(LogPad);
            }

            File.AppendAllText(LogPad, $"{Environment.NewLine}=== Gestart door de Brug: {DateTime.Now:yyyy-MM-dd HH:mm:ss} ==={Environment.NewLine}");
        }
        catch (IOException)
        {
            // Het logbestand mag het starten niet in de weg zitten.
        }
    }

    private static string LaatsteLogregels()
    {
        try
        {
            using var stroom = new FileStream(LogPad, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var tekst = new StreamReader(stroom).ReadToEnd();
            var begin = tekst.LastIndexOf("=== Gestart door", StringComparison.Ordinal);
            var regels = tekst[Math.Max(begin, 0)..].Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Skip(1).TakeLast(3);
            return $"Zie {LogPad}. Laatste uitvoer: {string.Join(" ", regels)}";
        }
        catch (IOException)
        {
            return $"Zie {LogPad}.";
        }
    }
}

/// <summary>Wat /health van de tabservice meldt.</summary>
public sealed class TabServiceGezondheid
{
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("brug")] public bool Brug { get; set; }
    [JsonPropertyName("database")] public string Database { get; set; } = "";
    [JsonPropertyName("data")] public string Data { get; set; } = "";
    [JsonPropertyName("cookies")] public string Cookies { get; set; } = "";
    [JsonPropertyName("versie")] public long Versie { get; set; }
}

/// <summary>Een fout van de tabservice, met een tekst die zo op het scherm kan.</summary>
public sealed class TabserviceFout(string melding) : Exception(melding);
