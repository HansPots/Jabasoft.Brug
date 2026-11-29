using Jabasoft.Brug.App.Controls;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Layout;

/// <summary>Een kolom van een <see cref="Blokkenraster"/>: zijn basisbreedte en de blokken onder elkaar.</summary>
public sealed record Blokkolom(GridLength Breedte, params Blokrij[] Rijen);

/// <summary>Een blok in een kolom, met zijn basishoogte.</summary>
public sealed record Blokrij(FrameworkElement Blok, GridLength Hoogte);

/// <summary>
/// De vorm van elke pagina in de Brug (behalve Instellingen en het Hoofdscherm): blokken in kolommen naast elkaar,
/// per kolom onder elkaar, samen precies het hele vlak (de kaders lopen tot onderaan). Tussen de kolommen een
/// <see cref="Schuifgreep"/>, tussen de blokken van een kolom een <see cref="Hoogtegreep"/>: alles schuift in breedte
/// en hoogte. De maten worden per pagina onthouden in indeling.json; rechtsklik op de verversknop in de actiebalk
/// zet ze terug op de basis (<see cref="IIndeling"/>). De rand eromheen en de ruimte tussen de blokken (waar de
/// grepen zitten) is <see cref="Ruimte.Waarde"/>, dezelfde als tussen de regio's, live bij te stellen. Geen rand eromheen:
/// het inhoudsvlak geeft die al (zelfde achtergrond als de schil).
///
/// Een blok krijgt een vaste hoogte van het raster; inhoud die langer kan worden hoort zelf te scrollen
/// (<see cref="Rol"/>).
/// </summary>
public sealed class Blokkenraster : Grid, IIndeling
{
    /// <summary>Hoe smal een greep minimaal is, ook bij ruimte 0: anders is hij niet meer te pakken.</summary>
    private const double MinimaleGreep = 4;

    private readonly string _sleutel;
    private readonly bool _rand;
    private readonly Blokkolom[] _kolommen;
    private readonly List<ColumnDefinition> _blokkolommen = [];
    private readonly List<ColumnDefinition> _greepkolommen = [];
    private readonly List<(Blokkolom Kolom, Grid Stapel)> _stapels = [];
    private readonly List<FrameworkElement> _inhoud = [];
    private readonly List<Schuifgreep> _grepen = [];

    public Blokkenraster(string sleutel, params Blokkolom[] kolommen)
        : this(sleutel, true, kolommen)
    {
    }

    /// <param name="rand">
    /// Onwaar voor een raster ín een blok van een ander raster (een rij over de volle breedte met kolommen eronder):
    /// dan geen rand eromheen, die heeft het buitenste raster al.
    /// </param>
    public Blokkenraster(string sleutel, bool rand, params Blokkolom[] kolommen)
    {
        _sleutel = $"pagina.{sleutel}";
        _rand = rand;
        _kolommen = kolommen;

        for (var k = 0; k < kolommen.Length; k++)
        {
            var kolom = new ColumnDefinition();
            ColumnDefinitions.Add(kolom);
            _blokkolommen.Add(kolom);
            var inhoud = Stapel(kolommen[k]);
            SetColumn(inhoud, ColumnDefinitions.Count - 1);
            Children.Add(inhoud);
            _inhoud.Add(inhoud);

            // Een kolom die zijn inhoud verbergt (zoals Voorbeeld bij de Assistent) neemt geen ruimte, en zijn greep
            // verdwijnt mee; komt hij terug, dan krijgt hij zijn onthouden breedte weer.
            inhoud.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
            {
                Herstel();
                ZetRuimte();
            });

            if (k < kolommen.Length - 1)
            {
                var greepkolom = new ColumnDefinition();
                ColumnDefinitions.Add(greepkolom);
                _greepkolommen.Add(greepkolom);
                var greep = new Schuifgreep { LinkerKolom = ColumnDefinitions.Count - 2, RechterKolom = ColumnDefinitions.Count, };
                SetColumn(greep, ColumnDefinitions.Count - 1);
                Children.Add(greep);
                _grepen.Add(greep);
                greep.Verschoven += (_, _) => Bewaar();
            }
        }

        // Pas nu alle kolommen er zijn: de grepen moeten weten welke blokkolommen meedoen.
        var blokIndexen = _blokkolommen.Select(ColumnDefinitions.IndexOf).ToArray();
        foreach (var greep in Children.OfType<Schuifgreep>())
        {
            greep.Kolommen = blokIndexen;
        }

        Herstel();
        ZetRuimte();
        Loaded += (_, _) => Ruimte.Gewijzigd += RuimteGewijzigd;
        Unloaded += (_, _) => Ruimte.Gewijzigd -= RuimteGewijzigd;
    }

    /// <summary>Een kolom van <paramref name="breedte"/> pixels (de basis; versleept wordt het een verhouding).</summary>
    public static Blokkolom Kolom(double breedte, params Blokrij[] rijen) => new(new GridLength(breedte), rijen);

    /// <summary>Een kolom die de overgebleven breedte deelt, naar verhouding <paramref name="ster"/>.</summary>
    public static Blokkolom Rest(double ster, params Blokrij[] rijen) => new(new GridLength(ster, GridUnitType.Star), rijen);

    /// <summary>Een blok van <paramref name="hoogte"/> pixels hoog (de basis).</summary>
    public static Blokrij Vast(FrameworkElement blok, double hoogte) => new(blok, new GridLength(hoogte));

    /// <summary>Een blok dat de overgebleven hoogte deelt, naar verhouding <paramref name="ster"/>.</summary>
    public static Blokrij Deel(FrameworkElement blok, double ster = 1) => new(blok, new GridLength(ster, GridUnitType.Star));

    /// <summary>Een blok zo hoog als zijn inhoud (de basis; versleept wordt het een verhouding).</summary>
    public static Blokrij Passend(FrameworkElement blok) => new(blok, GridLength.Auto);

    /// <summary>Een lege plek voor een blok dat zichzelf later vult (zie de afspraak over asynchrone pagina's).</summary>
    public static ContentControl Plek(UIElement? inhoud = null) => new()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch,
        IsTabStop = false,
        Content = inhoud,
    };

    /// <summary>
    /// Een heel paneel (kader en al) in een blok: minstens zo hoog als het blok, zodat het kader tot onderaan loopt,
    /// en scrollend als de inhoud langer is. Voor panelen die zelf geen scrollende inhoud hebben.
    /// </summary>
    public static ScrollViewer Rek(FrameworkElement paneel)
    {
        var rol = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = paneel };
        rol.SizeChanged += (_, e) => paneel.MinHeight = e.NewSize.Height;
        return rol;
    }

    /// <summary>Inhoud die langer kan worden dan zijn blok: verticaal scrollen.</summary>
    public static ScrollViewer Rol(UIElement inhoud) => new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = inhoud };

    /// <summary>
    /// Inhoud van een blok in rijen: elementen met <c>null</c> als hoogte nemen wat ze nodig hebben, het ene element
    /// zonder (de "vuller", aangegeven met <see langword="true"/>) krijgt de rest van de hoogte.
    /// </summary>
    public static Grid Vul(params (UIElement Element, bool Vult)[] delen)
    {
        var grid = new Grid { RowSpacing = 8 };
        foreach (var (element, vult) in delen)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = vult ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            if (element is FrameworkElement fe)
            {
                SetRow(fe, grid.RowDefinitions.Count - 1);
            }

            grid.Children.Add(element);
        }

        return grid;
    }

    /// <summary>Een element boven een raster (zoals tabbladen): de ruimte eronder, net als tussen blokken.</summary>
    public static void VolgRand(FrameworkElement element)
    {
        void Zet() => element.Margin = new Thickness(0, 0, 0, Ruimte.Waarde);
        void Gewijzigd(object? s, EventArgs e) => element.DispatcherQueue.TryEnqueue(Zet);
        Zet();
        element.Loaded += (_, _) => Ruimte.Gewijzigd += Gewijzigd;
        element.Unloaded += (_, _) => Ruimte.Gewijzigd -= Gewijzigd;
    }

    /// <summary>Alle maten terug op de basis, en de bewaarde maten weg.</summary>
    public void ZetIndelingTerug()
    {
        Indeling.Bewaar(_sleutel, []);
        ZetBasis();
        foreach (var binnen in _kolommen.SelectMany(k => k.Rijen).SelectMany(r => Binnenrasters(r.Blok)))
        {
            binnen.ZetIndelingTerug();
        }

        App.AppLog.Schrijf("brug", $"Indeling {_sleutel} terug op de basis");
    }

    /// <summary>Rasters in een blok: het blok zelf, of rasters in een paneel daarin (zoals de stappen van Film).</summary>
    private static IEnumerable<Blokkenraster> Binnenrasters(UIElement blok) => blok switch
    {
        Blokkenraster raster => [raster],
        Panel paneel => paneel.Children.SelectMany(Binnenrasters),
        UserControl { Content: UIElement inhoud } => Binnenrasters(inhoud),
        ContentControl { Content: UIElement inhoud } => Binnenrasters(inhoud),
        Border { Child: { } kind } => Binnenrasters(kind),
        _ => [],
    };

    private FrameworkElement Stapel(Blokkolom kolom)
    {
        if (kolom.Rijen.Length == 1)
        {
            return kolom.Rijen[0].Blok;
        }

        var stapel = new Grid();
        for (var r = 0; r < kolom.Rijen.Length; r++)
        {
            stapel.RowDefinitions.Add(new RowDefinition());
            SetRow(kolom.Rijen[r].Blok, stapel.RowDefinitions.Count - 1);
            stapel.Children.Add(kolom.Rijen[r].Blok);
            if (r < kolom.Rijen.Length - 1)
            {
                stapel.RowDefinitions.Add(new RowDefinition());
                var greep = new Hoogtegreep { BovenRij = stapel.RowDefinitions.Count - 2, OnderRij = stapel.RowDefinitions.Count };
                SetRow(greep, stapel.RowDefinitions.Count - 1);
                stapel.Children.Add(greep);
                greep.Verschoven += (_, _) => Bewaar();
            }
        }

        _stapels.Add((kolom, stapel));
        return stapel;
    }

    private IEnumerable<RowDefinition> Blokrijen(Grid stapel) => stapel.RowDefinitions.Where((_, i) => i % 2 == 0);

    private IEnumerable<RowDefinition> Greeprijen(Grid stapel) => stapel.RowDefinitions.Where((_, i) => i % 2 == 1);

    private int AantalMaten => _blokkolommen.Count + _stapels.Sum(s => s.Kolom.Rijen.Length);

    private void ZetBasis()
    {
        for (var k = 0; k < _kolommen.Length; k++)
        {
            _blokkolommen[k].Width = _kolommen[k].Breedte;
        }

        foreach (var (kolom, stapel) in _stapels)
        {
            var rijen = Blokrijen(stapel).ToList();
            for (var r = 0; r < rijen.Count; r++)
            {
                rijen[r].Height = kolom.Rijen[r].Hoogte;
            }
        }

        Verberg();
    }

    private bool Verborgen(int kolom) => _inhoud[kolom].Visibility == Visibility.Collapsed;

    /// <summary>
    /// Verborgen kolommen op 0. Een greep verbindt steeds de dichtstbijzijnde zichtbare kolommen: greep g (tussen kolom
    /// g en g+1) staat alleen aan als kolom g+1 zichtbaar is en er links ervan nog een zichtbare kolom is, en schuift
    /// dan tussen die twee. Zo blijft er bij Gesprek | (Voorbeeld verborgen) | Log één greep tussen Gesprek en Log.
    /// </summary>
    private void Verberg()
    {
        for (var k = 0; k < _inhoud.Count; k++)
        {
            if (Verborgen(k))
            {
                _blokkolommen[k].Width = new GridLength(0);
            }
        }

        for (var g = 0; g < _grepen.Count; g++)
        {
            var links = Enumerable.Range(0, g + 1).Reverse().Where(k => !Verborgen(k)).Select(k => (int?)k).FirstOrDefault();
            var aan = !Verborgen(g + 1) && links is not null;
            _grepen[g].Visibility = aan ? Visibility.Visible : Visibility.Collapsed;
            if (!aan)
            {
                _greepkolommen[g].Width = new GridLength(0);
                continue;
            }

            _grepen[g].LinkerKolom = ColumnDefinitions.IndexOf(_blokkolommen[links!.Value]);
            _grepen[g].RechterKolom = ColumnDefinitions.IndexOf(_blokkolommen[g + 1]);
        }
    }

    private void Herstel()
    {
        if (Indeling.Lees(_sleutel) is not { } maten || maten.Length != AantalMaten || maten.Any(m => m <= 0 || !double.IsFinite(m)))
        {
            ZetBasis();
            return;
        }

        var i = 0;
        foreach (var kolom in _blokkolommen)
        {
            kolom.Width = new GridLength(maten[i++], GridUnitType.Star);
        }

        foreach (var (_, stapel) in _stapels)
        {
            foreach (var rij in Blokrijen(stapel))
            {
                rij.Height = new GridLength(maten[i++], GridUnitType.Star);
            }
        }

        Verberg();
    }

    /// <summary>Alles als werkelijke maat in pixels: als verhouding teruggezet schaalt het mee met het venster.</summary>
    private void Bewaar()
    {
        // Een verborgen kolom heeft nu geen breedte: dan zijn vorige maat (of de basis) houden.
        var vorige = Indeling.Lees(_sleutel) is { } v && v.Length == AantalMaten ? v : null;
        var zichtbaar = _blokkolommen.Where((_, k) => !Verborgen(k)).Select(k => k.ActualWidth).DefaultIfEmpty(1).Average();
        var maten = _blokkolommen.Select((k, i) => Verborgen(i)
                ? vorige?[i] ?? (_kolommen[i].Breedte.IsAbsolute ? _kolommen[i].Breedte.Value : zichtbaar)
                : Math.Max(1, k.ActualWidth))
            .Concat(_stapels.SelectMany(s => Blokrijen(s.Stapel).Select(r => Math.Max(1, r.ActualHeight))))
            .ToArray();
        Indeling.Bewaar(_sleutel, maten);

        // Zelfde maten, maar nu als verhouding: een rij of kolom die nog op een vaste basis stond schaalt voortaan mee.
        Herstel();
    }

    private void RuimteGewijzigd(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(ZetRuimte);

    private void ZetRuimte()
    {
        var greep = Math.Max(MinimaleGreep, Ruimte.Waarde);
        Margin = new Thickness(0);
        foreach (var kolom in _greepkolommen)
        {
            kolom.Width = new GridLength(greep);
        }

        foreach (var schuif in _grepen)
        {
            schuif.Visibility = Visibility.Visible;
        }

        foreach (var (_, stapel) in _stapels)
        {
            foreach (var rij in Greeprijen(stapel))
            {
                rij.Height = new GridLength(greep);
            }
        }

        Verberg();
    }
}

/// <summary>
/// Een kop over de volle breedte (een stappenbalk, tabbladen, een zoekbalk) met een <see cref="Blokkenraster"/>
/// eronder tot onderaan. Rechtsklik op de verversknop zet het raster terug op de basis.
/// </summary>
public sealed class Kopraster : Grid, IIndeling
{
    private readonly Blokkenraster _raster;

    public Kopraster(FrameworkElement kop, Blokkenraster raster)
    {
        _raster = raster;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        Blokkenraster.VolgRand(kop);
        SetRow(raster, 1);
        Children.Add(kop);
        Children.Add(raster);
    }

    public void ZetIndelingTerug() => _raster.ZetIndelingTerug();
}
