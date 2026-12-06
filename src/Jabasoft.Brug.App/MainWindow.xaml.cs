using Jabasoft.Brug.App.Paginas;
using Jabasoft.Brug.App.Regios.Menu;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace Jabasoft.Brug.App;

/// <summary>
/// Het enige venster van de Brug. Het menu kiest, dit venster toont.
///
/// Schermen worden een keer gemaakt en daarna bewaard: ga je terug naar
/// een scherm, dan staat het er nog precies zoals je het verliet. Dat is
/// het hele punt van de Brug - wisselen is navigeren, niet opnieuw opstarten.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly Dictionary<string, UIElement> _schermen = [];

    public MainWindow()
    {
        InitializeComponent();
        RichtVensterIn();

        // Vergeten ComfyUI-werkplaats: na een tijd stilstand voorstellen hem te sluiten (zie Werkplaatswachter).
        new Diensten.Werkplaatswachter(DispatcherQueue, () => Content?.XamlRoot).Start();

        Menu.Gekozen += (_, sleutel) => Toon(sleutel);
        Menu.Vul(Menukaart.Onderdelen);
        Menu.Kies(Menukaart.Startscherm);

        // Een ImageFunn-scherm stuurt een beeld door (bijvoorbeeld "Laat dit beeld bewegen"): open dat scherm en geef het beeld mee.
        Modules.ImageFunn.Doorgeven.Gevraagd += async (_, vraag) =>
        {
            Menu.Kies(vraag.Scherm);
            if (_schermen.TryGetValue(vraag.Scherm, out var scherm) && scherm is Modules.ImageFunn.IOntvangtBeeld ontvanger)
            {
                await ontvanger.OntvangAsync(vraag.Pad);
            }
        };
        Modules.ImageFunn.Doorgeven.MeerGevraagd += async (_, vraag) =>
        {
            Menu.Kies(vraag.Scherm);
            if (_schermen.TryGetValue(vraag.Scherm, out var scherm) && scherm is Modules.ImageFunn.IOntvangtBeelden ontvanger)
            {
                await ontvanger.OntvangMeerAsync(vraag.Paden);
            }
        };
        // De Assistent maakte een codevoorstel: open AI Studio › Codevoorstel en geef het mee.
        Modules.AiStudio.Voorstelpost.Klaar += (_, pakket) =>
        {
            Menu.Kies("aistudio.codevoorstel");
            if (_schermen.TryGetValue("aistudio.codevoorstel", out var scherm) && scherm is Modules.AiStudio.CodevoorstelScherm ontvanger)
            {
                ontvanger.Ontvang(pakket);
            }
        };
        Modules.ImageFunn.Doorgeven.TekstGevraagd += (_, vraag) =>
        {
            Menu.Kies(vraag.Scherm);
            if (_schermen.TryGetValue(vraag.Scherm, out var scherm) && scherm is Modules.ImageFunn.IOntvangtTekst ontvanger)
            {
                ontvanger.Ontvang(vraag.Tekst);
            }
        };
    }

    private void Toon(string sleutel)
    {
        if (!_schermen.TryGetValue(sleutel, out var scherm))
        {
            var onderdeel = Menukaart.Zoek(sleutel);
            if (onderdeel is null)
            {
                return;
            }

            scherm = MaakScherm(onderdeel);
            _schermen[sleutel] = scherm;
        }

        Schil.MainContent = scherm;
        Acties.ZetScherm(sleutel, scherm);
        App.AppLog.Schrijf("brug", $"Scherm geopend: {Pad(sleutel)}");
    }

    /// <summary>"Broker › Nu bezig" voor een submenu-onderdeel, anders alleen de titel.</summary>
    private static string Pad(string sleutel)
    {
        var titel = Menukaart.Zoek(sleutel)?.Titel ?? sleutel;
        var punt = sleutel.IndexOf('.');
        return punt > 0 && Menukaart.Zoek(sleutel[..punt]) is { } ouder ? $"{ouder.Titel} › {titel}" : titel;
    }

    /// <summary>Het scherm bij een menu-onderdeel; wat nog niet gebouwd is, wordt een lege pagina.</summary>
    private static UIElement MaakScherm(MenuOnderdeel onderdeel) => onderdeel.Sleutel switch
    {
        "hoofdscherm" => new Hoofdscherm(),
        "broker.nubezig" => new Paginas.Broker.NuBezig(),
        "broker.health" => new Paginas.Broker.Health(),
        "broker.systeem" => new Paginas.Broker.Systeem(),
        "broker.tokens" => new Paginas.Broker.Tokens(),
        "broker.modellen" => new Paginas.Broker.Modellen(),
        "broker.logs" => new Paginas.Broker.Logs(),
        "instellingen" => new Paginas.Broker.Instellingen(),
        "imagefunn.tekstnaarbeeld" => new Modules.ImageFunn.TekstNaarBeeld(),
        "imagefunn.beeldnaarvideo" => new Modules.ImageFunn.VideoScherm(vanBeeld: true),
        "imagefunn.tekstnaarvideo" => new Modules.ImageFunn.VideoScherm(vanBeeld: false),
        "imagefunn.beeldnaartekst" => new Modules.ImageFunn.BeeldNaarTekst(),
        "imagefunn.vertalen" => new Modules.ImageFunn.VertaalScherm(),
        "imagefunn.film" => new Modules.ImageFunn.FilmScherm(),
        "imagefunn.wachtrij" => new Modules.ImageFunn.WachtrijScherm(),
        "imagefunn.content" =>new Modules.ImageFunn.ContentScherm(),
        "tabstudio.nieuw" => new Modules.TabStudio.NieuweTab(),
        "tabstudio.afspelen" => new Modules.TabStudio.Afspelen(),
        "tabstudio.leerdata" => new Modules.TabStudio.Leerdata(referenties: false),
        "tabstudio.referenties" => new Modules.TabStudio.Leerdata(referenties: true),
        "tabstudio.meting" => new Modules.TabStudio.Meting(),
        "aistudio.project" => new Modules.AiStudio.ProjectScherm(),
        "aistudio.afhankelijkheden" => new Modules.AiStudio.AfhankelijkhedenScherm(),
        "aistudio.zoeken" => new Modules.AiStudio.ZoekScherm(),
        "aistudio.assistent" => new Modules.AiStudio.AssistentScherm(),
        "aistudio.chat" => new Modules.AiStudio.ChatScherm(),
        "aistudio.codevoorstel" => new Modules.AiStudio.CodevoorstelScherm(),
        _ => new LegePagina(onderdeel),
    };

    /// <summary>
    /// Eigen titelbalk: de inhoud loopt door tot bovenin het venster en de
    /// kleurbalk in de header is het stuk waarmee je sleept. De knoppen van
    /// Windows worden verborgen (Collapsed); de header heeft eigen
    /// vensterknoppen, zoals Jabasoft.App.
    /// </summary>
    private void RichtVensterIn()
    {
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;
        SetTitleBar(Header.Sleepgebied);
        Header.KoppelVenster(this);

        if (AppWindow.Presenter is OverlappedPresenter venster)
        {
            venster.Maximize();
        }
    }
}
