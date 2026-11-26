using System.Diagnostics;
using System.Text.RegularExpressions;
using Jabasoft.Brug.App.Diensten;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>
/// Laat het beeldmodel (beeldModel in Broker › Instellingen) bijgevoegde afbeeldingen beschrijven. De beschrijving gaat
/// als TEKST naar het gewone model, dat zelf geen beelden hoeft te kunnen. Twee stappen: eerst kiest het model uit vaste
/// woorden wat voor afbeelding het is (een SQL-resultaat vraagt om een andere beschrijving dan een foto of een
/// foutmelding), dan beschrijft het hem met de instructie voor die soort. Overgenomen uit de oude AI Studio
/// (Afbeeldingsbeschrijver), met dezelfde instructies; gedeeld door Assistent en Chat.
/// </summary>
public static partial class Beeldbeschrijver
{
    /// <summary>Wat voor afbeelding het is - bepaalt hoe het beeldmodel hem beschrijft.</summary>
    private enum Beeldsoort
    {
        Tabel,
        Scherm,
        Foutmelding,
        Code,
        Diagram,
        Foto,
        Ontwerp,
        Anders,
    }

    private const string BeeldAlgemeen =
        "Je beschrijft een afbeelding voor een ontwikkelaar die aan een .NET-project werkt. Wat je schrijft is het " +
        "ENIGE wat een tweede model van de afbeelding te zien krijgt, dus het moet volledig en nauwkeurig zijn. " +
        "Wees feitelijk: schrijf alleen wat je ziet, en zeg het als iets onleesbaar of onzeker is in plaats van te " +
        "gokken. Doe geen aannames over code en beantwoord de vraag van de gebruiker zelf niet. " +
        "Zijn er meerdere afbeeldingen, beschrijf ze dan elk apart onder de kop 'Afbeelding 1', 'Afbeelding 2' enzovoort, " +
        "in de volgorde waarin ze zijn aangeleverd (de eerste is meestal het origineel, een latere kan een nagebouwd " +
        "resultaat zijn). Vraagt de gebruiker om een vergelijking of om de verschillen, noem die dan na de beschrijvingen " +
        "onder de kop 'Verschillen': wat er in de ene wel staat en in de andere niet, en kleuren, vormen of posities die " +
        "afwijken. ";

    /// <summary>Het woord waarmee het model een afbeeldingssoort kiest, en de instructie voor die soort.</summary>
    private static readonly (Beeldsoort Soort, string Woord, string Omschrijving, string Instructie)[] BeeldSoorten =
    [
        (Beeldsoort.Tabel, "TABEL",
            "een tabel of gegevensraster: een SQL-resultaat, spreadsheet, datagrid of lijst met kolommen",
            "Dit is een TABEL. Geef eerst, als zichtbaar, de query of titel letterlijk. Geef daarna de tabel als " +
            "markdown-tabel: de kolomkoppen EXACT zoals ze staan, en ALLE zichtbare rijen, met elke waarde letterlijk " +
            "(NULL als NULL, lege cellen leeg, getallen en datums precies zoals getoond). Laat geen rijen of kolommen " +
            "weg en vat niets samen. Noem daarna het aantal rijen en kolommen, en of er meer rijen zijn dan zichtbaar " +
            "(scrollbalk, afgekapte tekst, een rijtelling). Noem alleen echt opvallende waarden: NULL's, dubbelen, " +
            "afwijkende waarden."),
        (Beeldsoort.Scherm, "SCHERM",
            "een screenshot van een programma of website: vensters, formulieren, knoppen, tabbladen",
            "Dit is een SCHERM van een programma. Beschrijf: (1) welk programma en welk scherm of tabblad; (2) alle " +
            "zichtbare tekst LETTERLIJK per gebied (titel, menu, tabbladen, labels, knoppen, meldingen, waarden); (3) de " +
            "opbouw van boven naar beneden en van links naar rechts, gelijksoortige elementen per rij in een regel; " +
            "(4) de status: wat is ingevuld, geselecteerd, uitgeschakeld, gemarkeerd of rood; (5) wat opvalt, ontbreekt " +
            "of afgekapt is."),
        (Beeldsoort.Foutmelding, "FOUTMELDING",
            "een foutmelding, waarschuwing, dialoogvenster, stacktrace of consoleuitvoer",
            "Dit is een FOUTMELDING of tekstuitvoer. Neem de VOLLEDIGE tekst letterlijk over, teken voor teken: " +
            "foutcodes, uitzonderingsnamen, bestandsnamen, regelnummers, paden, stacktrace-regels en de knoppen in het " +
            "dialoogvenster. Zet de tekst in een codeblok. Noem daarna in een zin welk programma of venster het is en " +
            "of er kleuren of pictogrammen (rood kruis, waarschuwingsdriehoek) bij zitten."),
        (Beeldsoort.Code, "CODE",
            "een fragment broncode, of een code-editor",
            "Dit is CODE. Neem de code letterlijk over in een codeblok, precies zoals getoond (inspringing, " +
            "hoofdletters en haakjes), met regelnummers als die zichtbaar zijn. Noem de taal, het bestand als de " +
            "tabnaam zichtbaar is, en wat gemarkeerd is: gekleurde regels, rode of gele golflijntjes, breakpoints. " +
            "Is er regel-voor-regel tekst afgekapt of onleesbaar, zeg dat dan."),
        (Beeldsoort.Diagram, "DIAGRAM",
            "een diagram, grafiek, stroomschema, architectuurplaatje of schets",
            "Dit is een DIAGRAM. Noem het soort (stroomschema, klassendiagram, grafiek, schets), alle blokken of " +
            "knooppunten met hun tekst letterlijk, en ALLE verbindingen als 'A -> B (label)' met de richting van de " +
            "pijlen. Bij een grafiek: assen, eenheden, reeksen en de waarden die je kunt aflezen. Noem de indeling " +
            "(groepen, lagen) en wat opvalt."),
        (Beeldsoort.Foto, "FOTO",
            "een foto van een voorwerp, apparaat of situatie",
            "Dit is een FOTO. Beschrijf in een zin wat het is (soort, merk en model, kleur), en geef daarna alle " +
            "zichtbare tekst LETTERLIJK, ook kleine tekst zoals modelnummers en opschriften. Beschrijf de opbouw van " +
            "boven naar beneden, per rij of gebied van links naar rechts; noem een groep gelijke elementen (toetsen, " +
            "poorten) per rij in een regel. Noem wat een display of indicator toont en wat opvalt."),
        (Beeldsoort.Ontwerp, "ONTWERP",
            "de gebruiker wil dit plaatje NABOUWEN of omzetten naar een scherm, HTML, XAML of andere code (maak na, bouw na, geef de HTML/XAML ervan)",
            "Dit plaatje moet worden NAGEBOUWD (als HTML, XAML of een ander scherm). Beschrijf daarom de VORM, niet " +
            "alleen de inhoud. (1) Het geheel: verhouding breedte:hoogte, een schatting van de afmetingen, de " +
            "achtergrondkleur en de vorm van de buitenrand. (2) De opbouw als gebieden van boven naar beneden, en per " +
            "rij van links naar rechts elk element. (3) Per element: de tekst LETTERLIJK, de vorm (rechthoek, " +
            "afgerond, rond), de kleur van vulling, tekst en rand als hex-waarde (schat zo nauwkeurig mogelijk), en of " +
            "het meerdere rijen of kolommen beslaat, bijvoorbeeld 'beslaat 2 rijen' of 'dubbel zo breed'. " +
            "(4) Herhalende elementen als raster: aantal rijen en kolommen, en welke cellen afwijken (samengevoegd, " +
            "ontbrekend, andere kleur). (5) Lettertype: schreefloos of niet, dikte, relatieve grootte, uitlijning; " +
            "pictogrammen en symbolen met wat ze voorstellen. (6) Displays, velden en indicatoren: kleur, inhoud en " +
            "kleine labels. (7) Hoekafronding, schaduw en de tussenruimte (klein, middel, groot). Sluit af met een " +
            "kleurenpalet: naam = hex-waarde. Zeg het als je iets niet kunt zien of schatten."),
        (Beeldsoort.Anders, "ANDERS",
            "iets anders",
            "Beschrijf wat je ziet: wat het is, alle zichtbare tekst LETTERLIJK, hoe het geordend is en wat opvalt."),
    ];

    private static readonly string BeeldSoortSysteemBericht =
        "Je deelt een afbeelding in. EERST kijk je naar de vraag van de gebruiker: vraagt die om iets te MAKEN, BOUWEN, " +
        "NA TE MAKEN, om te zetten of te implementeren op basis van dit plaatje (als scherm, HTML, XAML of andere " +
        "code, bijvoorbeeld 'maak van dit scherm ...', 'bouw dit na', 'deze rekenmachine in ons project')? Dan is het " +
        "antwoord ONTWERP, wat er ook op het plaatje staat - ook bij een foto van een voorwerp. Anders kies je op " +
        "basis van het plaatje. Antwoord met PRECIES één van deze woorden en met niets anders: " +
        string.Join(", ", BeeldSoorten.Select(soort => soort.Woord)) + ". " +
        string.Join(" ", BeeldSoorten.Select(soort => $"{soort.Woord}: {soort.Omschrijving}.")) +
        " Geen uitleg, geen leestekens, alleen dat ene woord.";

    [GeneratedRegex(@"\b(maak|maken|bouw|bouwen|nabouw\w*|namaak\w*|na\s?maken|ontwerp\w*|implementeer\w*|omzetten|zet\s+\w+\s+om|html|xaml|css|kloon|kopieer)\b|\bzoals\s+(dit|deze)\b|\blijkt\s+op\b", RegexOptions.IgnoreCase)]
    private static partial Regex NabouwVraag();

    /// <summary>
    /// De vraag met de beschrijving erbij, zoals hij naar het gewone model
    /// gaat. Bij een ontwerp staat er expliciet dat het plaatje het VOORBEELD
    /// is voor wat er gemaakt moet worden - anders leest een model de
    /// beschrijving als losse mededeling en zegt het dat het plaatje niets met
    /// het project te maken heeft.
    /// </summary>
    public static string Verrijk(string vraag, string beschrijving, bool ontwerp) => ontwerp
        ? $"{vraag}\n\n[De gebruiker bedoelt met 'dit' een afbeelding die als VOORBEELD dient voor wat er in dit project gemaakt of aangepast moet worden. " +
          $"Bouw het na op basis van deze beschrijving van de vorm, opbouw en kleuren:\n{beschrijving}]"
        : $"{vraag}\n\n[Bijgevoegde afbeelding, beschreven door een beeldmodel:\n{beschrijving}]";

    /// <summary>
    /// Het omgekeerde van <see cref="Verrijk"/>: alleen de oorspronkelijke
    /// vraag, zonder het aangehangen blok met de ruwe beeldbeschrijving.
    /// Gebruikt wanneer een antwoord uit het afbeeldingsgesprek wordt
    /// overgenomen naar het projectgesprek (Projectassistent.NeemOver): het
    /// ANTWOORD zelf beschrijft het ontwerp of de afbeelding meestal ook al
    /// (het model gebruikte de beschrijving immers om te antwoorden), dus
    /// de volledige ruwe beschrijving nog eens apart meesturen is dubbelop -
    /// twee keer dezelfde afbeelding beschreven, aan een volgend model.
    /// </summary>
    public static string ZonderBeschrijving(string verrijkteVraag)
    {
        var plek = verrijkteVraag.IndexOf("\n\n[", StringComparison.Ordinal);
        return plek < 0 ? verrijkteVraag : verrijkteVraag[..plek].TrimEnd();
    }

    private static Beeldsoort? LeesBeeldsoort(string antwoord)
    {
        var woord = antwoord.Trim().Trim('.', '"', '\'', '`', '*', '!', ':', ' ');

        foreach (var (soort, w, _, _) in BeeldSoorten)
        {
            if (string.Equals(woord, w, StringComparison.OrdinalIgnoreCase))
            {
                return soort;
            }
        }

        return null;
    }

    /// <summary>
    /// Beschrijft de afbeeldingen (base64). De vraag gaat mee als richting, maar het model beantwoordt hem niet.
    /// Lege beschrijving met een reden als het niet lukte.
    /// </summary>
    public static async Task<(string Beschrijving, long Tokens, bool Ontwerp, string? Fout)> BeschrijfAsync(
        string applicatie, string vraag, IReadOnlyList<string> afbeeldingen, Action<string>? meld = null)
    {
        var (keuze, kiesFout) = await Modelvraag.KiesAsync("beeldModel", terugvalOpChat: false);
        if (keuze is null)
        {
            return ("", 0, false, "Er staat nog geen beeldmodel ingesteld (Broker › Instellingen) om afbeeldingen te kunnen gebruiken.");
        }

        if (keuze.Model.Contains("embed", StringComparison.OrdinalIgnoreCase))
        {
            return ("", 0, false, $"{keuze.Model} is een embeddingmodel en kan geen beelden lezen. Kies een beeldmodel bij Broker › Instellingen.");
        }

        var duur = Stopwatch.StartNew();
        meld?.Invoke($"{keuze.Model} bekijkt {afbeeldingen.Count} afbeelding(en)…");
        var (soort, soortTokens) = await BepaalBeeldsoortAsync(keuze, applicatie, vraag, afbeeldingen);
        var soortNaam = BeeldSoorten.First(s => s.Soort == soort);

        meld?.Invoke($"{keuze.Model} beschrijft de afbeelding als {soortNaam.Woord}…");
        var uitkomst = await Modelvraag.VraagAsync(keuze,
        [
            new("system", BeeldAlgemeen + soortNaam.Instructie),
            new("user", $"De gebruiker vraagt (ter context, niet beantwoorden): {vraag}", afbeeldingen),
        ], applicatie, $"Afbeelding ({soortNaam.Woord})");

        var beschrijving = uitkomst.Antwoord?.Trim() ?? "";
        App.AppLog.Schrijf("aistudio", $"Afbeelding: {keuze.Model} beschreef hem als {soortNaam.Woord}, {beschrijving.Length} tekens, {uitkomst.Tokens + soortTokens} tokens, {duur.Elapsed.TotalSeconds:F1} s");
        return beschrijving.Length == 0
            ? ("", uitkomst.Tokens + soortTokens, false, uitkomst.Fout ?? $"{keuze.Model} gaf geen beschrijving van de afbeelding. Kan dat model beelden lezen?")
            : (beschrijving, uitkomst.Tokens + soortTokens, soort == Beeldsoort.Ontwerp, null);
    }

    /// <summary>Laat het beeldmodel kiezen wat voor afbeelding het is; één keer opnieuw bij een onbruikbaar antwoord, anders ANDERS.</summary>
    private static async Task<(Beeldsoort Soort, long Tokens)> BepaalBeeldsoortAsync(
        Modelvraag.Keuze keuze, string applicatie, string vraag, IReadOnlyList<string> afbeeldingen)
    {
        // Vraagt de gebruiker in zoveel woorden om iets na te bouwen, dan is het een ontwerp, ook bij een foto.
        if (NabouwVraag().IsMatch(vraag))
        {
            return (Beeldsoort.Ontwerp, 0);
        }

        var berichten = new List<Modelvraag.Bericht>
        {
            new("system", BeeldSoortSysteemBericht),
            new("user", $"De vraag van de gebruiker (alleen ter context): {vraag}\n\nWelk soort afbeelding is dit?", afbeeldingen),
        };
        var eerste = await Modelvraag.VraagAsync(keuze, berichten, applicatie, "Afbeelding (soort bepalen)", limiet: TimeSpan.FromMinutes(10));
        var tokens = eerste.Tokens;
        var soort = LeesBeeldsoort(eerste.Antwoord ?? "");
        if (soort is null && eerste.Antwoord is { Length: > 0 } antwoord)
        {
            berichten.Add(new("assistant", antwoord));
            berichten.Add(new("user", "Dat is geen van de toegestane woorden. Kies er precies één: " + string.Join(", ", BeeldSoorten.Select(s => s.Woord)) + "."));
            var tweede = await Modelvraag.VraagAsync(keuze, berichten, applicatie, "Afbeelding (soort bepalen)", limiet: TimeSpan.FromMinutes(10));
            tokens += tweede.Tokens;
            soort = LeesBeeldsoort(tweede.Antwoord ?? "");
        }

        return (soort ?? Beeldsoort.Anders, tokens);
    }
}
