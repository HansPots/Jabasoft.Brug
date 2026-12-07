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
/// tekent de beeldservice eerst een beginbeeld bij de omschrijving.
///
/// Het videomodel is te kiezen boven Kwaliteit (nu alleen Wan 2.2 A14B via ComfyUI), via de broker (die de
/// videokaart regelt), in twee fasen: Voorvertoning (de expert voor hoge ruis
/// legt beweging en kader vast) en Afmaken (de expert voor lage ruis maakt
/// precies die video af vanaf de bewaarde tussenstand). Zo is de voorvertoning
/// een echte voorproef van het eindresultaat, geen ander model.
///
/// Links de opdracht, rechts de video, onderaan wat eerder gemaakt is.
/// </summary>
public sealed class VideoScherm : UserControl, IVerversbaar, IOntvangtBeeld, IOntvangtBeelden
{
    private static readonly TimeSpan Peilen = TimeSpan.FromSeconds(1.5);

    /// <summary>Formaten in de verhouding van A14B; 832 × 480 is zijn eigen maat.</summary>
    private static readonly (string Tag, string Naam)[] FormatenTekst =
    [
        ("832x480", "Liggend 832 × 480"),
        ("480x832", "Staand 480 × 832"),
        ("640x640", "Vierkant 640 × 640"),
        ("1280x720", "Scherp liggend 1280 × 720 (lange rekentijd)"),
    ];

    /// <summary>Bij een bronbeeld volgt het formaat de verhouding van het beeld; de keuze is het aantal pixels.</summary>
    private static readonly (string Tag, string Naam)[] FormatenBeeld =
    [
        ("400000", "Normaal (±832 × 480)"),
        ("920000", "Scherp (±1280 × 720, lange rekentijd)"),
    ];

    /// <summary>De negatieve prompt van de werkstromen; telt alleen mee bij kwaliteit Goed (bij Snel is er geen guidance).</summary>
    private const string NegatiefStandaard = "static, frozen, blurry, distorted, deformed, low quality, flicker, jitter, text, watermark";

    /// <summary>
    /// De videomodellen in de keuzelijst: sleutel en naam. Een nieuw model testen: hier een regel bij, en bij
    /// <see cref="Werkstromen"/> de werkstroom ervoor (Comfy\werkstromen\&lt;werkstroom&gt;_fase1.json en _fase2.json).
    /// </summary>
    private static readonly (string Tag, string Naam)[] Videomodellen =
    [
        ("comfy_a14b", "Wan 2.2 A14B (ComfyUI)"),
    ];

    /// <summary>Per videomodel het begin van de namen van zijn werkstromen (met _fase1 en _fase2 erachter).</summary>
    private static readonly Dictionary<string, string> Werkstromen = new()
    {
        ["comfy_a14b"] = "wan22_a14b_i2v",
    };

    internal const int Fps = 16;

    private readonly bool _vanBeeld;

    private readonly Image _bron = new() { Stretch = Stretch.Uniform, MaxHeight = 260 };
    private readonly TextBlock _bronTekst;
    private string? _bronPad;
    private (int Breedte, int Hoogte)? _bronMaat;

    /// <summary>Alle gekozen beelden (meestal één); bij meer wordt elk een eigen video met dezelfde tekst en instellingen. <see cref="_bronPad"/> is het eerste.</summary>
    private List<string> _bronPaden = [];

    private readonly TextBlock _meerTekst = Bouw.Melding("");
    private readonly StackPanel _miniaturen = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly StackPanel _meerBron = new() { Spacing = 6, Visibility = Visibility.Collapsed };

    private readonly TextBox _omschrijving;
    private readonly ComboBox _videomodel;
    private readonly ComboBox _kwaliteit;
    private readonly ComboBox _duur;
    private readonly ComboBox _formaat;
    private readonly TextBox _negatief;
    private readonly CheckBox _vloeiend = new() { Content = "Vloeiend (tussenbeelden, 32 per seconde)", IsChecked = true };
    private readonly Button _maak;
    private readonly Button _afmaken;
    private readonly Button _helemaal;
    private readonly Button _verbeterKnop;
    private readonly Promptvolger _prompt;

    /// <summary>De omschrijving die in de wachtrij staat: alleen als hij zo gebleven is, komt de prompt ervoor in de plaats.</summary>
    private string _promptBron = "";
    private readonly Button _wachtrij;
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
    private string? _comfyTaak;

    /// <summary>Zolang het beginbeeld op zijn beurt bij de broker wacht: hiermee breekt Stop het af.</summary>
    private CancellationTokenSource? _wachten;

    /// <summary>De laatste voorvertoning, met alles wat Afmaken nodig heeft om precies die video af te maken.</summary>
    private Voorvertoning? _wachtend;

    private sealed record Voorvertoning(
        string Prompt, string Bron, bool VanBeeld, int Breedte, int Hoogte, int Seconden, int Seed, string Kwaliteit,
        string Negatief, string Mp4, string Tussenstand, string Videomodel);

    public VideoScherm(bool vanBeeld)
    {
        _vanBeeld = vanBeeld;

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
                Child = new StackPanel { Spacing = 8, Children = { vlak, _meerBron } },
            };
            _meerBron.Children.Add(_meerTekst);
            _meerBron.Children.Add(new ScrollViewer
            {
                Content = _miniaturen,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollMode = ScrollMode.Enabled,
                VerticalScrollMode = ScrollMode.Disabled,
            });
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
        _videomodel = Onderdelen.Keuze("Videomodel", Videomodellen, Videomodellen[0].Tag);
        _kwaliteit = Onderdelen.Keuze("Kwaliteit", Onderdelen.Kwaliteiten, "snel");
        _duur = Onderdelen.Keuze("Duur", Onderdelen.Duren, "3");
        _formaat = Onderdelen.Keuze("Formaat", vanBeeld ? FormatenBeeld : FormatenTekst, vanBeeld ? "400000" : "832x480");
        _negatief = new TextBox
        {
            Header = "Negatief - wat er niet in de video mag (telt alleen bij kwaliteit Goed)",
            PlaceholderText = "leeg = de standaard van de werkstroom",
            TextWrapping = TextWrapping.Wrap,
            Text = NegatiefStandaard,
        };

        // Voorvertoning stuurt precies wat er staat; Verbeter / vertaal zet de Engelse tekst van het chatmodel zichtbaar terug.
        _maak = Bouw.Knop("Voorvertoning", async (_, _) => await MaakAsync(meteenAf: false));
        ToolTipService.SetToolTip(_maak, "Fase 1: beweging en kader van de video, nog grof. Bevalt hij, dan maakt Afmaken precies deze video af; "
                                         + "zo niet, druk opnieuw (een andere seed) of pas de omschrijving aan.");
        _afmaken = Bouw.Knop("Afmaken", async (_, _) => await AfmakenAsync());
        ToolTipService.SetToolTip(_afmaken, "Fase 2: maakt de video van de voorvertoning af, met de instellingen van die voorvertoning.");
        _afmaken.IsEnabled = false;
        _helemaal = Bouw.Knop("Meteen helemaal", async (_, _) => await MaakAsync(meteenAf: true), "AccentBrushLight");
        ToolTipService.SetToolTip(_helemaal, "Voorvertoning en afmaken achter elkaar, zonder tussendoor te kijken.");
        _verbeterKnop = Bouw.Knop("Verbeter / vertaal", (_, _) => Verbeter(), "AccentBrushLight");
        ToolTipService.SetToolTip(_verbeterKnop, "Het chatmodel maakt van je omschrijving een Engelse prompt en zet die terug in het tekstvak. Gaat via de wachtrij.");
        _prompt = new Promptvolger(this, PromptStand);
        _stop = Bouw.Knop("Stop", async (_, _) => await StopAsync(), "TextMutedBrush");
        _stop.IsEnabled = false;
        _wachtrij = Bouw.Knop("Zet in wachtrij", async (_, _) => await ZetInWachtrijAsync(), "AccentBrushLight");
        ToolTipService.SetToolTip(_wachtrij, "Zet de video klaar in de wachtrij (ImageFunn › Wachtrij): voorvertoning en afmaken achter elkaar, zodra de videokaart vrij is. Je kunt dan meteen een volgende klaarzetten. Zijn er meerdere beelden gekozen, dan wordt elk een eigen video met dezelfde tekst en instellingen.");

        ToolTipService.SetToolTip(_kwaliteit, "Snel: 4 stappen (Lightning). Goed: de eerste helft zonder Lightning en met guidance - levendiger beweging, ongeveer twee keer zo lang.");
        ToolTipService.SetToolTip(_vloeiend, "RIFE rekent tussen elk paar beelden een extra beeld uit, zodat de 16 beelden per seconde van A14B er 32 worden. Kost een paar seconden extra, alleen bij afmaken.");
        var keuzes = Bouw.Kolommen(3, 16);
        Bouw.Zet(keuzes, _videomodel, 0, 0, 3);
        Bouw.Zet(keuzes, _kwaliteit, 1, 0);
        Bouw.Zet(keuzes, _duur, 1, 1);
        Bouw.Zet(keuzes, _formaat, 1, 2);
        foreach (var deel in new UIElement[]
                 {
                     _omschrijving, _negatief, Onderdelen.Knoppen(_verbeterKnop), keuzes, _vloeiend,
                     Onderdelen.Knoppen(_maak, _afmaken, _helemaal, _stop), Onderdelen.Knoppen(_wachtrij), _voortgang, _status,
                 })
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

        // Een video uit de wachtrij is klaar: Eerder gemaakt ververst, ook als je hier wachtte.
        Loaded += (_, _) => Beeldwachtrij.TaakKlaar += WachtrijTaakKlaar;
        Unloaded += (_, _) => Beeldwachtrij.TaakKlaar -= WachtrijTaakKlaar;
    }

    private async void WachtrijTaakKlaar(WachtrijOpdracht opdracht, WachtrijTaak taak, bool wachtrijLeeg)
    {
        if (opdracht.Soort != WachtrijOpdracht.Video)
        {
            return;
        }

        try
        {
            await VerversAsync();
        }
        catch (Exception fout)
        {
            App.AppLog.Schrijf("imagefunn", $"Wachtrij: lijst verversen mislukt ({fout.Message})");
        }
    }

    /// <summary>Een beeld om te laten bewegen, gekozen, gesleept of doorgegeven door een ander scherm.</summary>
    public Task OntvangAsync(string pad) => ZetBronnenAsync([pad]);

    /// <summary>Meerdere beelden om te laten bewegen: elk een eigen video, met dezelfde tekst en instellingen.</summary>
    public Task OntvangMeerAsync(IReadOnlyList<string> paden) => ZetBronnenAsync(paden);

    private async Task ZetBronnenAsync(IReadOnlyList<string> paden)
    {
        if (!_vanBeeld)
        {
            return;
        }

        var lijst = paden.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (lijst.Count == 0)
        {
            _status.Text = "Dat beeld kon niet geopend worden (png, jpg, bmp of webp).";
            return;
        }

        var beeld = await Onderdelen.LaadBeeldAsync(lijst[0]);
        if (beeld is null)
        {
            _status.Text = "Dat beeld kon niet geopend worden (png, jpg, bmp of webp).";
            return;
        }

        _bronPaden = lijst;
        _bronPad = lijst[0];
        _bronMaat = (beeld.PixelWidth, beeld.PixelHeight);
        _bron.Source = beeld;
        _bronTekst.Visibility = Visibility.Collapsed;
        _miniaturen.Children.Clear();
        _meerBron.Visibility = lijst.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (lijst.Count > 1)
        {
            _meerTekst.Text = $"{lijst.Count} beelden gekozen: elk wordt een eigen video, met dezelfde tekst en instellingen. Het eerste staat hierboven; gebruik Zet in wachtrij.";
            _status.Text = $"{lijst.Count} beelden gekozen. Beschrijf wat er beweegt en zet ze in de wachtrij.";
            foreach (var pad in lijst)
            {
                var klein = new Image { Height = 64, Stretch = Stretch.Uniform };
                ToolTipService.SetToolTip(klein, Path.GetFileName(pad));
                _miniaturen.Children.Add(klein);
                _ = VulMiniatuurAsync(klein, pad);
            }
        }
        else
        {
            _status.Text = $"{Path.GetFileName(lijst[0])} - {beeld.PixelWidth} × {beeld.PixelHeight}";
        }
    }

    private static async Task VulMiniatuurAsync(Image beeld, string pad)
    {
        if (await Onderdelen.LaadBeeldAsync(pad, 160) is { } klein)
        {
            beeld.Source = klein;
        }
    }

    public async Task VerversAsync()
    {
        try
        {
            // Wat in een uitgezette groep zit (ImageFunn › Content) is hier niet te zien: niet in de lijst, niet in de
            // speler en niet als bronbeeld.
            var verborgen = await Inhoudsopslag.VerborgenAsync();
            if (verborgen.IsVerborgen(_getoond?.Bestand))
            {
                MaakSpelerLeeg();
            }

            var zichtbaar = _bronPaden.Where(p => !verborgen.IsVerborgen(p)).ToList();
            if (zichtbaar.Count != _bronPaden.Count)
            {
                if (zichtbaar.Count == 0)
                {
                    _bronPaden = [];
                    _bronPad = null;
                    _bronMaat = null;
                    _bron.Source = null;
                    _bronTekst.Visibility = Visibility.Visible;
                    _meerBron.Visibility = Visibility.Collapsed;
                }
                else
                {
                    await ZetBronnenAsync(zichtbaar);
                }
            }

            var lijst = (await Beeldservice.LijstAsync("video"))
                .Where(t => (t.BronBeeld is not null) == _vanBeeld && t.Bestand is not null && File.Exists(t.Bestand)
                            && !verborgen.IsVerborgen(t.Bestand))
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

    /// <summary>De maat voor A14B: bij een bronbeeld in zijn verhouding met het gekozen aantal pixels, in veelvouden van 16.</summary>
    private (int Breedte, int Hoogte) Maat() => Maat(_bronMaat);

    private (int Breedte, int Hoogte) Maat((int Breedte, int Hoogte)? bronMaat)
    {
        var keuze = Onderdelen.Gekozen(_formaat);
        if (!_vanBeeld)
        {
            var delen = keuze.Split('x');
            return (int.Parse(delen[0], Bouw.Nl), int.Parse(delen[1], Bouw.Nl));
        }

        var (bw, bh) = bronMaat ?? (832, 480);
        var schaal = Math.Sqrt(double.Parse(keuze, Bouw.Nl) / (bw * bh));
        return (Math.Max(256, (int)Math.Round(bw * schaal / 16) * 16), Math.Max(256, (int)Math.Round(bh * schaal / 16) * 16));
    }

    /// <summary>
    /// Zet de video klaar in de wachtrij: voorvertoning en afmaken achter elkaar, met een eigen seed. Zijn er meerdere
    /// beelden gekozen, dan wordt elk een eigen video met dezelfde tekst en instellingen (de maat volgt per beeld zijn verhouding).
    /// </summary>
    private async Task ZetInWachtrijAsync()
    {
        var tekst = _omschrijving.Text.Trim();
        if (_vanBeeld && _bronPaden.Count == 0)
        {
            _status.Text = "Kies eerst een beeld om te laten bewegen.";
            return;
        }

        if (tekst.Length == 0)
        {
            _status.Text = _vanBeeld ? "Beschrijf eerst wat er beweegt." : "Beschrijf eerst de scène.";
            return;
        }

        var seconden = int.Parse(Onderdelen.Gekozen(_duur), Bouw.Nl);
        var kwaliteit = Onderdelen.Gekozen(_kwaliteit);
        var negatief = _negatief.Text.Trim();
        var tussenbeelden = _vloeiend.IsChecked == true ? 2 : 1;
        var model = Onderdelen.Gekozen(_videomodel);

        if (!_vanBeeld)
        {
            var (breedte, hoogte) = Maat();
            Beeldwachtrij.VoegVideoToe(tekst, null, breedte, hoogte, seconden, Random.Shared.Next(0, int.MaxValue), kwaliteit, negatief, tussenbeelden, model);
            _status.Text = "In de wachtrij gezet. Volg hem bij ImageFunn › Wachtrij; het resultaat komt hieronder bij Eerder gemaakt.";
            return;
        }

        var gezet = 0;
        foreach (var pad in _bronPaden.ToList())
        {
            (int Breedte, int Hoogte)? bronMaat = pad == _bronPad ? _bronMaat : null;
            if (bronMaat is null && await Onderdelen.LaadBeeldAsync(pad) is { } beeld)
            {
                bronMaat = (beeld.PixelWidth, beeld.PixelHeight);
            }

            var (breedte, hoogte) = Maat(bronMaat);
            Beeldwachtrij.VoegVideoToe(tekst, pad, breedte, hoogte, seconden, Random.Shared.Next(0, int.MaxValue), kwaliteit, negatief, tussenbeelden, model);
            gezet++;
        }

        _status.Text = gezet == 1
            ? "In de wachtrij gezet. Volg hem bij ImageFunn › Wachtrij; het resultaat komt hieronder bij Eerder gemaakt."
            : $"{gezet} video's in de wachtrij gezet, elk met een eigen seed. Volg ze bij ImageFunn › Wachtrij; de resultaten komen hieronder bij Eerder gemaakt.";
    }

    /// <summary>Fase 1 (en bij <paramref name="meteenAf"/> meteen fase 2): een nieuwe voorvertoning met een nieuwe seed.</summary>
    private async Task MaakAsync(bool meteenAf)
    {
        var tekst = _omschrijving.Text.Trim();
        if (_vanBeeld && _bronPad is null)
        {
            _status.Text = "Kies eerst een beeld om te laten bewegen.";
            return;
        }

        if (_bronPaden.Count > 1)
        {
            _status.Text = "Er zijn meerdere beelden gekozen: die gaan samen via Zet in wachtrij (elk een eigen video). Kies één beeld om hier een voorvertoning te maken.";
            return;
        }

        if (tekst.Length == 0)
        {
            _status.Text = _vanBeeld ? "Beschrijf eerst wat er beweegt." : "Beschrijf eerst de scène.";
            return;
        }

        var (breedte, hoogte) = Maat();
        var bron = _bronPad;
        if (!_vanBeeld)
        {
            bron = await MaakBeginbeeldAsync(tekst, breedte, hoogte);
            if (bron is null)
            {
                return;
            }
        }

        var videomodel = Onderdelen.Gekozen(_videomodel);
        var kwaliteit = Onderdelen.Gekozen(_kwaliteit);
        var seconden = int.Parse(Onderdelen.Gekozen(_duur), Bouw.Nl);
        var seed = Random.Shared.Next(0, int.MaxValue);
        var negatief = _negatief.Text.Trim();
        var invoer = Invoer(tekst, bron!, breedte, hoogte, seconden, seed, kwaliteit, negatief);

        _wachtend = null;
        _afmaken.IsEnabled = false;
        App.AppLog.Schrijf("imagefunn", $"Video: voorvertoning ({videomodel} {kwaliteit}, {seconden} s, {breedte}x{hoogte})");
        var taak = await DraaiAsync(Werkstroom(videomodel) + "_fase1", invoer, Onderdeel("voorvertoning"), "Voorvertoning");
        if (taak is null)
        {
            return;
        }

        var mp4 = taak.Bestanden.FirstOrDefault(b => b.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase));
        var latent = taak.Bestanden.FirstOrDefault(b => b.EndsWith(".latent", StringComparison.OrdinalIgnoreCase));
        if (mp4 is null || latent is null)
        {
            _status.Text = "Mislukt: ComfyUI gaf geen voorvertoning of tussenstand terug.";
            return;
        }

        _wachtend = new Voorvertoning(tekst, bron!, _vanBeeld, breedte, hoogte, seconden, seed, kwaliteit, negatief, mp4, latent, videomodel);
        if (meteenAf)
        {
            await AfmakenAsync();
            return;
        }

        await SpeelPadAsync(mp4);
        _getoond = null;
        _inMap.IsEnabled = _verwijder.IsEnabled = false;
        _videoInfo.Text = $"Voorvertoning - nog grof, maar beweging en kader zijn die van de afgemaakte video.\n{breedte} × {hoogte} · {seconden} s · {kwaliteit} · seed {seed}";
        _afmaken.IsEnabled = true;
        _status.Text = "Voorvertoning klaar. Bevalt hij: Afmaken. Zo niet: opnieuw Voorvertoning (andere seed) of de omschrijving aanpassen.";
    }

    /// <summary>Fase 2: maakt de laatste voorvertoning af, met precies de instellingen waarmee die gemaakt is.</summary>
    private async Task AfmakenAsync()
    {
        if (_wachtend is not { } v)
        {
            return;
        }

        var maal = _vloeiend.IsChecked == true ? 2 : 1;
        var invoer = Invoer(v.Prompt, v.Bron, v.Breedte, v.Hoogte, v.Seconden, v.Seed, v.Kwaliteit, v.Negatief);
        invoer["latent"] = v.Tussenstand;
        invoer["tussenbeelden"] = maal;
        _afmaken.IsEnabled = false;
        App.AppLog.Schrijf("imagefunn", $"Video: afmaken ({v.Videomodel})");
        var taak = await DraaiAsync(Werkstroom(v.Videomodel) + "_fase2", invoer, Onderdeel("afmaken"), "Afmaken");
        if (taak?.Bestanden.FirstOrDefault(b => b.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) is not { } mp4)
        {
            if (taak is not null)
            {
                _status.Text = "Mislukt: ComfyUI gaf geen video terug.";
            }

            _afmaken.IsEnabled = _wachtend is not null;
            return;
        }

        _wachtend = null;
        // Bij Tekst naar video zonder bronbeeld in de galerij, anders staat hij bij Beeld naar video.
        var resultaat = ZetInGalerij(mp4, v.Prompt, v.VanBeeld ? v.Bron : null, v.Breedte, v.Hoogte, (v.Seconden * Fps / 4 * 4 * maal) + 1, v.Seed, v.Kwaliteit, v.Videomodel);
        await SpeelAsync(resultaat);
        _status.Text = $"Klaar (A14B {v.Kwaliteit}{(maal > 1 ? ", vloeiend" : "")}) - seed {v.Seed}.";
        App.AppLog.Schrijf("imagefunn", "Video klaar");
        await VerversAsync();
    }

    internal static string Werkstroom(string videomodel) =>
        Werkstromen.TryGetValue(videomodel, out var werkstroom) ? werkstroom : Werkstromen[Videomodellen[0].Tag];

    private string Onderdeel(string fase) => $"{(_vanBeeld ? "Beeld naar video" : "Tekst naar video")} ({fase})";

    internal static Dictionary<string, object?> Invoer(string prompt, string bron, int breedte, int hoogte, int seconden, int seed, string kwaliteit, string negatief)
    {
        var invoer = new Dictionary<string, object?>
        {
            ["bronbeeld"] = bron,
            ["prompt"] = prompt,
            ["seconden"] = seconden,
            ["breedte"] = breedte,
            ["hoogte"] = hoogte,
            ["seed"] = seed,
            ["kwaliteit"] = kwaliteit,
        };
        if (negatief.Length > 0)
        {
            invoer["negatief"] = negatief;
        }

        return invoer;
    }

    /// <summary>Eén ComfyUI-taak via de broker: starten, volgen en de afgeronde taak teruggeven (null bij mislukken of stoppen).</summary>
    private async Task<ComfyTaak?> DraaiAsync(string werkstroom, Dictionary<string, object?> invoer, string onderdeel, string wat)
    {
        ZetBezig(true);
        _status.Text = $"{wat}: opdracht naar de broker…";
        try
        {
            var taak = await ComfyApi.StartAsync(werkstroom, invoer, onderdeel);
            _comfyTaak = taak.Id;
            _stop.IsEnabled = true;
            while (!taak.IsAfgelopen)
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
                taak = await ComfyApi.TaakAsync(taak.Id);
                _status.Text = taak.Status == "wachtend" ? $"{wat}: wacht op de videokaart (zie Nu bezig)…" : $"{wat}: {taak.Stand}";
                _voortgang.Value = taak.Voortgang ?? 0;
            }

            if (taak.IsKlaar)
            {
                return taak;
            }

            _status.Text = taak.Status == "geannuleerd" ? "Gestopt." : $"Mislukt: {taak.Fout ?? "onbekende fout"}";
            App.AppLog.Schrijf("imagefunn", $"Video ({wat}): {_status.Text}");
            return null;
        }
        catch (Exception fout)
        {
            _status.Text = $"Mislukt: {fout.Message}";
            App.AppLog.Schrijf("imagefunn", $"Video ({wat}) mislukt: {fout.Message}");
            return null;
        }
        finally
        {
            _comfyTaak = null;
            ZetBezig(false);
            _voorproef.Visibility = Visibility.Collapsed;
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
            if (_wachten is not null)
            {
                _stop.IsEnabled = false;
                _wachten.Cancel();
            }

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
    /// Tekst naar video: A14B is beeld-naar-video, dus eerst tekent de beeldservice een beginbeeld bij de omschrijving
    /// (het standaard beeldmodel, rond 1 megapixel in de verhouding van het gekozen formaat), dat zolang in beeld staat.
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
            _wachten = new CancellationTokenSource();
            _stop.IsEnabled = true;
            _lopend = await Beeldservice.StartAsync(new BeeldOpdracht { Soort = "beeld", Prompt = prompt, Breedte = b, Hoogte = h },
                new Progress<string>(t =>
                {
                    if (_lopend is null && _wachten is not null)
                    {
                        _status.Text = $"Beginbeeld: {t}";
                    }
                }), _wachten.Token);
            _stop.IsEnabled = true;
            App.AppLog.Schrijf("imagefunn", $"Tekst naar video: beginbeeld tekenen ({b}x{h})");
            while (true)
            {
                var stand = await Beeldservice.StatusAsync(_lopend);
                _status.Text = $"Beginbeeld: {stand.Stap}";
                _voortgang.Value = stand.Voortgang;
                if (stand.IsKlaar && stand.Bestand is { } pad)
                {
                    if (await Onderdelen.LaadBeeldAsync(pad) is { } beeld)
                    {
                        _speler.MediaPlayer?.Pause();
                        _speler.Visibility = Visibility.Collapsed;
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
            _wachten = null;
            _lopend = null;
            ZetBezig(false);
        }
    }

    /// <summary>
    /// Kopieert een ComfyUI-video naar de uitvoermap van ImageFunn als een gewone opdracht (map met video.mp4 en
    /// meta.json in de vorm van de beeldservice). De beeldservice leest nieuwe mappen bij elke lijst in, dus hij staat
    /// meteen in "Eerder gemaakt".
    /// </summary>
    internal static BeeldJobStatus ZetInGalerij(string mp4, string prompt, string? bron, int breedte, int hoogte, int frames, int seed, string kwaliteit, string videomodel)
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
            ["videomodel"] = videomodel,
            ["kwaliteit"] = kwaliteit,
            ["beeldmodel"] = "",
            ["seed"] = seed,
            ["scenes"] = Array.Empty<object>(),
            ["modus"] = "sleutelbeelden",
            ["overgang"] = "zacht",
            ["stijl"] = "",
            ["cast"] = Array.Empty<object>(),
            ["fase"] = "",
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
            Kwaliteit = kwaliteit,
        };
    }

    /// <summary>Zet de omschrijving in de wachtrij om het chatmodel haar te laten vertalen en verbeteren.</summary>
    private void Verbeter()
    {
        var tekst = _omschrijving.Text.Trim();
        if (tekst.Length == 0)
        {
            _status.Text = _vanBeeld ? "Beschrijf eerst de beweging." : "Beschrijf eerst de scène.";
            return;
        }

        _promptBron = tekst;
        _prompt.Vraag(tekst, _vanBeeld ? Promptsoort.Beweging : Promptsoort.Scene);
    }

    /// <summary>De stand van de prompt in de wachtrij; is hij klaar, dan komt hij in het tekstvak.</summary>
    private void PromptStand(WachtrijTaak? taak)
    {
        var wacht = taak?.Status is WachtrijTaak.Wachtend or WachtrijTaak.Bezig;
        _verbeterKnop.IsEnabled = !wacht;
        if (taak is null)
        {
            _status.Text = "De prompt is uit de wachtrij gehaald. Je eigen tekst staat er nog.";
        }
        else if (wacht)
        {
            _status.Text = Promptvolger.Wachttekst(taak);
        }
        else if (taak.Tekst is not { } verbeterd || taak.Status != WachtrijTaak.Klaar)
        {
            _status.Text = $"Verbeteren mislukt ({taak.Melding}). Je eigen tekst staat er nog.";
        }
        else if (_omschrijving.Text.Trim() != _promptBron)
        {
            _status.Text = "De prompt is klaar, maar je hebt de tekst intussen aangepast; hij staat bij ImageFunn › Wachtrij.";
        }
        else
        {
            _omschrijving.Text = verbeterd;
            _status.Text = "Verbeterd - lees en pas aan, en druk dan op Voorvertoning.";
        }
    }

    private void ZetBezig(bool bezig)
    {
        _maak.IsEnabled = _helemaal.IsEnabled = _verbeterKnop.IsEnabled = !bezig;
        if (bezig)
        {
            _afmaken.IsEnabled = false;
        }

        _stop.IsEnabled = false;
        _voortgang.Value = 0;
        _voortgang.Visibility = bezig ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- afspelen en verwijderen

    private async Task<bool> SpeelPadAsync(string pad)
    {
        if (!File.Exists(pad))
        {
            return false;
        }

        try
        {
            var bestand = await StorageFile.GetFileFromPathAsync(pad);
            _speler.Source = MediaSource.CreateFromStorageFile(bestand);
            if (_speler.MediaPlayer is { } speler)
            {
                speler.IsLoopingEnabled = true; // een korte animatie herhaalt zichzelf
            }
        }
        catch (Exception fout)
        {
            _status.Text = $"De video kon niet afgespeeld worden: {fout.Message}";
            return false;
        }

        _voorproef.Visibility = Visibility.Collapsed;
        _speler.Visibility = Visibility.Visible;
        _geenVideo.Visibility = Visibility.Collapsed;
        return true;
    }

    private async Task SpeelAsync(BeeldJobStatus taak)
    {
        if (taak.Bestand is null || !await SpeelPadAsync(taak.Bestand))
        {
            return;
        }

        _getoond = taak;
        _videoInfo.Text = $"{taak.Breedte} × {taak.Hoogte} · {Beschrijf(taak)} · seed {taak.Seed}\n{taak.Prompt}";
        _inMap.IsEnabled = _verwijder.IsEnabled = true;
    }

    /// <summary>Welk model een video maakte; oude video's kunnen nog van Wan 2.2 5B zijn.</summary>
    private static string Beschrijf(BeeldJobStatus taak) =>
        taak.Videomodel is "" ? $"{Videomodellen[0].Naam} ({taak.Kwaliteit})"
        : Videomodellen.FirstOrDefault(m => m.Tag == taak.Videomodel).Naam is { } naam ? $"{naam} ({taak.Kwaliteit})"
        : $"Wan 2.2 5B ({taak.Videomodel}, oud)";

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

        MaakSpelerLeeg();
        _status.Text = "Video verwijderd.";
        await VerversAsync();
    }

    private void MaakSpelerLeeg()
    {
        _speler.MediaPlayer?.Pause();
        _speler.Source = null;
        _getoond = null;
        _speler.Visibility = Visibility.Collapsed;
        _geenVideo.Visibility = Visibility.Visible;
        _videoInfo.Text = "";
        _inMap.IsEnabled = _verwijder.IsEnabled = false;
    }
}
