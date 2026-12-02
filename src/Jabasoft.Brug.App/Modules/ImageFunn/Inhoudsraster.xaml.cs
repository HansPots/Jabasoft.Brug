using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>Het raster met miniaturen van ImageFunn › Content; zie Inhoudsraster.xaml.</summary>
public sealed partial class Inhoudsraster : UserControl
{
    private List<Inhoudsitem> _items = [];
    private bool _vullen;

    public Inhoudsraster()
    {
        InitializeComponent();
        Raster.SelectionChanged += (_, _) =>
        {
            if (!_vullen)
            {
                KeuzeGewijzigd?.Invoke();
            }
        };
        // Miniaturen pas ophalen als het vak in beeld komt.
        Raster.ContainerContentChanging += (lijst, e) =>
        {
            if (!e.InRecycleQueue && e.Item is Inhoudsitem item)
            {
                _ = item.LaadMiniatuurAsync();
            }
        };
    }

    public event Action? KeuzeGewijzigd;

    public IReadOnlyList<Inhoudsitem> Keuze => [.. Raster.SelectedItems.OfType<Inhoudsitem>()];

    /// <summary>
    /// Zet de items in het raster. Zijn het dezelfde in dezelfde volgorde, dan gebeurt er niets (de plek in de lijst
    /// blijft); anders blijft gekozen wat er nog in staat.
    /// </summary>
    public void Zet(List<Inhoudsitem> items)
    {
        if (items.SequenceEqual(_items))
        {
            return;
        }

        var gekozen = Keuze.ToHashSet();
        _vullen = true;
        _items = items;
        Raster.ItemsSource = items;
        foreach (var item in items.Where(gekozen.Contains))
        {
            Raster.SelectedItems.Add(item);
        }

        _vullen = false;
        KeuzeGewijzigd?.Invoke();
    }
}
