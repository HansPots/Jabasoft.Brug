using Jabasoft.Brug.App.Diensten;
using Jabasoft.Brug.App.Layout;
using Jabasoft.Brug.App.Modules.AiStudio.Analyse;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Line = Microsoft.UI.Xaml.Shapes.Line;
using Polygon = Microsoft.UI.Xaml.Shapes.Polygon;
using Windows.Foundation;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>
/// AI Studio › Afhankelijkheden: welke projecten op elkaar leunen, gelezen uit de projectbestanden zelf (zonder AI,
/// dus exact). Getekend in lagen: bovenin wat op de rest leunt, onderin het fundament; elke pijl loopt naar beneden.
/// Klik een project aan, dan lichten zijn verbindingen op en staan rechts zijn verwijzingen, gebruikers en pakketten.
/// Op verzoek legt het chatmodel uit hoe de oplossing in elkaar zit, met alleen deze lijst als bron. Overgenomen uit
/// de oude AI Studio (Dependency).
///
/// Weergave "Binnen {project}" tekent de binnenkant van één project: per namespace (vrijwel altijd een map) een blok,
/// met pijlen voor wie wie gebruikt, gelezen uit de broncode (<see cref="Binnenkant"/>). Heeft de oplossing maar één
/// project, dan opent het scherm daarop. Namespaces die elkaar over en weer gebruiken staan in een kring en krijgen
/// een dikkere, donkere rand.
/// </summary>
public sealed class AfhankelijkhedenScherm : UserControl, IVerversbaar
{
    private const double BlokBreedte = 240;
    private const double BlokHoogte = 64;
    private const double RuimteHorizontaal = 32;
    private const double RuimteVerticaal = 80;

    private const string UitlegSysteemBericht =
        "Je krijgt de projectverwijzingen van een .NET-oplossing, gelezen uit de csproj-bestanden. " +
        "Leg in het Nederlands kort uit hoe deze oplossing in elkaar zit: welke lagen er zijn, " +
        "wat het fundament is, en wat opvalt (bijvoorbeeld een project waar alles op leunt, of een " +
        "verwijzing die niet in de lijn past). Verzin niets bij; gebruik alleen wat er staat. " +
        "Hooguit tien zinnen, geen opsomming van alles wat er al staat.";

    private const string VraagSysteemBericht =
        "Je krijgt de afhankelijkheden van een .NET-oplossing of -project, gelezen uit de bestanden zelf, en daarna " +
        "een vraag over één onderdeel ervan. Beantwoord die vraag in het Nederlands, kort en concreet. Gebruik alleen " +
        "wat in de gegevens staat; zeg het eerlijk als die niet genoeg zijn voor een antwoord. Verzin niets bij.";

    private const string BinnenkantSysteemBericht =
        "Je krijgt de namespaces van één .NET-project, gelezen uit de broncode: per namespace hoeveel bestanden en " +
        "regels, en welke andere namespaces hij gebruikt (tussen haakjes in hoeveel van zijn bestanden). " +
        "Leg in het Nederlands kort uit hoe dit project in elkaar zit: welke lagen er zijn, wat het fundament is, " +
        "wat het meest gebruikt wordt, en wat opvalt (bijvoorbeeld kringen, of een onderdeel dat op te veel leunt). " +
        "Verzin niets bij; gebruik alleen wat er staat. Hooguit tien zinnen.";

    /// <summary>Een blok in de tekening: een project of een namespace.</summary>
    private sealed record Blok(string Id, string Naam, string Onder, int Laag, string Tip, bool Kring);

    /// <summary>Een pijl: Van leunt op Naar, Gewicht is hoe vaak (bij namespaces: in hoeveel bestanden).</summary>
    private sealed record Verbinding(string Van, string Naar, int Gewicht);

    private readonly Canvas _tekening = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly TextBlock _stand = Bouw.Melding("");
    private readonly StackPanel _details = new() { Spacing = 4 };
    private readonly TextBlock _detailTitel = Bouw.Kop("Project");
    private readonly TextBlock _uitleg = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    private readonly Button _uitlegKnop;

    // Klik een blok aan: hier komt een algemene vraag over dat onderdeel (voor elk project dezelfde, alleen de naam
    // wisselt), aan te passen voor je hem aan het chatmodel stelt. Het antwoord komt in Uitleg.
    private readonly TextBox _vraag = new()
    {
        Header = "Vraag over het gekozen onderdeel",
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        MinHeight = 80,
    };
    private readonly Button _vraagKnop;
    private readonly StackPanel _vraagVak = new() { Spacing = 10, Visibility = Visibility.Collapsed };
    private readonly ComboBox _weergave = new() { Header = "Weergave", MinWidth = 360 };
    private readonly List<string> _weergavePaden = [];
    private readonly Dictionary<string, Binnenkantbeeld> _binnenkanten = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<Blok> _blokLijst = [];
    private IReadOnlyList<Verbinding> _verbindingen = [];
    private Binnenkantbeeld? _binnen;
    private bool _vullen;

    private readonly Dictionary<string, Border> _blokken = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Van, string Naar, Line Lijn, Polygon Punt)> _pijlen = [];
    private IReadOnlyList<Projectknoop> _knopen = [];
    private string _gekozen = "";
    private bool _gelezen;
    private bool _bezig;

    public AfhankelijkhedenScherm()
    {
        _uitleg.Style = Bouw.Stijl("WaardeStijl");
        _uitleg.TextWrapping = TextWrapping.Wrap;
        _uitleg.TextTrimming = TextTrimming.None;
        _uitlegKnop = Bouw.Knop("Leg uit", async (_, _) => await UitlegAsync());
        _vraagKnop = Bouw.Knop("Vraag het model", async (_, _) => await UitlegAsync(_vraag.Text.Trim()));
        ToolTipService.SetToolTip(_vraagKnop, "Stelt deze vraag aan het chatmodel, met de tekening als bron. Het antwoord komt in Uitleg.");
        _vraagVak.Children.Add(_vraag);
        _vraagVak.Children.Add(_vraagKnop);
        ToolTipService.SetToolTip(_uitlegKnop, "Het chatmodel vertelt hoe deze oplossing (of bij Binnen: dit project) in elkaar zit, met alleen de tekening als bron.");
        _tekening.Tapped += (_, _) => Kies("");
        _weergave.SelectionChanged += async (_, _) =>
        {
            if (!_vullen)
            {
                await ToonWeergaveAsync();
            }
        };

        // Links de tekening met de uitleg eronder (tot onderaan het venster), rechts Oplossing boven Project. Alles
        // schuift: een greep tussen de kolommen en een greep tussen de rijen van elke kolom. De maten worden onthouden
        // (indeling.json); de verversknop in de actiebalk zet ze terug op de basis.
        var tekening = Bouw.Paneel("Afhankelijkheden", new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Enabled,
            Content = new Border { Padding = new Thickness(8), Child = _tekening },
        });
        var uitleg = Bouw.Paneel("Uitleg", new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _uitleg });
        var oplossing = Bouw.Paneel("Oplossing", new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel { Spacing = 10, Children = { _stand, _weergave, _uitlegKnop, _vraagVak } },
        });
        var details = Bouw.Paneel("Project", new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel { Spacing = 8, Children = { _detailTitel, _details } },
        });
        _weergave.MinWidth = 0;
        _weergave.HorizontalAlignment = HorizontalAlignment.Stretch;

        Content = new Blokkenraster("aistudio.afhankelijkheden",
            Blokkenraster.Rest(1, Blokkenraster.Deel(tekening, 2), Blokkenraster.Deel(uitleg, 1)),
            Blokkenraster.Kolom(420, Blokkenraster.Vast(oplossing, 360), Blokkenraster.Deel(details)));

        _stand.Text = "Ophalen…";
        ToonDetails();
        HuidigProject.Gewijzigd += (_, _) => DispatcherQueue.TryEnqueue(async () => await LeesAsync());
        Loaded += async (_, _) =>
        {
            if (!_gelezen)
            {
                await LeesAsync();
            }
        };
    }

    /// <summary>De verversknop in de actiebalk: de oplossing opnieuw lezen (rechtsklik zet de indeling terug).</summary>
    public async Task VerversAsync()
    {
        _binnenkanten.Clear();
        await LeesAsync();
    }

    /// <summary>De projectbestanden lezen (op de achtergrond: een grote oplossing kan even duren) en tekenen.</summary>
    private async Task LeesAsync()
    {
        _gelezen = true;
        _uitleg.Text = "";
        var pad = HuidigProject.Pad;
        if (string.IsNullOrWhiteSpace(pad) || !File.Exists(pad))
        {
            _knopen = [];
            Teken();
            _stand.Text = "Kies eerst een project op AI Studio › Project.";
            return;
        }

        _stand.Text = "Ophalen…";
        var knopen = await Task.Run(() => Afhankelijkheden.Lees(pad));
        if (!string.Equals(pad, HuidigProject.Pad, StringComparison.OrdinalIgnoreCase))
        {
            return;  // intussen een ander project gekozen
        }

        _knopen = knopen;
        _binnenkanten.Clear();
        App.AppLog.Schrijf("aistudio", $"Afhankelijkheden {Path.GetFileName(pad)}: {_knopen.Count} projecten");

        // Keuzelijst: alle projecten samen, of de binnenkant van één project. Eén project: meteen de binnenkant.
        _vullen = true;
        _weergave.Items.Clear();
        _weergavePaden.Clear();
        _weergave.Items.Add($"Projecten ({_knopen.Count})");
        _weergavePaden.Add("");
        foreach (var knoop in _knopen.OrderBy(k => k.Naam, StringComparer.OrdinalIgnoreCase))
        {
            _weergave.Items.Add($"Binnen {knoop.Naam}");
            _weergavePaden.Add(knoop.Pad);
        }

        _weergave.SelectedIndex = _knopen.Count == 1 ? 1 : 0;
        _vullen = false;
        await ToonWeergaveAsync();
    }

    /// <summary>Tekent wat de keuzelijst aanwijst: de projecten, of de namespaces binnen één project.</summary>
    private async Task ToonWeergaveAsync()
    {
        var index = Math.Max(0, _weergave.SelectedIndex);
        var projectPad = index < _weergavePaden.Count ? _weergavePaden[index] : "";
        _uitleg.Text = "";
        if (projectPad.Length == 0)
        {
            _binnen = null;
            _blokLijst = [.. _knopen.Select(k => new Blok(k.Pad, k.Naam, k.Pakketten.Count > 0 ? $"{k.Pakketten.Count} pakketten" : "", k.Laag, k.Pad, false))];
            var bekend = _knopen.Select(k => k.Pad).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _verbindingen = [.. _knopen.SelectMany(k => k.Projecten
                .Select(v => Path.GetFullPath(v))
                .Where(bekend.Contains)
                .Select(v => new Verbinding(k.Pad, v, 1)))];
            Teken();
            _stand.Text = $"{Path.GetFileName(HuidigProject.Pad)}: {_knopen.Count} projecten, {_knopen.Sum(k => k.Pakketten.Count)} pakketverwijzingen, "
                          + $"{_knopen.Select(k => k.Laag).DefaultIfEmpty(-1).Max() + 1} lagen.";
            return;
        }

        _stand.Text = "Ophalen…";
        if (!_binnenkanten.TryGetValue(projectPad, out var beeld))
        {
            beeld = await Task.Run(() => Binnenkant.Lees(projectPad));
            _binnenkanten[projectPad] = beeld;
        }

        if (index != _weergave.SelectedIndex && _weergave.SelectedIndex >= 0)
        {
            return;  // intussen een andere weergave gekozen
        }

        _binnen = beeld;
        _blokLijst = [.. beeld.Knopen.Select(k => new Blok(k.Naam, k.KorteNaam,
            $"{k.Bestanden} {(k.Bestanden == 1 ? "bestand" : "bestanden")} · {Bouw.Getal(k.Regels)} regels",
            k.Laag, k.Map.Length > 0 ? $"{k.Naam}\n{k.Map}" : k.Naam, k.InKring))];
        _verbindingen = [.. beeld.Knopen.SelectMany(k => k.LeuntOp.Select(p => new Verbinding(k.Naam, p.Key, p.Value)))];
        Teken();
        var kring = beeld.Knopen.Count(k => k.InKring);
        _stand.Text = $"{beeld.Project}: {beeld.Knopen.Count} namespaces, {beeld.Verbindingen} verbindingen, "
                      + $"{beeld.Knopen.Select(k => k.Laag).DefaultIfEmpty(-1).Max() + 1} lagen"
                      + (kring > 0 ? $", {kring} in een kring (dikke donkere rand)." : ", geen kringen.");
        App.AppLog.Schrijf("aistudio", $"Afhankelijkheden binnen {beeld.Project}: {beeld.Knopen.Count} namespaces, {beeld.Verbindingen} verbindingen");
    }

    /// <summary>Lagen van boven (leunt op de rest) naar onder (het fundament), elke laag gecentreerd.</summary>
    private void Teken()
    {
        _tekening.Children.Clear();
        _blokken.Clear();
        _pijlen.Clear();
        _gekozen = "";
        ToonDetails();
        if (_blokLijst.Count == 0)
        {
            _tekening.Width = _tekening.Height = 0;
            return;
        }

        var plek = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase);
        var lagen = _blokLijst.GroupBy(k => k.Laag).OrderByDescending(g => g.Key).ToList();
        var breedste = lagen.Max(g => g.Count());
        var totaal = (breedste * BlokBreedte) + ((breedste - 1) * RuimteHorizontaal);
        for (var rij = 0; rij < lagen.Count; rij++)
        {
            var inLaag = lagen[rij].OrderBy(k => k.Naam, StringComparer.OrdinalIgnoreCase).ToList();
            var breedte = (inLaag.Count * BlokBreedte) + ((inLaag.Count - 1) * RuimteHorizontaal);
            var begin = (totaal - breedte) / 2;
            for (var kolom = 0; kolom < inLaag.Count; kolom++)
            {
                plek[inLaag[kolom].Id] = new Point(begin + (kolom * (BlokBreedte + RuimteHorizontaal)), rij * (BlokHoogte + RuimteVerticaal));
            }
        }

        // Eerst de pijlen, dan de blokken: zo liggen de blokken erbovenop.
        foreach (var verbinding in _verbindingen)
        {
            if (plek.TryGetValue(verbinding.Naar, out var naar) && plek.TryGetValue(verbinding.Van, out var van))
            {
                TekenPijl(verbinding, van, naar);
            }
        }

        foreach (var blok in _blokLijst)
        {
            TekenBlok(blok, plek[blok.Id]);
        }

        _tekening.Width = totaal;
        _tekening.Height = (lagen.Count * (BlokHoogte + RuimteVerticaal)) - RuimteVerticaal + 4;
    }

    private void TekenBlok(Blok knoop, Point plek)
    {
        var naam = new TextBlock
        {
            Text = knoop.Naam,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = Bouw.Kleur("TextPrimaryBrush"),
        };
        var inhoud = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { naam } };
        if (knoop.Onder.Length > 0)
        {
            inhoud.Children.Add(new TextBlock
            {
                Text = knoop.Onder,
                HorizontalAlignment = HorizontalAlignment.Center,
                FontSize = Bouw.Maat("FontSizeTiny"),
                Foreground = Bouw.Kleur("TextMutedBrush"),
            });
        }

        var blok = new Border
        {
            Width = BlokBreedte,
            Height = BlokHoogte,
            BorderThickness = new Thickness(2),
            BorderBrush = Bouw.Kleur(knoop.Kring ? "AccentBrushDark" : "AccentBrush"),
            Background = Bouw.Kleur("BackgroundBrush"),
            CornerRadius = new CornerRadius(12, 12, 12, 12),
            Padding = new Thickness(8, 0, 8, 0),
            Child = inhoud,
        };
        if (knoop.Kring)
        {
            blok.BorderThickness = new Thickness(4);
        }

        ToolTipService.SetToolTip(blok, knoop.Tip);
        blok.Tapped += (_, e) =>
        {
            e.Handled = true;
            Kies(knoop.Id);
        };
        Canvas.SetLeft(blok, plek.X);
        Canvas.SetTop(blok, plek.Y);
        _tekening.Children.Add(blok);
        _blokken[knoop.Id] = blok;
    }

    private void TekenPijl(Verbinding verbinding, Point van, Point naar)
    {
        var (vanPad, naarPad) = (verbinding.Van, verbinding.Naar);
        Point begin;
        Point eind;
        if (Math.Abs(van.Y - naar.Y) < 1)
        {
            // Zelfde laag (een kring): van zijkant naar zijkant, iets uit het midden zodat heen en terug niet samenvallen.
            var rechts = naar.X > van.X;
            var verschuiving = rechts ? -10 : 10;
            begin = new Point(rechts ? van.X + BlokBreedte : van.X, van.Y + (BlokHoogte / 2) + verschuiving);
            eind = new Point(rechts ? naar.X : naar.X + BlokBreedte, naar.Y + (BlokHoogte / 2) + verschuiving);
        }
        else if (naar.Y < van.Y)
        {
            begin = new Point(van.X + (BlokBreedte / 2), van.Y);
            eind = new Point(naar.X + (BlokBreedte / 2), naar.Y + BlokHoogte);
        }
        else
        {
            begin = new Point(van.X + (BlokBreedte / 2), van.Y + BlokHoogte);
            eind = new Point(naar.X + (BlokBreedte / 2), naar.Y);
        }

        var lijn = new Line { X1 = begin.X, Y1 = begin.Y, X2 = eind.X, Y2 = eind.Y, StrokeThickness = Dikte(verbinding, false), Stroke = Bouw.Kleur("BorderBrush") };
        if (verbinding.Gewicht > 1)
        {
            ToolTipService.SetToolTip(lijn, $"{verbinding.Gewicht} bestanden");
        }

        _tekening.Children.Add(lijn);

        var hoek = Math.Atan2(eind.Y - begin.Y, eind.X - begin.X);
        const double lengte = 10;
        const double spreiding = 0.4;
        var punt = new Polygon
        {
            Fill = Bouw.Kleur("BorderBrush"),
            Points =
            {
                eind,
                new Point(eind.X - (lengte * Math.Cos(hoek - spreiding)), eind.Y - (lengte * Math.Sin(hoek - spreiding))),
                new Point(eind.X - (lengte * Math.Cos(hoek + spreiding)), eind.Y - (lengte * Math.Sin(hoek + spreiding))),
            },
        };
        _tekening.Children.Add(punt);
        _pijlen.Add((vanPad, naarPad, lijn, punt));
    }

    /// <summary>Dikker naarmate meer bestanden de verbinding maken, met een grens zodat de tekening leesbaar blijft.</summary>
    private static double Dikte(Verbinding verbinding, bool opgelicht) =>
        (opgelicht ? 1 : 0) + 1.2 + Math.Min(3, Math.Log2(Math.Max(1, verbinding.Gewicht)) * 0.6);

    /// <summary>Een project kiezen (leeg = niets): het blok kleurt, zijn buren en pijlen blijven, de rest vervaagt.</summary>
    private void Kies(string pad)
    {
        _gekozen = pad;
        var niets = pad.Length == 0;
        ZetVraag(niets ? null : _blokLijst.FirstOrDefault(b => b.Id.Equals(pad, StringComparison.OrdinalIgnoreCase))?.Naam);
        var buren = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { pad };
        foreach (var pijl in _pijlen.Where(p => Raakt(p.Van, p.Naar, pad)))
        {
            buren.Add(pijl.Van);
            buren.Add(pijl.Naar);
        }

        foreach (var (blokPad, blok) in _blokken)
        {
            var gekozen = !niets && blokPad.Equals(pad, StringComparison.OrdinalIgnoreCase);
            blok.Opacity = niets || buren.Contains(blokPad) ? 1 : 0.3;
            blok.Background = Bouw.Kleur(gekozen ? "AccentBrush" : "BackgroundBrush");
            if (blok.Child is StackPanel inhoud)
            {
                foreach (var tekst in inhoud.Children.OfType<TextBlock>())
                {
                    var naam = ReferenceEquals(tekst, inhoud.Children[0]);
                    tekst.Foreground = Bouw.Kleur(gekozen ? "AccentForegroundBrush" : naam ? "TextPrimaryBrush" : "TextMutedBrush");
                }
            }
        }

        foreach (var pijl in _pijlen)
        {
            var raakt = !niets && Raakt(pijl.Van, pijl.Naar, pad);
            pijl.Lijn.Opacity = pijl.Punt.Opacity = niets || raakt ? 1 : 0.2;
            var verbinding = _verbindingen.FirstOrDefault(v => v.Van == pijl.Van && v.Naar == pijl.Naar) ?? new Verbinding(pijl.Van, pijl.Naar, 1);
            pijl.Lijn.StrokeThickness = Dikte(verbinding, raakt);
            pijl.Lijn.Stroke = pijl.Punt.Fill = Bouw.Kleur(raakt ? "AccentBrush" : "BorderBrush");
        }

        ToonDetails();
    }

    private static bool Raakt(string van, string naar, string pad) =>
        van.Equals(pad, StringComparison.OrdinalIgnoreCase) || naar.Equals(pad, StringComparison.OrdinalIgnoreCase);

    private void ToonDetails()
    {
        _details.Children.Clear();
        if (_binnen is not null)
        {
            ToonNamespace(_binnen);
            return;
        }

        var knoop = _knopen.FirstOrDefault(k => k.Pad.Equals(_gekozen, StringComparison.OrdinalIgnoreCase));
        if (knoop is null)
        {
            _detailTitel.Text = "Project";
            _details.Children.Add(Bouw.Melding("Klik een project in de tekening aan."));
            return;
        }

        _detailTitel.Text = knoop.Naam;
        _details.Children.Add(Bouw.Melding(knoop.Pad));
        var binnen = _weergavePaden.FindIndex(p => p.Equals(knoop.Pad, StringComparison.OrdinalIgnoreCase));
        if (binnen > 0)
        {
            _details.Children.Add(Bouw.Knop("Bekijk binnenkant", (_, _) => _weergave.SelectedIndex = binnen, "AccentBrushLight"));
        }
        var leuntOp = knoop.Projecten
            .Select(v => Path.GetFileNameWithoutExtension(v) ?? "")
            .Where(n => n.Length > 0)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var gebruiktDoor = _knopen
            .Where(k => k.Projecten.Any(v => Path.GetFullPath(v).Equals(knoop.Pad, StringComparison.OrdinalIgnoreCase)))
            .Select(k => k.Naam)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
        Lijst("Leunt op", leuntOp, "niets");
        Lijst("Gebruikt door", gebruiktDoor, "niemand");
        Lijst("Pakketten", knoop.Pakketten
            .OrderBy(p => p.Naam, StringComparer.OrdinalIgnoreCase)
            .Select(p => p.Versie.Length > 0 ? $"{p.Naam}  {p.Versie}" : p.Naam)
            .ToList(), "geen");
    }

    /// <summary>Details van de aangeklikte namespace: waar hij staat, waar hij op leunt en wie hem gebruikt, met aantallen.</summary>
    private void ToonNamespace(Binnenkantbeeld beeld)
    {
        var knoop = beeld.Knopen.FirstOrDefault(k => k.Naam == _gekozen);
        if (knoop is null)
        {
            _detailTitel.Text = "Namespace";
            _details.Children.Add(Bouw.Melding("Klik een namespace in de tekening aan. Een pijl wijst naar wat gebruikt wordt; "
                                               + "hoe dikker, hoe meer bestanden. Een dikke donkere rand: in een kring met een andere namespace."));
            return;
        }

        _detailTitel.Text = knoop.KorteNaam;
        _details.Children.Add(Bouw.Melding(knoop.Naam));
        _details.Children.Add(Bouw.Melding($"Map: {(knoop.Map.Length > 0 ? knoop.Map : Binnenkant.Hoofdmap)}  ·  {knoop.Bestanden} bestanden  ·  {Bouw.Getal(knoop.Regels)} regels"));
        if (knoop.InKring)
        {
            _details.Children.Add(Bouw.Melding("Zit in een kring: wat hij gebruikt, gebruikt (via via) ook hem."));
        }

        Lijst("Leunt op", [.. knoop.LeuntOp
            .OrderByDescending(p => p.Value)
            .ThenBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .Select(p => $"{Binnenkant.Kort(beeld, p.Key)}  ({p.Value} {(p.Value == 1 ? "bestand" : "bestanden")})")], "niets binnen het project");
        Lijst("Gebruikt door", [.. beeld.Knopen
            .Where(k => k.LeuntOp.ContainsKey(knoop.Naam))
            .OrderByDescending(k => k.LeuntOp[knoop.Naam])
            .ThenBy(k => k.KorteNaam, StringComparer.OrdinalIgnoreCase)
            .Select(k => $"{k.KorteNaam}  ({k.LeuntOp[knoop.Naam]} {(k.LeuntOp[knoop.Naam] == 1 ? "bestand" : "bestanden")})")], "niemand");
    }

    private void Lijst(string kop, IReadOnlyList<string> waarden, string leeg)
    {
        var kopregel = Bouw.Tekst(kop);
        kopregel.Foreground = Bouw.Kleur("AccentBrush");
        kopregel.Margin = new Thickness(0, 12, 0, 2);
        _details.Children.Add(kopregel);
        if (waarden.Count == 0)
        {
            _details.Children.Add(Bouw.Melding(leeg));
            return;
        }

        foreach (var waarde in waarden)
        {
            _details.Children.Add(Bouw.Tekst(waarde, omloop: true));
        }
    }

    /// <summary>De algemene vraag over het aangeklikte onderdeel klaarzetten (of weghalen als er niets gekozen is).</summary>
    private void ZetVraag(string? naam)
    {
        if (naam is null)
        {
            _vraagVak.Visibility = Visibility.Collapsed;
            return;
        }

        _vraag.Text = _binnen is null
            ? $"Wat is de rol van het project {naam} in deze oplossing? Waar leunt het op, wat gebruikt het, en wat valt op aan hoe het in de oplossing past?"
            : $"Wat is de rol van {naam} in dit project? Waar leunt het op, wat gebruikt het, en wat valt op aan hoe het in het project past?";
        _vraagVak.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// Het chatmodel legt de oplossing uit, of beantwoordt de <paramref name="vraag"/> over het gekozen onderdeel; het
    /// antwoord komt streamend in het paneel Uitleg. De tekening (als tekst) is steeds de enige bron.
    /// </summary>
    private async Task UitlegAsync(string? vraag = null)
    {
        if (_bezig)
        {
            return;
        }

        if (_knopen.Count == 0)
        {
            _stand.Text = "Kies eerst een project op AI Studio › Project.";
            return;
        }

        var binnenkant = _binnen;
        var gegevens = binnenkant is null ? Afhankelijkheden.Beschrijf(_knopen) : Binnenkant.Beschrijf(binnenkant);
        _bezig = true;
        _uitlegKnop.IsEnabled = _vraagKnop.IsEnabled = false;
        _uitleg.Text = "Ophalen…";
        try
        {
            var (keuze, fout) = await Modelvraag.KiesAsync("chatModel");
            if (keuze is null)
            {
                _uitleg.Text = fout ?? "Er staat geen chatmodel ingesteld (Instellingen).";
                return;
            }

            _uitleg.Text = $"{keuze.Model} kijkt ernaar…";
            var uitkomst = await Modelvraag.VraagAsync(keuze,
                !string.IsNullOrWhiteSpace(vraag)
                    ? [new("system", VraagSysteemBericht), new("user", $"{gegevens}\n\nVraag: {vraag}")]
                    : [new("system", binnenkant is null ? UitlegSysteemBericht : BinnenkantSysteemBericht), new("user", gegevens)],
                Projectgesprek.Applicatie, "Afhankelijkheden",
                tekst => DispatcherQueue.TryEnqueue(() => _uitleg.Text = tekst));
            _uitleg.Text = uitkomst.Antwoord ?? uitkomst.Fout ?? "Het model gaf geen antwoord.";
            if (uitkomst.Antwoord is not null)
            {
                _uitleg.Text += $"\n\n{uitkomst.Model}  ·  {Bouw.Getal(uitkomst.Tokens)} tokens";
            }

            App.AppLog.Schrijf("aistudio", uitkomst.Antwoord is null
                ? $"Afhankelijkheden: geen uitleg - {uitkomst.Fout}"
                : $"Afhankelijkheden: uitleg van {uitkomst.Model}, {uitkomst.Tokens} tokens");
        }
        finally
        {
            _bezig = false;
            _uitlegKnop.IsEnabled = _vraagKnop.IsEnabled = true;
        }
    }
}
