namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>
/// De startset voor de meetlat op Jabasoft.Brug zelf: vijftien vragen zoals je ze aan de Assistent zou stellen, met
/// de bestanden die er echt bij horen. Geen enkele vraag noemt een bestandsnaam, anders meet je het herkennen van
/// namen in plaats van het zoeken. Opgesteld door Claude (26-11-2026) en pas een meetlat als de gebruiker ze heeft
/// nagekeken; daarom komen ze binnen als niet nagekeken.
/// </summary>
public static class MeetlatStartset
{
    /// <summary>Het project waar deze set bij hoort (de bestandsnaam van de oplossing).</summary>
    public const string Oplossing = "Jabasoft.Brug.slnx";

    private const string App = @"src\Jabasoft.Brug.App\";

    public static readonly (string Vraag, string[] Bestanden)[] Vragen =
    [
        ("Waar wordt de database van de Brug bij het starten bijgewerkt naar het nieuwste schema?",
            [App + @"Data\BrugDatabase.cs"]),
        ("Hoe wordt een codevoorstel naar schijf geschreven, en hoe wordt het teruggezet als de bouw daarna mislukt?",
            [App + @"Modules\AiStudio\CodevoorstelScherm.cs", App + @"Modules\AiStudio\Analyse\Schrijfvangnet.cs", App + @"Modules\AiStudio\Analyse\Bouwcontrole.cs"]),
        ("Hoe bouwt AI Studio een voorstel proef zonder de echte projectbestanden aan te raken?",
            [App + @"Modules\AiStudio\Analyse\Proefbouw.cs"]),
        ("Waar wordt het antwoord van een taalmodel stukje voor stukje via de broker binnengehaald?",
            [App + @"Diensten\Modelvraag.cs"]),
        ("Hoe worden gesprekken van de assistent en de chat bewaard en later teruggehaald?",
            [App + @"Modules\AiStudio\Gesprekopslag.cs", App + @"Modules\AiStudio\Gespreksvak.cs"]),
        ("Hoe weet de app of de broker draait, en hoe wordt hij gestart als hij uit staat?",
            [App + @"Diensten\Brokerbewaking.cs"]),
        ("Waar worden processor, geheugen en videokaart gemeten voor bovenin het venster?",
            [App + @"Diensten\Systeemmeter.cs", App + @"Controls\Systeemblok.xaml.cs"]),
        ("Hoe is het menu met de uitklapbare onderdelen opgebouwd, en waar staat welke schermen erin zitten?",
            [App + @"Regios\Menu\Menukaart.cs", App + @"Regios\Menu\Navigatiemenu.xaml.cs"]),
        ("Waar wordt bepaald welk scherm er opent bij een keuze in het menu, en waarom blijft een scherm bewaard als je wegklikt?",
            [App + @"MainWindow.xaml.cs"]),
        ("Hoe wordt het project in de zoekindex gezet, en hoe zoek je erin op betekenis?",
            [App + @"Modules\AiStudio\Zoekindex.cs"]),
        ("Hoe zet TabStudio de bestanden en de database van de oude omgeving eenmalig over?",
            [App + @"Modules\TabStudio\Overstap.cs"]),
        ("Hoe wordt een bijgevoegde afbeelding eerst door het beeldmodel beschreven voordat de vraag naar het codemodel gaat?",
            [App + @"Modules\AiStudio\Beeldbeschrijver.cs"]),
        ("Waar wordt HTML uit een antwoord als pagina getoond, zonder dat een link in die HTML ergens anders heen kan?",
            [App + @"Modules\AiStudio\Voorbeeldpaneel.cs"]),
        ("Hoe worden fouten die nergens worden opgevangen toch vastgelegd, zodat je na een crash kunt zien wat er gebeurde?",
            [App + @"Diensten\Foutenlog.cs", App + @"App.xaml.cs"]),
        ("Hoe worden de projecten van een oplossing in lagen getekend, met pijlen naar waar ze op leunen?",
            [App + @"Modules\AiStudio\AfhankelijkhedenScherm.cs", App + @"Modules\AiStudio\Analyse\Afhankelijkheden.cs"]),
    ];

    /// <summary>Hoort de startset bij dit project?</summary>
    public static bool HoortBij(string? project) =>
        project is not null && string.Equals(Path.GetFileName(project), Oplossing, StringComparison.OrdinalIgnoreCase);
}
