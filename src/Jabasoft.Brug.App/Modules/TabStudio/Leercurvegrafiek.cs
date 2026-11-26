using System.Globalization;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Jabasoft.Brug.App.Modules.TabStudio;

/// <summary>
/// De leercurve van het snaarkeuze-model: horizontaal het aantal trainingssongs (0, 25, 50, …), verticaal de
/// tab-score op de referenties (juiste snaar én fret, F1). Twee lijnen: het model van dat moment (het ensemble van zijn
/// runs, in de accentkleur) en zonder model (de basislijn, gedempt). Per mijlpaal een streepje van de zwakste tot de
/// sterkste losse run: de spreiding laat zien hoeveel van een verschil toeval is. Bij 0 songs is er nog geen model,
/// dus vallen beide lijnen daar samen. De y-as schaalt mee met de waarden. Getekend op een Canvas, zoals de
/// Tokengrafiek; opnieuw bij een andere breedte.
/// </summary>
public sealed class Leercurvegrafiek : UserControl
{
    private const double Links = 52;
    private const double Rechts = 150;   // ruimte voor de namen aan het eind van de lijnen
    private const double Boven = 10;
    private const double Onder = 28;

    private readonly Canvas _vlak = new() { Height = 300 };
    private List<LeercurvePunt> _punten = [];

    public Leercurvegrafiek()
    {
        Content = _vlak;
        _vlak.SizeChanged += (_, _) => Teken();
    }

    public void Toon(IEnumerable<LeercurvePunt> punten)
    {
        _punten = punten.Where(p => p.ModelTabF1 is not null && p.ZonderTabF1 is not null).OrderBy(p => p.Songs).ToList();
        Teken();
    }

    private void Teken()
    {
        _vlak.Children.Clear();
        double w = _vlak.ActualWidth, h = _vlak.Height;
        if (w < 200)
        {
            return;
        }

        if (_punten.Count == 0)
        {
            _vlak.Children.Add(Tekst("Nog geen punten: klik op Meting draaien voor de 0-meting (minstens één klare referentie nodig).", 0, 0, "TextMutedBrush"));
            return;
        }

        // 0 songs = geen model: daar valt "model" samen met "zonder model". Is er geen echte 0-meting, dan wordt het
        // beginpunt afgeleid uit de basislijn van het eerste model.
        var model = new List<(int Songs, double Waarde)>();
        var zonder = new List<(int Songs, double Waarde)>();
        if (_punten[0].Songs != 0)
        {
            model.Add((0, _punten[0].ZonderTabF1!.Value));
            zonder.Add((0, _punten[0].ZonderTabF1!.Value));
        }

        model.AddRange(_punten.Select(p => (p.Songs, p.ModelTabF1!.Value)));
        zonder.AddRange(_punten.Select(p => (p.Songs, p.ZonderTabF1!.Value)));

        var waarden = model.Concat(zonder).Select(p => p.Waarde)
            .Concat(_punten.Where(p => p.ModelMin is not null).Select(p => p.ModelMin!.Value))
            .Concat(_punten.Where(p => p.ModelMax is not null).Select(p => p.ModelMax!.Value))
            .ToList();
        var laag = Math.Max(0, Math.Floor((waarden.Min() - 0.03) * 20) / 20);
        var hoog = Math.Min(1, Math.Ceiling((waarden.Max() + 0.03) * 20) / 20);
        var maxSongs = Math.Max(25, model[^1].Songs);
        double plotB = w - Links - Rechts, plotH = h - Boven - Onder;

        double X(int songs) => Links + songs * plotB / maxSongs;
        double Y(double v) => Boven + (hoog - v) / Math.Max(hoog - laag, 0.01) * plotH;

        // Rasterlijnen om de 5 procentpunt, met labels links.
        for (var v = laag; v <= hoog + 1e-9; v += 0.05)
        {
            _vlak.Children.Add(new Line
            {
                X1 = Links, X2 = Links + plotB, Y1 = Y(v), Y2 = Y(v),
                StrokeThickness = 1, Stroke = Bouw.Kleur("BorderBrush"), Opacity = 0.35,
            });
            _vlak.Children.Add(Tekst($"{v * 100:0}%", 0, Y(v) - 9, "TextMutedBrush"));
        }

        // De spreiding over de losse runs: een streepje van de laagste naar de hoogste score.
        foreach (var punt in _punten.Where(p => p.ModelRuns > 1 && p.ModelMin is not null && p.ModelMax is not null))
        {
            var streep = new Line
            {
                X1 = X(punt.Songs), X2 = X(punt.Songs), Y1 = Y(punt.ModelMin!.Value), Y2 = Y(punt.ModelMax!.Value),
                StrokeThickness = 4, Stroke = Bouw.Kleur("AccentBrush"), Opacity = 0.4,
            };
            ToolTipService.SetToolTip(streep, $"{punt.Songs} songs, {punt.ModelRuns} runs: {Pct(punt.ModelMin)} tot {Pct(punt.ModelMax)}");
            _vlak.Children.Add(streep);
        }

        foreach (var (reeks, naam, kleur, dik) in new[] { (zonder, "zonder model", "TextMutedBrush", 2.0), (model, "model", "AccentBrush", 3.0) })
        {
            var lijn = new Polyline { StrokeThickness = dik, Stroke = Bouw.Kleur(kleur), StrokeLineJoin = PenLineJoin.Round };
            foreach (var (songs, waarde) in reeks)
            {
                lijn.Points.Add(new Point(X(songs), Y(waarde)));
            }

            _vlak.Children.Add(lijn);
            foreach (var (songs, waarde) in reeks)
            {
                var stip = new Ellipse { Width = 8, Height = 8, Fill = Bouw.Kleur(kleur) };
                ToolTipService.SetToolTip(stip, $"{songs} songs: {Pct(waarde)} {naam}");
                Canvas.SetLeft(stip, X(songs) - 4);
                Canvas.SetTop(stip, Y(waarde) - 4);
                _vlak.Children.Add(stip);
            }

        }

        // De naam aan het eind van elke lijn, in zijn kleur: geen aparte legenda nodig. Liggen de eindpunten dicht bij
        // elkaar, dan schuiven de namen uit elkaar (model boven, zonder model onder).
        var yModel = Y(model[^1].Waarde) - 9;
        var yZonder = Y(zonder[^1].Waarde) - 9;
        if (Math.Abs(yModel - yZonder) < 18)
        {
            var midden = (yModel + yZonder) / 2;
            (yModel, yZonder) = model[^1].Waarde >= zonder[^1].Waarde ? (midden - 9, midden + 9) : (midden + 9, midden - 9);
        }

        _vlak.Children.Add(Tekst($"model {Pct(model[^1].Waarde)}", X(model[^1].Songs) + 10, yModel, "AccentBrush"));
        _vlak.Children.Add(Tekst($"zonder model {Pct(zonder[^1].Waarde)}", X(zonder[^1].Songs) + 10, yZonder, "TextMutedBrush"));

        // x-labels: het aantal songs bij de punten (bij veel punten een deel ervan).
        var stap = Math.Max(1, model.Count / 10);
        for (var i = 0; i < model.Count; i += stap)
        {
            _vlak.Children.Add(Tekst(model[i].Songs.ToString(CultureInfo.InvariantCulture), X(model[i].Songs) - 8, h - Onder + 6, "TextMutedBrush"));
        }

        _vlak.Children.Add(Tekst("trainingssongs", Links + plotB - 90, h - Onder + 6, "TextMutedBrush"));
    }

    private static string Pct(double? waarde) => waarde is { } v ? (v * 100).ToString("0.0", Bouw.Nl) + "%" : "-";

    private static TextBlock Tekst(string tekst, double x, double y, string kleur)
    {
        var blok = new TextBlock { Text = tekst, FontSize = Bouw.Maat("FontSizeTiny"), Foreground = Bouw.Kleur(kleur) };
        Canvas.SetLeft(blok, x);
        Canvas.SetTop(blok, y);
        return blok;
    }
}
