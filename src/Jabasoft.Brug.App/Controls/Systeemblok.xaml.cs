using Jabasoft.Brug.App.Diensten;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Controls;

/// <summary>
/// Blok 2 in de header: Processor, Geheugen, GPU en VRAM, elk met een live grafiekje over de vrije breedte (zoals Taakbeheer &gt;
/// Prestaties), de naam en de waarde; zie Systeemblok.xaml. Tot de eerste meting staat er "Ophalen…".
/// </summary>
public sealed partial class Systeemblok : UserControl
{
    private readonly List<(Systeemreeks Reeks, Livegrafiek Grafiek, TextBlock Waarde)> _regels = [];

    public Systeemblok()
    {
        InitializeComponent();

        // De grafiek krijgt alle ruimte die naam en waarde overlaten; een breder blok geeft een bredere grafiek.
        Rijen.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 56 });
        Rijen.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Rijen.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Rijen.ColumnSpacing = 10;

        foreach (var reeks in Systeemreeks.Alle)
        {
            var rij = Rijen.RowDefinitions.Count;
            Rijen.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var grafiek = new Livegrafiek(reeks.Kleur()) { MinHeight = 18 };
            var naam = new TextBlock { Text = reeks.Naam, Style = (Style)Application.Current.Resources["TokenModelStijl"], VerticalAlignment = VerticalAlignment.Center };
            var waarde = new TextBlock { Text = "Ophalen…", Style = (Style)Application.Current.Resources["TokenWaardeStijl"], VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

            Zet(grafiek, rij, 0);
            Zet(naam, rij, 1);
            Zet(waarde, rij, 2);
            _regels.Add((reeks, grafiek, waarde));
        }

        Toon();
        void Gemeten(object? s, Systeemmeting m) => DispatcherQueue.TryEnqueue(Toon);
        App.Meter.Gemeten += Gemeten;
    }

    private void Zet(FrameworkElement element, int rij, int kolom)
    {
        Grid.SetRow(element, rij);
        Grid.SetColumn(element, kolom);
        Rijen.Children.Add(element);
    }

    private void Toon()
    {
        var geschiedenis = App.Meter.Geschiedenis();
        if (geschiedenis.Count == 0)
        {
            return;
        }

        var laatste = geschiedenis[^1];
        foreach (var (reeks, grafiek, waarde) in _regels)
        {
            reeks.Vul(grafiek, geschiedenis);
            waarde.Text = reeks.Tekst(laatste);
        }

        ToolTipService.SetToolTip(this, laatste.EersteKaart?.Naam);
    }
}
