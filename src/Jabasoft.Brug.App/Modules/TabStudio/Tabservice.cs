using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jabasoft.Brug.App.Data;
using Jabasoft.Brug.App.Diensten;
using Jabasoft.Brug.App.Layout;

namespace Jabasoft.Brug.App.Modules.TabStudio;

/// <summary>
/// De audio-service van TabStudio (Python, TabStudio.Audio\service.py op poort 5320): van audio naar tab, leerdata,
/// meting. De code blijft tot fase 8 in de TabStudio-repo; de Brug start hem zelf, met zijn eigen database (schema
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

    // ---------------------------------------------------------------- aanroepen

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
