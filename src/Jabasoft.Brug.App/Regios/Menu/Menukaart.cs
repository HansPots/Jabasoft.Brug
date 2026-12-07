namespace Jabasoft.Brug.App.Regios.Menu;

/// <summary>
/// Wat er in het menu van de Brug staat. Op een plek, zodat een nieuw
/// scherm of een nieuwe module hier een regel bijkrijgt en verder niets.
/// </summary>
public static class Menukaart
{
    public const string Startscherm = "hoofdscherm";

    public static IReadOnlyList<MenuOnderdeel> Onderdelen { get; } =
    [
        new("hoofdscherm", "Hoofdscherm", "",
            "Overzicht van de Brug, zoals het huidige Hoofdscherm van Jabasoft.", Fase: 2),

        new("broker", "Broker", "", Kinderen:
        [
            new("broker.nubezig", "Nu bezig", "",
                "Lopende verzoeken en de wachtrij, live vanuit de broker: wie vroeg wat, welk model, hoe lang al, en waarom iets wacht.", Fase: 3),
            new("broker.health", "Health", "",
                "Status van broker, database, AI-server, modellen, beeldservice en GPU.", Fase: 2),
            new("broker.systeem", "Systeem", "",
                "Live grafieken zoals Taakbeheer: processor, GPU, geheugen en VRAM over de laatste 60 seconden.", Fase: 3),
            new("broker.tokens", "Tokens", "",
                "Tokenverbruik: totaal, grafiek, per onderdeel en per week.", Fase: 3),
            new("broker.modellen", "Modellen", "",
                "Elk model op de AI-server: waarvoor het is, waar het goed en minder goed in is, en voor welke taak het ingesteld staat.", Fase: 3),
            new("broker.logs", "Logs", "",
                "Geschiedenis van alle verzoeken, met filters op client, model, fouten en duur.", Fase: 3),
        ]),

        // Modules: staan er al, maar zijn pas te openen als ze in de Brug zitten.
        // ImageFunn is de eerste (fase 4); zijn schermen komen er een voor een bij.
        new("imagefunn", "ImageFunn", "", Kinderen:
        [
            new("imagefunn.tekstnaarbeeld", "Tekst naar beeld", "",
                "Een beeld maken uit een omschrijving, met galerij.", Fase: 4),
            new("imagefunn.beeldnaartekst", "Beeld naar tekst", "",
                "Een beeld laten beschrijven, uitlezen of omzetten naar een prompt.", Fase: 4),
            new("imagefunn.beeldnaarvideo", "Beeld naar video", "",
                "Een beeld laten bewegen.", Fase: 4),
            new("imagefunn.tekstnaarvideo", "Tekst naar video", "",
                "Een video maken uit een omschrijving.", Fase: 4),
            new("imagefunn.prompt", "Prompt", "",
                "Werken aan prompts met taalmodellen: Nederlandse tekst of ondertitels (srt) naar het Engels vertalen, en een omschrijving door een zelf gekozen model laten omschrijven tot een prompt.", Fase: 4),
            new("imagefunn.film", "Film maken", "",
                "Een verhaal in scènes, met cast, sleutelbeelden en de film.", Fase: 4),
            new("imagefunn.wachtrij", "Wachtrij", "",
                "Opdrachten die klaarstaan om gemaakt te worden, per model: hervatten, pauzeren, stoppen en opnieuw proberen.", Fase: 4),
            new("imagefunn.content", "Content", "",
                "Alle gemaakte beelden, video's en films in groepen en met labels; een groep uitzetten verbergt hem in de andere schermen.", Fase: 4),
        ]),
        // TabStudio is de tweede (fase 5): van audio naar gitaartab, en het leren van de snaarkeuze.
        new("tabstudio", "TabStudio", "", Kinderen:
        [
            new("tabstudio.nieuw", "Nieuwe tab", "",
                "Een YouTube-link of eigen opname omzetten naar een gitaartab.", Fase: 5),
            new("tabstudio.afspelen", "Afspelen", "",
                "De bibliotheek: een tab afspelen met de echte opname, en noten verbeteren.", Fase: 5),
            new("tabstudio.leerdata", "Leerdata", "",
                "Video's met een tab in beeld waarvan TabStudio de snaarkeuze leert.", Fase: 5),
            new("tabstudio.referenties", "Referenties", "",
                "De stukken waarmee de meting werkt, met hun juiste tab.", Fase: 5),
            new("tabstudio.meting", "Meting", "",
                "Hoe goed de tabs zijn: de leercurve van het snaarmodel.", Fase: 5),
        ]),
        // AI Studio is de derde (fase 6): werken aan een Visual Studio-project met de taalmodellen via de broker.
        new("aistudio", "AI Studio", "", Kinderen:
        [
            new("aistudio.project", "Project", "",
                "Het Visual Studio-project kiezen waar AI Studio mee werkt, met de boom zoals de Solution Explorer.", Fase: 6),
            new("aistudio.afhankelijkheden", "Afhankelijkheden", "",
                "Welke projecten op elkaar leunen, getekend uit de projectbestanden, met uitleg van het model.", Fase: 6),
            new("aistudio.zoeken", "Zoeken", "",
                "Op trefwoord en op betekenis zoeken door het project, met de code ernaast.", Fase: 6),
            new("aistudio.assistent", "Assistent", "",
                "Een gesprek over het project: het model krijgt context uit de zoekindex en wordt nagekeken.", Fase: 6),
            new("aistudio.chat", "Chat", "",
                "Een gewone chat zonder project, ook met afbeeldingen.", Fase: 6),
            new("aistudio.codevoorstel", "Codevoorstel", "",
                "Wat een voorstel verandert per bestand, proefbouw met herstelrondes, en toepassen.", Fase: 6),
        ]),
        // De Proefbank is de vierde (fase 8): de broker zelf beproeven met eigen verkeer. Gezondheid en
        // Verbruik zitten al bij Broker (Health, Tokens) en komen hier niet nog eens.
        new("proefbank", "Proefbank", "", Kinderen:
        [
            new("proefbank.chat", "Chat", "",
                "Chatten via de broker, gewoon of stromend, met meetwaarden: tijd tot er iets binnenkomt, tijd tot het eerste woord en tokens per seconde, en het logboek van wat er heen en weer ging.", Fase: 8, Beschikbaar: false),
            new("proefbank.storm", "Storm", "",
                "Veel gemengde vragen (kort, lang stromend, embedding) tegelijk afvuren over een of meer modellen, en annuleren: handelt de broker ze netjes af, hoe vaak wisselt hij van model, schuift de rij door.", Fase: 8, Beschikbaar: false),
            new("proefbank.zoeken", "Zoeken", "",
                "Zinnen embedden en vergelijken met een gelijkenismatrix, en een map indexeren om semantisch in te zoeken, met de scores zichtbaar.", Fase: 8, Beschikbaar: false),
        ]),

        // Eigen onderdeel, los van de broker: gewoon in het menu, direct onder Proefbank.
        new("instellingen", "Instellingen", "",
            "AI-provider, Hermes, Goose, modellen, de ruimte, en de instellingen van elke module.", Fase: 3),
    ];

    /// <summary>Zoekt een onderdeel op sleutel, ook in submenu's.</summary>
    public static MenuOnderdeel? Zoek(string sleutel) => Zoek(Onderdelen, sleutel);

    private static MenuOnderdeel? Zoek(IEnumerable<MenuOnderdeel> lijst, string sleutel)
    {
        foreach (var onderdeel in lijst)
        {
            if (onderdeel.Sleutel == sleutel)
            {
                return onderdeel;
            }

            if (onderdeel.Kinderen is { } kinderen && Zoek(kinderen, sleutel) is { } gevonden)
            {
                return gevonden;
            }
        }

        return null;
    }
}
