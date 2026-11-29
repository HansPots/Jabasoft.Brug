using Jabasoft.Brug.App.Diensten;
using Jabasoft.Brug.App.Layout;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Media.Core;
using Windows.Storage;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// ImageFunn &gt; Beeld naar video en Tekst naar video: één scherm in twee
/// varianten. Met een bronbeeld laat het videomodel dat beeld bewegen; zonder
/// maakt het een video uit alleen de tekst.
///
/// Links de opdracht, rechts de video (met tijdens het maken een voorproefje
/// van het middelste beeld, bij Wan), onderaan wat eerder gemaakt is.
/// Overgenomen uit de oude ImageFunn-app (BeeldNaarVideo, TekstNaarVideo).
/// </summary>
public sealed class VideoScherm : UserControl, IVerversbaar, IOntvangtBeeld
{
    private static readonly TimeSpan Peilen = TimeSpan.FromSeconds(1.5);

    private static readonly (string Tag, string Naam)[] FormatenBeeld =
    [
        ("384x384", "Snel (klein)"),
        ("640x480", "Normaal"),
        ("768x512", "Scherp (trager)"),
    ];

    private static readonly (string Tag, string Naam)[] FormatenTekst =
    [
        ("704x480", "Liggend 704 × 480"),
        ("480x704", "Staand 480 × 704"),
        ("512x512", "Vierkant 512 × 512"),
        ("384x384", "Klein vierkant 384 × 384 (sneller)"),
    ];

    private readonly bool _vanBeeld;
    private readonly string _scherm;

    private readonly Image _bron = new() { Stretch = Stretch.Uniform, MaxHeight = 260 };
    private readonly TextBlock _bronTekst;
    private string? _bronPad;

    private readonly TextBox _omschrijving;
    private readonly ComboBox _model;
    private readonly ComboBox _duur;
    private readonly ComboBox _formaat;
    private readonly TextBox _negatief;
    private readonly Button _maak;
    private readonly Button _verbeterKnop;
    private readonly Button _stop;
    private readonly ProgressBar _voortgang = Onderdelen.Voortgang();
    private readonly TextBlock _status = Bouw.Melding("Klaar voor een opdracht.");

    private readonly MediaPlayerElement _speler;
    private readonly Image _voorproef = new() { Stretch = Stretch.Uniform, MaxHeight = 560, Visibility = Visibility.Collapsed };
    private readonly TextBlock _geenVideo;
    private readonly TextBlock _videoInfo = Bouw.Melding("");
    private readonly Button _inMap;
    private readonly Button _verwijder;

    private readonly StackPanel _galerij = new() { Spacing = 6 };
    private readonly TextBlock _galerijMelding = Bouw.Melding("Ophalen…");
    private string? _galerijHandtekening;

    private BeeldJobStatus? _getoond;
    private string? _lopend;

    /// <summary>
    /// Wan 2.2 A14B via ComfyUI: loopt via de broker (die de videokaart regelt), niet via de beeldservice. Het
    /// gedownloade A14B-model is beeld-naar-video; bij Tekst naar video tekent de beeldservice daarom eerst een
    /// beginbeeld bij de omschrijving. Zie Diensten/ComfyApi en het plan "ComfyUI via de broker".
    /// </summary>
    private const string ComfyModel = "comfy_a14b";
    private const string ComfyWerkstroom = "wan22_a14b_i2v";
    private const int ComfyFps = 16;
    private string? _comfyTaak;
    private readonly CheckBox _vloeiend = new() { Content = "Vloeiend (tussenbeelden, 32 per seconde)", IsChecked = true, Visibility = Visibility.Collapsed };

    public VideoScherm(bool vanBeeld)
    {
        _vanBeeld = vanBeeld;
        _scherm = vanBeeld ? "beeldnaarvideo" : "tekstnaarvideo";

        // ---- opdracht
        var opdracht = new StackPanel { Spacing = 16 };
        _bronTekst = Bouw.Melding("Sleep een beeld hierheen, of klik om er een te kiezen.");
        if (vanBeeld)
        {
            var vlak = new Grid { MinHeight = 200 };
            vlak.Children.Add(_bronTekst);
            vlak.Children.Add(_bron);
            var kader = new Border
            {
                BorderBrush = Bouw.Kleur("BorderBrush"),
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(10, 10, 10, 10),
                Padding = new Thickness(10),
                Background = Bouw.Kleur("BackgroundBrush"),
                Child = vlak,
            };
            Onderdelen.MaakSleepvlak(kader, OntvangAsync);
            opdracht.Children.Add(kader);
        }

        _omschrijving = new TextBox
        {
            Header = vanBeeld ? "Wat beweegt er (en hoe beweegt de camera)?" : "Wat gebeurt er in de scène?",
            PlaceholderText = vanBeeld
                ? "Bijvoorbeeld: de heks vliegt langzaam naar rechts, de wolken drijven voorbij en de camera zoomt rustig in"
                : "Bijvoorbeeld: een heks op een bezemsteel vliegt langs een grote volle maan, de camera volgt haar langzaam",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 130,
        };
        _model = Onderdelen.Keuze("Videomodel",
            [.. Onderdelen.Videomodellen, (ComfyModel, vanBeeld
                ? "Wan 2.2 A14B via ComfyUI - beste beweging, trager"
                : "Wan 2.2 A14B via ComfyUI - eerst een beginbeeld, dan beste beweging, trager")],
            "wan");
        _duur = Onderdelen.Keuze("Duur", Onderdelen.Duren, "97");
        _formaat = Onderdelen.Keuze(vanBeeld ? "Kwaliteit" : "Formaat", vanBeeld ? FormatenBeeld : FormatenTekst, vanBeeld ? "640x480" : "704x480");
        _negatief = new TextBox
        {
            Header = "Negatief - wat er niet in de video mag (Wan 2.2 snel doet hier niets mee)",
            PlaceholderText = "leeg = de standaard van het videomodel",
            TextWrapping = TextWrapping.Wrap,
            Text = NegatiefStandaard,
        };

        // Maak video stuurt precies wat er staat; Verbeter / vertaal zet de Engelse tekst van het chatmodel zichtbaar terug.
        _maak = Bouw.Knop("Maak video", async (_, _) => await MaakAsync());
        ToolTipService.SetToolTip(_maak, "Stuurt de omschrijving en de negatieve prompt precies zoals ze er staan naar het videomodel.");
        _verbeterKnop = Bouw.Knop("Verbeter / vertaal", async (_, _) => await VerbeterAsync(), "AccentBrushLight");
        ToolTipService.SetToolTip(_verbeterKnop, "Het chatmodel maakt van je omschrijving een Engelse prompt en zet die terug in het tekstvak.");
        _stop = Bouw.Knop("Stop", async (_, _) => await StopAsync(), "TextMutedBrush");
        _stop.IsEnabled = false;

        ToolTipService.SetToolTip(_vloeiend, "Alleen bij A14B: RIFE rekent tussen elk paar beelden een extra beeld uit, zodat de 16 beelden per seconde van A14B er 32 worden. Kost een paar seconden extra.");
        _model.SelectionChanged += (_, _) => _vloeiend.Visibility = Onderdelen.Gekozen(_model) == ComfyModel ? Visibility.Visible : Visibility.Collapsed;
        var keuzes = Bouw.Kolommen(3, 16);
        Bouw.Zet(keuzes, _model, 0, 0);
        Bouw.Zet(keuzes, _duur, 0, 1);
        Bouw.Zet(keuzes, _formaat, 0, 2);
        foreach (var deel in new UIElement[] { _omschrijving, _negatief, Onderdelen.Knoppen(_verbeterKnop), keuzes, _vloeiend, Onderdelen.Knoppen(_maak, _stop), _voortgang, _status })
        {
            opdracht.Children.Add(deel);
        }

        // ---- video
        _speler = new MediaPlayerElement { AreTransportControlsEnabled = true, AutoPlay = true, MaxHeight = 560, Visibility = Visibility.Collapsed };
        _geenVideo = Bouw.Melding("Nog geen video. Maak er een, of kies er een uit de lijst hieronder.");
        _inMap = Bouw.Knop("Toon in map", (_, _) => Onderdelen.ToonInMap(_getoond?.Bestand));
        _verwijder = Bouw.Knop("Verwijderen", async (_, _) => await VerwijderAsync(), "TextMutedBrush");
        _inMap.IsEnabled = _verwijder.IsEnabled = false;

        var vlakVideo = new Grid { MinHeight = 420 };
        vlakVideo.Children.Add(_geenVideo);
        vlakVideo.Children.Add(_speler);
        vlakVideo.Children.Add(_voorproef);
        var video = new StackPanel { Spacing = 12, Children = { vlakVideo, _videoInfo, Onderdelen.Knoppen(_inMap, _verwijder) } };

        // Opdracht | Video, daaronder Eerder gemaakt over de volle breedte; alles schuifbaar en onthouden.
        var sleutel = vanBeeld ? "imagefunn.beeldnaarvideo" : "imagefunn.tekstnaarvideo";
        var boven = new Blokkenraster($"{sleutel}.boven", false,
            Blokkenraster.Kolom(520, Blokkenraster.Deel(Blokkenraster.Rek(Bouw.Paneel("Opdracht", opdracht)))),
            Blokkenraster.Rest(1, Blokkenraster.Deel(Blokkenraster.Rek(Bouw.Paneel("Video", video)))));
        Content = new Blokkenraster(sleutel,
            Blokkenraster.Rest(1,
                Blokkenraster.Deel(boven, 3),
                Blokkenraster.Deel(Blokkenraster.Rek(Bouw.Paneel("Eerder gemaakt", new StackPanel { Spacing = 8, Children = { _galerijMelding, _galerij } })), 1)));

        Loaded += async (_, _) => await VerversAsync();
        Unloaded += (_, _) => _speler.MediaPlayer?.Pause();
    }

    /// <summary>Een beeld om te laten bewegen, gekozen, gesleept of doorgegeven door een ander scherm.</summary>
    public async Task OntvangAsync(string pad)
    {
        if (!_vanBeeld)
        {
            return;
        }

        var beeld = await Onderdelen.LaadBeeldAsync(pad);
        if (beeld is null)
        {
            _status.Text = "Dat beeld kon niet geopend worden (png, jpg, bmp of webp).";
            return;
        }

        _bronPad = pad;
        _bron.Source = beeld;
        _bronTekst.Visibility = Visibility.Collapsed;
        _status.Text = $"{Path.GetFileName(pad)} - {beeld.PixelWidth} × {beeld.PixelHeight}";
    }

    public async Task VerversAsync()
    {
        try
        {
            var lijst = (await Beeldservice.LijstAsync("video"))
                .Where(t => (t.BronBeeld is not null) == _vanBeeld && t.Bestand is not null && File.Exists(t.Bestand))
                .ToList();
            var handtekening = string.Join(",", lijst.Select(t => t.JobId));
            if (handtekening == _galerijHandtekening)
            {
                return;
            }

            _galerijHandtekening = handtekening;
            _galerijMelding.Text = lijst.Count == 0 ? "Nog niets gemaakt." : $"{lijst.Count} video's, nieuwste bovenaan. Klik om af te spelen.";
            _galerij.Children.Clear();
            foreach (var taak in lijst)
            {
                var knop = new HyperlinkButton
                {
                    Content = $"{taak.GemaaktOp.LocalDateTime:dd-MM HH:mm}  ·  {Onderdelen.Kort(taak.Prompt, 110)}",
                    Foreground = Bouw.Kleur("TextPrimaryBrush"),
                    Padding = new Thickness(0),
                };
                ToolTipService.SetToolTip(knop, taak.Prompt);
                knop.Click += async (_, _) => await SpeelAsync(taak);
                _galerij.Children.Add(knop);
            }
        }
        catch (Exception fout)
        {
            _galerijMelding.Text = $"De lijst kon niet geladen worden. {Beeldservice.Foutmelding(fout)}";
        }
    }

    // ---------------------------------------------------------------- maken

    private async Task MaakAsync()
    {
        var tekst = _omschrijving.Text.Trim();
        if (_vanBeeld && _bronPad is null)
        {
            _status.Text = "Kies eerst een beeld om te laten bewegen.";
            return;
        }

        if (!_vanBeeld && tekst.Length == 0)
        {
            _status.Text = "Beschrijf eerst de scène.";
            return;
        }

        var formaat = Onderdelen.Gekozen(_formaat).Split('x');
        if (Onderdelen.Gekozen(_model) == ComfyModel)
        {
            var (b, h) = (int.Parse(formaat[0], Bouw.Nl), int.Parse(formaat[1], Bouw.Nl));
            var frames = int.Parse(Onderdelen.Gekozen(_duur), Bouw.Nl);
            if (_vanBeeld)
            {
                await MaakViaComfyAsync(tekst, b, h, frames, _bronPad!, true);
            }
            else if (await MaakBeginbeeldAsync(tekst, b, h) is { } beginbeeld)
            {
                await MaakViaComfyAsync(tekst, b, h, frames, beginbeeld, false);
                _voorproef.Visibility = Visibility.Collapsed;
            }

            return;
        }

        ZetBezig(true);
        _status.Text = "Opdracht starten…";
        string? opmerking = null;
        try
        {
            // Precies wat er staat: niets vertaald (daarvoor is de knop Verbeter / vertaal).
            _lopend = await Beeldservice.StartAsync(new BeeldOpdracht
            {
                Soort = "video",
                BronBeeld = _vanBeeld ? _bronPad : null,
                Prompt = tekst,
                Negatief = _negatief.Text.Trim(),
                Frames = int.Parse(Onderdelen.Gekozen(_duur), Bouw.Nl),
                Videomodel = Onderdelen.Gekozen(_model),
                Breedte = int.Parse(formaat[0], Bouw.Nl),
                Hoogte = int.Parse(formaat[1], Bouw.Nl),
            }, new Progress<string>(t => _status.Text = opmerking + t));
            _stop.IsEnabled = true;
            App.AppLog.Schrijf("imagefunn", $"Video maken ({Onderdelen.Gekozen(_model)}, {(_vanBeeld ? "vanaf beeld" : "uit tekst")})");

            var voorproefNr = 0;
            while (true)
            {
                var stand = await Beeldservice.StatusAsync(_lopend);
                _status.Text = opmerking + stand.Stap;
                _voortgang.Value = stand.Voortgang;
                if (stand.VoorproefNr != voorproefNr && await Onderdelen.LaadBeeldAsync(stand.Voorproef) is { } voorproef)
                {
                    voorproefNr = stand.VoorproefNr;
                    _voorproef.Source = voorproef;
                    _voorproef.Visibility = Visibility.Visible;
                    _geenVideo.Visibility = Visibility.Collapsed;
                }

                if (stand.IsKlaar)
                {
                    await SpeelAsync(stand);
                    _status.Text = $"{opmerking}Klaar - seed {stand.Seed}.";
                    App.AppLog.Schrijf("imagefunn", "Video klaar");
                    await VerversAsync();
                    break;
                }

                if (stand.IsMislukt)
                {
                    _status.Text = opmerking + stand.Eindmelding;
                    App.AppLog.Schrijf("imagefunn", $"Video: {stand.Eindmelding}");
                    break;
                }

                await Task.Delay(Peilen);
            }
        }
        catch (Exception fout)
        {
            _status.Text = opmerking + Beeldservice.Foutmelding(fout);
        }
        finally
        {
            _lopend = null;
            ZetBezig(false);
            _voorproef.Visibility = Visibility.Collapsed;
            if (_getoond is null)
            {
                _geenVideo.Visibility = Visibility.Visible;
            }
        }
    }

    private async Task StopAsync()
    {
        if (_comfyTaak is { } comfy)
        {
            _stop.IsEnabled = false;
            _status.Text = await ComfyApi.AnnuleerAsync(comfy) ? "Stoppen…" : "Stoppen mislukt: de broker kent de taak niet (meer).";
            return;
        }

        if (_lopend is null)
        {
            return;
        }

        _stop.IsEnabled = false;
        try
        {
            await Beeldservice.StopAsync(_lopend);
            _status.Text = "Stoppen na de huidige stap…";
        }
        catch (Exception fout)
        {
            _status.Text = $"Stoppen mislukt: {Beeldservice.Foutmelding(fout)}";
        }
    }

    /// <summary>
    /// Een video met Wan 2.2 A14B via ComfyUI: de broker zet de taak in de wachtrij, maakt de videokaart vrij, start
    /// ComfyUI en stopt hem daarna weer. Hier alleen opdracht geven, volgen en het resultaat in de galerij zetten.
    /// De duur wordt omgerekend: de keuzes zijn beelden bij 24 per seconde (Wan 2.2 5B), A14B maakt er 16 per seconde.
    /// </summary>
    /// <summary>
    /// Tekst naar video met A14B: eerst tekent de beeldservice een beginbeeld bij de omschrijving (het standaard
    /// beeldmodel, rond 1 megapixel in de verhouding van het gekozen formaat), dat zolang als voorproef in beeld staat.
    /// Geeft het pad van het beeld, of null als het mislukte of gestopt werd.
    /// </summary>
    private async Task<string?> MaakBeginbeeldAsync(string prompt, int breedte, int hoogte)
    {
        var schaal = Math.Sqrt(1024.0 * 1024 / (breedte * hoogte));
        var (b, h) = ((int)Math.Round(breedte * schaal / 64) * 64, (int)Math.Round(hoogte * schaal / 64) * 64);
        ZetBezig(true);
        _status.Text = "Beginbeeld tekenen…";
        try
        {
            _lopend = await Beeldservice.StartAsync(new BeeldOpdracht { Soort = "beeld", Prompt = prompt, Breedte = b, Hoogte = h },
                new Progress<string>(t => _status.Text = $"Beginbeeld: {t}"));
            _stop.IsEnabled = true;
            App.AppLog.Schrijf("imagefunn", $"Tekst naar video via A14B: beginbeeld tekenen ({b}x{h})");
            while (true)
            {
                var stand = await Beeldservice.StatusAsync(_lopend);
                _status.Text = $"Beginbeeld: {stand.Stap}";
                _voortgang.Value = stand.Voortgang;
                if (stand.IsKlaar && stand.Bestand is { } pad)
                {
                    if (await Onderdelen.LaadBeeldAsync(pad) is { } beeld)
                    {
                        _voorproef.Source = beeld;
                        _voorproef.Visibility = Visibility.Visible;
                        _geenVideo.Visibility = Visibility.Collapsed;
                    }

                    return pad;
                }

                if (stand.IsMislukt || stand.IsKlaar)
                {
                    _status.Text = $"Beginbeeld: {stand.Eindmelding}";
                    return null;
                }

                await Task.Delay(Peilen);
            }
        }
        catch (Exception fout)
        {
            _status.Text = $"Beginbeeld: {Beeldservice.Foutmelding(fout)}";
            return null;
        }
        finally
        {
            _lopend = null;
            ZetBezig(false);
        }
    }

    private async Task MaakViaComfyAsync(string prompt, int breedte, int hoogte, int frames5b, string bron, bool vanBeeld)
    {
        if (prompt.Length == 0)
        {
            _status.Text = "Beschrijf eerst wat er beweegt.";
            return;
        }

        var seconden = Math.Round(frames5b / 24.0, 1);
        var seed = Random.Shared.Next(0, int.MaxValue);
        var negatief = _negatief.Text.Trim();
        ZetBezig(true);
        _status.Text = "Opdracht naar de broker…";
        try
        {
            var invoer = new Dictionary<string, object?>
            {
                ["bronbeeld"] = bron,
                ["prompt"] = prompt,
                ["seconden"] = seconden,
                ["breedte"] = breedte,
                ["hoogte"] = hoogte,
                ["seed"] = seed,
                ["tussenbeelden"] = _vloeiend.IsChecked == true ? 2 : 1,
            };
            if (negatief.Length > 0)
            {
                invoer["negatief"] = negatief;
            }

            var taak = await ComfyApi.StartAsync(ComfyWerkstroom, invoer, vanBeeld ? "Beeld naar video (A14B)" : "Tekst naar video (A14B)");
            _comfyTaak = taak.Id;
            _stop.IsEnabled = true;
            App.AppLog.Schrijf("imagefunn", $"Video maken via ComfyUI (A14B, {seconden} s, {breedte}x{hoogte})");

            while (!taak.IsAfgelopen)
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
                taak = await ComfyApi.TaakAsync(taak.Id);
                _status.Text = taak.Status == "wachtend" ? "Wacht op de videokaart (zie Nu bezig)…" : $"ComfyUI: {taak.Stand}";
                _voortgang.Value = taak.Voortgang ?? 0;
            }

            if (!taak.IsKlaar || taak.Bestanden.FirstOrDefault(b => b.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) is not { } mp4)
            {
                _status.Text = taak.Status == "geannuleerd" ? "Gestopt." : $"Mislukt: {taak.Fout ?? "geen video ontvangen."}";
                App.AppLog.Schrijf("imagefunn", $"Video via ComfyUI: {_status.Text}");
                return;
            }

            var maal = _vloeiend.IsChecked == true ? 2 : 1;
            // Bij Tekst naar video zonder bronbeeld in de galerij, anders staat hij bij Beeld naar video.
            var resultaat = ZetInGalerij(mp4, prompt, vanBeeld ? bron : null, breedte, hoogte, (((int)Math.Round(seconden * ComfyFps) / 4 * 4) * maal) + 1, seed);
            await SpeelAsync(resultaat);
            _status.Text = $"Klaar via ComfyUI (A14B{(maal > 1 ? ", vloeiend" : "")}) - seed {seed}.";
            App.AppLog.Schrijf("imagefunn", "Video via ComfyUI klaar");
            await VerversAsync();
        }
        catch (Exception fout)
        {
            _status.Text = $"Mislukt: {fout.Message}";
            App.AppLog.Schrijf("imagefunn", $"Video via ComfyUI mislukt: {fout.Message}");
        }
        finally
        {
            _comfyTaak = null;
            ZetBezig(false);
        }
    }

    /// <summary>
    /// Kopieert een ComfyUI-video naar de uitvoermap van ImageFunn als een gewone opdracht (map met video.mp4 en
    /// meta.json in de vorm van de beeldservice), zodat hij in "Eerder gemaakt" staat zodra de beeldservice zijn
    /// lijst opnieuw inleest (bij zijn volgende start; de broker heeft hem voor de taak al ontladen).
    /// </summary>
    private static BeeldJobStatus ZetInGalerij(string mp4, string prompt, string? bron, int breedte, int hoogte, int frames, int seed)
    {
        var id = Guid.NewGuid().ToString("N")[..12];
        var map = Path.Combine(Beeldservice.Uitvoermap, id);
        Directory.CreateDirectory(map);
        var bestand = Path.Combine(map, "video.mp4");
        File.Copy(mp4, bestand, overwrite: true);
        var nu = DateTimeOffset.UtcNow;
        var meta = new Dictionary<string, object?>
        {
            ["job_id"] = id,
            ["prompt"] = prompt,
            ["gemaakt_op"] = nu.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            ["status"] = "klaar",
            ["stap"] = "Klaar",
            ["voortgang"] = 1.0,
            ["bestand"] = bestand,
            ["breedte"] = breedte,
            ["hoogte"] = hoogte,
            ["stappen"] = null,
            ["soort"] = "video",
            ["bron_beeld"] = bron,
            ["frames"] = frames,
            ["videomodel"] = ComfyModel,
            ["beeldmodel"] = "",
            ["seed"] = seed,
            ["scenes"] = Array.Empty<object>(),
            ["modus"] = "sleutelbeelden",
            ["overgang"] = "zacht",
            ["stijl"] = "",
            ["cast"] = Array.Empty<object>(),
            ["fase"] = "",
            ["voorproef"] = null,
            ["voorproef_nr"] = 0,
            ["foutmelding"] = null,
        };
        File.WriteAllText(Path.Combine(map, "meta.json"), System.Text.Json.JsonSerializer.Serialize(meta));
        return new BeeldJobStatus
        {
            JobId = id,
            Prompt = prompt,
            GemaaktOp = nu,
            Status = "klaar",
            Stap = "Klaar",
            Voortgang = 1,
            Bestand = bestand,
            Breedte = breedte,
            Hoogte = hoogte,
            Seed = seed,
            Soort = "video",
            BronBeeld = bron,
        };
    }

    /// <summary>
    /// De negatieve prompt die het videomodel zelf gebruikt als er geen wordt meegestuurd (NEGATIEF_STANDAARD in
    /// ImageFunn.Image/videomodellen.py). Hier zichtbaar ingevuld, zodat je ziet en kunt aanpassen wat er meegaat.
    /// </summary>
    private const string NegatiefStandaard = "worst quality, inconsistent motion, blurry, jittery, distorted, static, still image";

    /// <summary>Laat het chatmodel de omschrijving vertalen en verbeteren, en zet het resultaat terug in het tekstvak.</summary>
    private async Task VerbeterAsync()
    {
        var tekst = _omschrijving.Text.Trim();
        if (tekst.Length == 0)
        {
            _status.Text = _vanBeeld ? "Beschrijf eerst de beweging." : "Beschrijf eerst de scène.";
            return;
        }

        ZetBezig(true);
        try
        {
            _status.Text = _vanBeeld ? "Beweging vertalen en verbeteren…" : "Scène vertalen en verbeteren…";
            var (verbeterd, fout) = await Promptschrijver.VerbeterAsync(tekst, _vanBeeld ? Promptsoort.Beweging : Promptsoort.Scene);
            if (verbeterd is not null)
            {
                _omschrijving.Text = verbeterd;
                _status.Text = "Verbeterd - lees en pas aan, en druk dan op Maak video.";
            }
            else
            {
                _status.Text = $"Verbeteren mislukt ({fout}). Je eigen tekst staat er nog.";
            }
        }
        finally
        {
            ZetBezig(false);
        }
    }

    private void ZetBezig(bool bezig)
    {
        _maak.IsEnabled = _verbeterKnop.IsEnabled = !bezig;
        _stop.IsEnabled = false;
        _voortgang.Value = 0;
        _voortgang.Visibility = bezig ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- afspelen en verwijderen

    private async Task SpeelAsync(BeeldJobStatus taak)
    {
        if (taak.Bestand is null || !File.Exists(taak.Bestand))
        {
            return;
        }

        try
        {
            var bestand = await StorageFile.GetFileFromPathAsync(taak.Bestand);
            _speler.Source = MediaSource.CreateFromStorageFile(bestand);
            if (_speler.MediaPlayer is { } speler)
            {
                speler.IsLoopingEnabled = true; // een korte animatie herhaalt zichzelf
            }
        }
        catch (Exception fout)
        {
            _status.Text = $"De video kon niet afgespeeld worden: {fout.Message}";
            return;
        }

        _getoond = taak;
        _speler.Visibility = Visibility.Visible;
        _geenVideo.Visibility = Visibility.Collapsed;
        _videoInfo.Text = $"{taak.Breedte} × {taak.Hoogte} · {taak.Videomodel} · seed {taak.Seed}\n{taak.Prompt}";
        _inMap.IsEnabled = _verwijder.IsEnabled = true;
    }

    private async Task VerwijderAsync()
    {
        if (_getoond is not { } taak
            || !await Onderdelen.BevestigAsync(XamlRoot, "Deze video verwijderen?", $"{Onderdelen.Kort(taak.Prompt, 120)}\n\nDe video wordt definitief verwijderd; dit kan niet ongedaan gemaakt worden."))
        {
            return;
        }

        // De speler houdt het bestand open: eerst loslaten.
        _speler.MediaPlayer?.Pause();
        _speler.Source = null;
        await Task.Delay(300);

        try
        {
            await Beeldservice.VerwijderAsync(taak.JobId);
        }
        catch (Exception fout)
        {
            _status.Text = $"Verwijderen mislukt: {Beeldservice.Foutmelding(fout)}";
            return;
        }

        _getoond = null;
        _speler.Visibility = Visibility.Collapsed;
        _geenVideo.Visibility = Visibility.Visible;
        _videoInfo.Text = "";
        _inMap.IsEnabled = _verwijder.IsEnabled = false;
        _status.Text = "Video verwijderd.";
        await VerversAsync();
    }
}
