using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Jabasoft.Brug.App.Controls;

/// <summary>
/// Een kleine live grafiek zoals in Taakbeheer &gt; Prestaties: de laatste
/// <see cref="Diensten.Systeemmeter.Bewaard"/> metingen (een per seconde) als lijn met een zachte vulling eronder,
/// de nieuwste rechts. De schaal staat vast van 0 tot <see cref="Maximum"/> (100 % of het totaal aan GB), zodat een
/// volle grafiek ook echt vol betekent. Met <see cref="Hulplijnen"/> komen er dunne lijnen op 25/50/75 % bij.
///
/// Getekend op een Canvas, zoals de Tokengrafiek. De lijn en de vulling zijn vaste vormen waarvan alleen de punten
/// elke seconde vervangen worden; de hulplijnen worden alleen opnieuw gezet als de maat verandert.
/// </summary>
public sealed class Livegrafiek : UserControl
{
    private readonly Canvas _vlak = new();
    private readonly Polygon _vulling = new() { Opacity = 0.25 };
    private readonly Polyline _lijn = new() { StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round };
    private readonly List<Line> _hulplijnen = [];
    private IReadOnlyList<double> _waarden = [];
    private double _maximum = 100;
    private bool _hulp;

    public Livegrafiek(Brush kleur)
    {
        _lijn.Stroke = kleur;
        _vulling.Fill = kleur;
        _vlak.Children.Add(_vulling);
        _vlak.Children.Add(_lijn);

        Content = new Border
        {
            BorderBrush = kleur,
            BorderThickness = new Thickness(1, 1, 1, 1),
            Background = (Brush)Application.Current.Resources["BackgroundBrush"],
            Child = _vlak,
        };

        _vlak.SizeChanged += (_, _) =>
        {
            ZetHulplijnen();
            Teken();
        };
    }

    /// <summary>Bovenkant van de schaal (bijv. 100 voor procenten of het totaal aan GB).</summary>
    public double Maximum
    {
        get => _maximum;
        set
        {
            _maximum = value > 0 ? value : 100;
            Teken();
        }
    }

    /// <summary>Dunne lijnen op een kwart, de helft en driekwart (voor de grote grafieken).</summary>
    public bool Hulplijnen
    {
        get => _hulp;
        set
        {
            _hulp = value;
            ZetHulplijnen();
        }
    }

    /// <summary>De metingen, oudste eerst; alleen de laatste 60 worden getoond.</summary>
    public void Toon(IReadOnlyList<double> waarden)
    {
        _waarden = waarden;
        Teken();
    }

    private void ZetHulplijnen()
    {
        foreach (var lijn in _hulplijnen)
        {
            _vlak.Children.Remove(lijn);
        }

        _hulplijnen.Clear();
        var (breedte, hoogte) = (_vlak.ActualWidth, _vlak.ActualHeight);
        if (!_hulp || breedte <= 0 || hoogte <= 0)
        {
            return;
        }

        var kleur = (Brush)Application.Current.Resources["BorderBrush"];
        for (var stap = 1; stap <= 3; stap++)
        {
            var y = hoogte * stap / 4;
            var lijn = new Line { X1 = 0, X2 = breedte, Y1 = y, Y2 = y, Stroke = kleur, StrokeThickness = 1, Opacity = 0.35 };
            _hulplijnen.Add(lijn);
            _vlak.Children.Insert(0, lijn);
        }
    }

    private void Teken()
    {
        var (breedte, hoogte) = (_vlak.ActualWidth, _vlak.ActualHeight);
        var lijn = new PointCollection();
        var vulling = new PointCollection();
        var aantal = Diensten.Systeemmeter.Bewaard;
        var waarden = _waarden.Count > aantal ? _waarden.Skip(_waarden.Count - aantal).ToList() : _waarden;

        if (breedte > 0 && hoogte > 0 && waarden.Count > 0)
        {
            // De nieuwste meting staat rechts; zolang er minder dan 60 zijn, begint de lijn halverwege.
            var begin = aantal - waarden.Count;
            double X(int i) => breedte * (begin + i) / (aantal - 1);
            double Y(double w) => hoogte - (Math.Clamp(w / _maximum, 0, 1) * hoogte);

            for (var i = 0; i < waarden.Count; i++)
            {
                lijn.Add(new Point(X(i), Y(waarden[i])));
            }

            vulling.Add(new Point(X(0), hoogte));
            foreach (var punt in lijn)
            {
                vulling.Add(punt);
            }

            vulling.Add(new Point(X(waarden.Count - 1), hoogte));
        }

        _lijn.Points = lijn;
        _vulling.Points = vulling;
    }
}
