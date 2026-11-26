using Jabasoft.Brug.App.Diensten;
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
/// </summary>
public sealed class AfhankelijkhedenScherm : UserControl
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

    private readonly Canvas _tekening = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly TextBlock _stand = Bouw.Melding("");
    private readonly StackPanel _details = new() { Spacing = 4 };
    private readonly TextBlock _detailTitel = Bouw.Kop("Project");
    private readonly TextBlock _uitleg = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    private readonly Button _uitlegKnop;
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
        ToolTipService.SetToolTip(_uitlegKnop, "Het chatmodel vertelt hoe deze oplossing in elkaar zit, met alleen de verwijzingen hierboven als bron.");
        _tekening.Tapped += (_, _) => Kies("");

        var raster = new Grid { ColumnSpacing = 24 };
        raster.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        raster.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(420) });
        var tekening = Bouw.Paneel("Afhankelijkheden", new ScrollViewer
        {
            Height = 620,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Enabled,
            Content = new Border { Padding = new Thickness(8), Child = _tekening },
        });
        var details = Bouw.Paneel("Project", new ScrollViewer
        {
            Height = 620,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel { Spacing = 8, Children = { _detailTitel, _details } },
        });
        Grid.SetColumn(details, 1);
        raster.Children.Add(tekening);
        raster.Children.Add(details);

        Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel
            {
                Margin = new Thickness(32, 24, 32, 32),
                Spacing = 24,
                Children =
                {
                    Bouw.Paneel("Oplossing", new StackPanel { Spacing = 10, Children = { _stand, _uitlegKnop } }),
                    raster,
                    Bouw.Paneel("Uitleg", _uitleg),
                },
            },
        };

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
        Teken();
        _stand.Text = $"{Path.GetFileName(pad)}: {_knopen.Count} projecten, {_knopen.Sum(k => k.Pakketten.Count)} pakketverwijzingen, "
                      + $"{_knopen.Select(k => k.Laag).DefaultIfEmpty(-1).Max() + 1} lagen.";
        App.AppLog.Schrijf("aistudio", $"Afhankelijkheden {Path.GetFileName(pad)}: {_knopen.Count} projecten");
    }

    /// <summary>Lagen van boven (leunt op de rest) naar onder (het fundament), elke laag gecentreerd.</summary>
    private void Teken()
    {
        _tekening.Children.Clear();
        _blokken.Clear();
        _pijlen.Clear();
        _gekozen = "";
        ToonDetails();
        if (_knopen.Count == 0)
        {
            _tekening.Width = _tekening.Height = 0;
            return;
        }

        var plek = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase);
        var lagen = _knopen.GroupBy(k => k.Laag).OrderByDescending(g => g.Key).ToList();
        var breedste = lagen.Max(g => g.Count());
        var totaal = (breedste * BlokBreedte) + ((breedste - 1) * RuimteHorizontaal);
        for (var rij = 0; rij < lagen.Count; rij++)
        {
            var inLaag = lagen[rij].OrderBy(k => k.Naam, StringComparer.OrdinalIgnoreCase).ToList();
            var breedte = (inLaag.Count * BlokBreedte) + ((inLaag.Count - 1) * RuimteHorizontaal);
            var begin = (totaal - breedte) / 2;
            for (var kolom = 0; kolom < inLaag.Count; kolom++)
            {
                plek[inLaag[kolom].Pad] = new Point(begin + (kolom * (BlokBreedte + RuimteHorizontaal)), rij * (BlokHoogte + RuimteVerticaal));
            }
        }

        // Eerst de pijlen, dan de blokken: zo liggen de blokken erbovenop.
        foreach (var knoop in _knopen)
        {
            foreach (var verwijzing in knoop.Projecten)
            {
                var doel = Path.GetFullPath(verwijzing);
                if (plek.TryGetValue(doel, out var naar) && plek.TryGetValue(knoop.Pad, out var van))
                {
                    TekenPijl(knoop.Pad, doel, van, naar);
                }
            }
        }

        foreach (var knoop in _knopen)
        {
            TekenBlok(knoop, plek[knoop.Pad]);
        }

        _tekening.Width = totaal;
        _tekening.Height = (lagen.Count * (BlokHoogte + RuimteVerticaal)) - RuimteVerticaal + 4;
    }

    private void TekenBlok(Projectknoop knoop, Point plek)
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
        if (knoop.Pakketten.Count > 0)
        {
            inhoud.Children.Add(new TextBlock
            {
                Text = $"{knoop.Pakketten.Count} pakketten",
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
            BorderBrush = Bouw.Kleur("AccentBrush"),
            Background = Bouw.Kleur("BackgroundBrush"),
            CornerRadius = new CornerRadius(12, 12, 12, 12),
            Padding = new Thickness(8, 0, 8, 0),
            Child = inhoud,
        };
        ToolTipService.SetToolTip(blok, knoop.Pad);
        blok.Tapped += (_, e) =>
        {
            e.Handled = true;
            Kies(knoop.Pad);
        };
        Canvas.SetLeft(blok, plek.X);
        Canvas.SetTop(blok, plek.Y);
        _tekening.Children.Add(blok);
        _blokken[knoop.Pad] = blok;
    }

    private void TekenPijl(string vanPad, string naarPad, Point van, Point naar)
    {
        var begin = new Point(van.X + (BlokBreedte / 2), van.Y + BlokHoogte);
        var eind = new Point(naar.X + (BlokBreedte / 2), naar.Y);
        var lijn = new Line { X1 = begin.X, Y1 = begin.Y, X2 = eind.X, Y2 = eind.Y, StrokeThickness = 1.5, Stroke = Bouw.Kleur("BorderBrush") };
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

    /// <summary>Een project kiezen (leeg = niets): het blok kleurt, zijn buren en pijlen blijven, de rest vervaagt.</summary>
    private void Kies(string pad)
    {
        _gekozen = pad;
        var niets = pad.Length == 0;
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
            pijl.Lijn.StrokeThickness = raakt ? 2.5 : 1.5;
            pijl.Lijn.Stroke = pijl.Punt.Fill = Bouw.Kleur(raakt ? "AccentBrush" : "BorderBrush");
        }

        ToonDetails();
    }

    private static bool Raakt(string van, string naar, string pad) =>
        van.Equals(pad, StringComparison.OrdinalIgnoreCase) || naar.Equals(pad, StringComparison.OrdinalIgnoreCase);

    private void ToonDetails()
    {
        _details.Children.Clear();
        var knoop = _knopen.FirstOrDefault(k => k.Pad.Equals(_gekozen, StringComparison.OrdinalIgnoreCase));
        if (knoop is null)
        {
            _detailTitel.Text = "Project";
            _details.Children.Add(Bouw.Melding("Klik een project in de tekening aan."));
            return;
        }

        _detailTitel.Text = knoop.Naam;
        _details.Children.Add(Bouw.Melding(knoop.Pad));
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

    /// <summary>Het chatmodel legt de oplossing uit; het antwoord komt streamend in het paneel Uitleg.</summary>
    private async Task UitlegAsync()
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

        _bezig = true;
        _uitlegKnop.IsEnabled = false;
        _uitleg.Text = "Ophalen…";
        try
        {
            var (keuze, fout) = await Modelvraag.KiesAsync("chatModel");
            if (keuze is null)
            {
                _uitleg.Text = fout ?? "Er staat geen chatmodel ingesteld (Broker › Instellingen).";
                return;
            }

            _uitleg.Text = $"{keuze.Model} kijkt ernaar…";
            var uitkomst = await Modelvraag.VraagAsync(keuze,
                [new("system", UitlegSysteemBericht), new("user", Afhankelijkheden.Beschrijf(_knopen))],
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
            _uitlegKnop.IsEnabled = true;
        }
    }
}
