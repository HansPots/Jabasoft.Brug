using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Paginas.Broker;

/// <summary>
/// De gemeenschappelijke vorm van de broker-schermen: een scrollend vlak met
/// dezelfde marges als de rest van de Brug, gegevens ophalen bij het openen
/// en met de verversknop, en desgewenst een klok die bijwerkt zolang het
/// scherm zichtbaar is (Nu bezig, Health).
///
/// De inhoud wordt in code opgebouwd (zie <see cref="Bouw"/>): het zijn
/// lijsten waarvan de lengte pas bekend is als de broker geantwoord heeft.
///
/// Afspraak voor elke pagina (ook nieuwe): asynchroon opbouwen. Teken
/// meteen de opbouw met een "Ophalen…"-plek per onderdeel, haal de bronnen
/// tegelijk op (niet na elkaar), en vul elk onderdeel zodra zijn eigen bron
/// binnen is. Gegevens die altijd klaar moeten staan, houdt een dienst op de
/// achtergrond bij (zoals App.Wachtrij en App.Gezondheid), zodat de pagina
/// bij openen niets hoeft af te wachten.
/// </summary>
public abstract class BrokerPagina : UserControl, IVerversbaar, IIndeling
{
    private readonly DispatcherTimer? _klok;
    private bool _bezig;

    protected BrokerPagina(TimeSpan? bijwerken = null)
    {
        Lijf = new StackPanel { Spacing = Layout.Ruimte.Waarde };
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = Lijf };
        void RuimteGewijzigd(object? s, EventArgs e) => DispatcherQueue.TryEnqueue(() =>
        {
            Lijf.Spacing = Layout.Ruimte.Waarde;
            RuimteVeranderd();
        });
        Loaded += (_, _) => Layout.Ruimte.Gewijzigd += RuimteGewijzigd;
        Unloaded += (_, _) => Layout.Ruimte.Gewijzigd -= RuimteGewijzigd;

        if (bijwerken is { } interval)
        {
            _klok = new DispatcherTimer { Interval = interval };
            _klok.Tick += async (_, _) => await VerversAsync();
        }

        Loaded += async (_, _) =>
        {
            _klok?.Start();
            await VerversAsync();
        };
        Unloaded += (_, _) => _klok?.Stop();
    }

    /// <summary>De ruimte (Instellingen › Indeling) is veranderd; een pagina met eigen afstanden past ze aan.</summary>
    protected virtual void RuimteVeranderd()
    {
    }

    /// <summary>Het scrollende vlak voor pagina's zonder blokken (Instellingen).</summary>
    protected StackPanel Lijf { get; }

    private Layout.Blokkenraster? _raster;

    /// <summary>
    /// Zet de pagina op schuifbare blokken (de vorm van elke pagina behalve Instellingen): bovenaan desgewenst een
    /// kop over de volle breedte (zoals de band met getallen), daaronder het raster tot onderaan het venster.
    /// Opnieuw aanroepen vervangt het raster; de maten blijven bewaard per sleutel.
    /// </summary>
    protected void ZetIndeling(UIElement? kop, Layout.Blokkenraster raster)
    {
        _raster = raster;
        var pagina = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        if (kop is FrameworkElement k)
        {
            Layout.Blokkenraster.VolgRand(k);
            pagina.Children.Add(k);
        }

        Grid.SetRow(raster, 1);
        pagina.Children.Add(raster);
        Content = pagina;
    }

    /// <summary>Rechtsklik op de verversknop: de blokken terug op de basis.</summary>
    public void ZetIndelingTerug() => _raster?.ZetIndelingTerug();

    public async Task VerversAsync()
    {
        if (_bezig)
        {
            return;
        }

        _bezig = true;
        try
        {
            await LaadAsync();
        }
        catch (Exception fout)
        {
            App.AppLog.Schrijf("brug", $"{GetType().Name}: {fout.Message}");
        }
        finally
        {
            _bezig = false;
        }
    }

    /// <summary>Haalt de gegevens op en zet ze op het scherm.</summary>
    protected abstract Task LaadAsync();
}
