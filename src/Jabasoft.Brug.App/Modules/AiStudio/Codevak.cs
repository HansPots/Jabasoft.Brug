using System.Text.Json;
using Jabasoft.Brug.App.Layout;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>
/// Code tonen en vergelijken in Monaco (de editor van VS Code, MIT, meegeleverd in Modules\AiStudio\Monaco) in een
/// WebView2. Alle toestand (tekst, taal, alleen-lezen, fouten) staat hier in C#; Monaco krijgt die pas als de pagina
/// "ready" meldt, en daarna bij elke wijziging. Overgenomen uit de oude AI Studio (CodeEditor), met dezelfde
/// editor.html.
/// </summary>
public sealed class Codevak : UserControl
{
    /// <summary>Wat we nog durven inlezen: een bestand van tientallen megabytes is geen code die je leest.</summary>
    public const long MaxLeesbareGrootte = 5 * 1024 * 1024;

    /// <summary>Voorkeur: donkere achtergrond voor alle codevakken ("ja"/"nee"), los van het app-thema.</summary>
    public const string VoorkeurDonker = "AiStudio.EditorDonker";

    private enum Modus { Leeg, Code, Diff }

    private static event EventHandler? DonkerGewijzigd;

    private readonly WebView2 _web = new();
    private Modus _modus = Modus.Leeg;
    private string _tekst = "";
    private string _oudeTekst = "";
    private string _pad = "";
    private bool _alleenLezen;
    private bool _wordWrap;
    private bool _klaar;
    private bool _gestart;
    private bool _tekenGepland;
    private IReadOnlyList<(int Regel, int Kolom, string Melding)> _fouten = [];

    /// <summary>De bewerkte tekst veranderde (typen in Monaco).</summary>
    public event EventHandler? TekstGewijzigd;

    public Codevak()
    {
        Content = _web;
        Loaded += async (_, _) =>
        {
            DonkerGewijzigd += DonkerVeranderd;
            await StartAsync();
        };
        Unloaded += (_, _) => DonkerGewijzigd -= DonkerVeranderd;
    }

    /// <summary>Donkere achtergrond voor alle codevakken.</summary>
    public static bool Donker => Voorkeuren.Lees(VoorkeurDonker, "nee") == "ja";

    /// <summary>Zet de donkere achtergrond voor alle codevakken tegelijk, en bewaart de keuze.</summary>
    public static void ZetDonker(bool donker)
    {
        if (Donker == donker)
        {
            return;
        }

        Voorkeuren.Bewaar(VoorkeurDonker, donker ? "ja" : "nee");
        DonkerGewijzigd?.Invoke(null, EventArgs.Empty);
    }

    private void DonkerVeranderd(object? sender, EventArgs e) => Voer($"api.zetThema({Bool(Donker)})");

    /// <summary>De tekst in het vak; in diff-modus de rechterkant (het voorstel of de bewerkte versie).</summary>
    public string Tekst
    {
        get => _tekst;
        set
        {
            _tekst = value ?? "";
            if (_modus == Modus.Leeg)
            {
                _modus = Modus.Code;
            }

            Plan();
        }
    }

    /// <summary>Alleen kijken, niet typen.</summary>
    public bool AlleenLezen
    {
        get => _alleenLezen;
        set
        {
            _alleenLezen = value;
            Voer($"api.zetAlleenLezen({Bool(value)})");
        }
    }

    /// <summary>Regels afbreken op de rand in plaats van horizontaal schuiven.</summary>
    public bool Afbreken
    {
        get => _wordWrap;
        set
        {
            _wordWrap = value;
            Voer($"api.zetWordWrap({Bool(value)})");
        }
    }

    /// <summary>De taalopmaak bij een bestandsnaam, zonder van schijf te lezen (voor tekst die al in het geheugen staat).</summary>
    public void ZetTaal(string bestandsnaamOfPad)
    {
        _pad = bestandsnaamOfPad ?? "";
        Plan();
    }

    public void Wis()
    {
        _modus = Modus.Leeg;
        _tekst = _oudeTekst = _pad = "";
        Plan();
    }

    /// <summary>
    /// Zet een bestand in het vak, met de opmaak die bij de extensie hoort. Te groot, geen rechten of in gebruik: dan
    /// staat dat als tekst in het vak in plaats van een fout op het scherm.
    /// </summary>
    public bool LaadBestand(string pad)
    {
        if (string.IsNullOrWhiteSpace(pad) || !File.Exists(pad))
        {
            Wis();
            return false;
        }

        var bestand = new FileInfo(pad);
        if (bestand.Length > MaxLeesbareGrootte)
        {
            Toon($"[{bestand.Name}: te groot om te tonen ({bestand.Length / (1024 * 1024)} MB)]");
            return false;
        }

        try
        {
            _tekst = File.ReadAllText(pad);
            _pad = pad;
            _modus = Modus.Code;
            Plan();
            return true;
        }
        catch (Exception fout) when (fout is IOException or UnauthorizedAccessException)
        {
            Toon($"[{bestand.Name}: kan niet gelezen worden]");
            return false;
        }
    }

    /// <summary>Platte tekst zonder opmaak: een melding, of iets dat geen bestand is.</summary>
    public void Toon(string tekst)
    {
        _pad = "";
        _modus = Modus.Code;
        _tekst = tekst ?? "";
        Plan();
    }

    /// <summary>Een diff: links de oude tekst, rechts de nieuwe (bewerkbaar tenzij alleen-lezen); gelijke stukken ingeklapt.</summary>
    public void ToonDiff(string oudeTekst, string nieuweTekst, string bestandsnaamOfPad)
    {
        _pad = bestandsnaamOfPad ?? "";
        _oudeTekst = oudeTekst ?? "";
        _tekst = nieuweTekst ?? "";
        _modus = Modus.Diff;
        Plan();
    }

    /// <summary>Rode foutmarkeringen (regel, kolom, melding) in de bewerkbare kant; een lege lijst haalt ze weg.</summary>
    public void ZetFouten(IReadOnlyList<(int Regel, int Kolom, string Melding)> fouten)
    {
        _fouten = fouten ?? [];
        Voer($"api.zetFouten({FoutenJson()})");
    }

    /// <summary>Cursor naar deze regel (in diff-modus rechts) en in beeld.</summary>
    public void GaNaarRegel(int regel) => Voer($"api.gaNaarRegel({Math.Max(1, regel)})");

    private string FoutenJson() => JsonSerializer.Serialize(_fouten.Select(f => new { regel = f.Regel, kolom = f.Kolom, melding = f.Melding }));

    /// <summary>Meerdere wijzigingen achter elkaar (taal, dan tekst) worden één keer tekenen.</summary>
    private void Plan()
    {
        if (_tekenGepland)
        {
            return;
        }

        _tekenGepland = true;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _tekenGepland = false;
            Teken();
        });
    }

    private void Teken()
    {
        switch (_modus)
        {
            case Modus.Code:
                Voer($"api.toonCode({Json(_tekst)},{Json(_pad)},{Bool(_alleenLezen)})");
                break;
            case Modus.Diff:
                Voer($"api.toonDiff({Json(_oudeTekst)},{Json(_tekst)},{Json(_pad)},{Bool(_alleenLezen)})");
                break;
            default:
                Voer("api.wis()");
                break;
        }

        Voer($"api.zetWordWrap({Bool(_wordWrap)})");
        Voer($"api.zetThema({Bool(Donker)})");
        Voer($"api.zetFouten({FoutenJson()})");
    }

    private static string Json(string tekst) => JsonSerializer.Serialize(tekst);

    private static string Bool(bool waarde) => waarde ? "true" : "false";

    private void Voer(string script)
    {
        if (_klaar && _web.CoreWebView2 is { } kern)
        {
            _ = kern.ExecuteScriptAsync(script);
        }
    }

    private async Task StartAsync()
    {
        if (_gestart)
        {
            return;
        }

        _gestart = true;
        try
        {
            await _web.EnsureCoreWebView2Async();
            var kern = _web.CoreWebView2;
            kern.Settings.AreDevToolsEnabled = false;
            kern.Settings.IsStatusBarEnabled = false;
            kern.SetVirtualHostNameToFolderMapping("monaco.local",
                Path.Combine(AppContext.BaseDirectory, "Modules", "AiStudio", "Monaco"), CoreWebView2HostResourceAccessKind.Allow);
            kern.WebMessageReceived += WebBericht;
            kern.Navigate("https://monaco.local/editor.html");
        }
        catch (Exception fout)
        {
            // Geen WebView2-runtime of geen Monaco-bestanden: het vak blijft leeg, het scherm eromheen werkt door.
            App.AppLog.Schrijf("aistudio", $"Codevak: Monaco kon niet starten: {fout.Message}");
        }
    }

    private void WebBericht(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            switch (doc.RootElement.GetProperty("type").GetString())
            {
                case "ready":
                    _klaar = true;
                    Teken();
                    break;
                case "changed":
                    _tekst = doc.RootElement.GetProperty("value").GetString() ?? "";
                    TekstGewijzigd?.Invoke(this, EventArgs.Empty);
                    break;
                case "error":
                    App.AppLog.Schrijf("aistudio", $"Codevak: {doc.RootElement.GetProperty("value").GetString()}");
                    break;
            }
        }
        catch (Exception fout) when (fout is JsonException or KeyNotFoundException or InvalidOperationException)
        {
        }
    }
}
