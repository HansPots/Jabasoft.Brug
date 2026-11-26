using System.Diagnostics;
using System.Text.RegularExpressions;
using Jabasoft.Brug.App.Diensten;
using Jabasoft.Brug.App.Modules.AiStudio.Analyse;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>Een bestand dat als context meeging: relatief pad (voor op het scherm), volledig pad, en hoe goed het paste.</summary>
public sealed record Bron(string Pad, string VolledigPad, int Percentage, bool IsNieuw = false);

/// <summary>Wat een vraag opleverde: het antwoord voor het scherm, de vraag zoals die naar het model ging, en de cijfers.</summary>
public sealed record Projectantwoord(string Antwoord, string ModelVraag, string Model, long Tokens, int Rondes, bool Gecontroleerd, IReadOnlyList<Bron> Bronnen);

/// <summary>
/// Het gesprek met het model OVER het gekozen project, los van het scherm (de vraag-pijplijn van de oude
/// Projectassistent). Per vraag:
/// 1. bijgevoegde afbeeldingen laten beschrijven door het beeldmodel (de beschrijving gaat als tekst mee);
/// 2. zoeken naar wat ermee te maken heeft: bestanden die de vraag bij naam noemt eerst, dan de zoekindex (alleen
///    treffers dicht bij de beste); bij een korte vervolgvraag met de vorige vraag en zijn bestanden erbij;
/// 3. het model antwoorden, in rondes: zegt het "MEER CONTEXT NODIG" (eventueel met een bestandsnaam), dan komen er
///    bestanden bij, tot het ingestelde aantal extra rondes (maxContextRondes);
/// 4. citaatcontrole: noemt het antwoord een bestand dat niet is meegestuurd, dan staat dat erboven;
/// 5. kruiscontrole door het controlemodel (als dat ingesteld is), met een andere opdracht voor een uitlegvraag dan
///    voor een wijzigingsverzoek; vindt het een fout, dan vervangt zijn gecorrigeerde antwoord het oorspronkelijke.
/// De context wordt per vraag opnieuw opgebouwd; het zichtbare gesprek (vraag en antwoord) gaat elke keer mee.
/// </summary>
public sealed partial class Projectgesprek
{
    public const string Applicatie = "AI Studio";

    private const int MaxContextbestanden = 6;
    private const long MaxLeesbareGrootte = 512 * 1024;
    private const int EersteRondeBestanden = 3;
    private const int MeerPerRonde = 2;

    /// <summary>Een zoekresultaat telt alleen mee als het minstens zo dicht bij de beste treffer zit.</summary>
    private const double RelatieveGrens = 0.85;

    private readonly List<Modelvraag.Bericht> _verloop = [];
    private readonly List<Bron> _bronnen = [];
    private List<Bron> _vorigeBronnen = [];
    private Modelvraag.Bericht? _overdrachtVraag;

    /// <summary>De bestanden die voor het laatste antwoord als context meegingen (voor het codevoorstel).</summary>
    public IReadOnlyList<Bron> Bronnen => _bronnen;

    /// <summary>Het laatste volledige antwoord, na alle rondes en controles.</summary>
    public string LaatsteAntwoord { get; private set; } = "";

    /// <summary>Wat het model van het gesprek weet: vraag en antwoord per beurt, zonder de context.</summary>
    public IReadOnlyList<Modelvraag.Bericht> Verloop => _verloop;

    [GeneratedRegex(@"\b(ui|gui|interface|scherm|schermen|venster|knop|knoppen|layout|xaml|tabblad)\b", RegexOptions.IgnoreCase)]
    private static partial Regex UiVraag();

    /// <summary>Alles weg: het gesprek, de bronnen en het laatste antwoord.</summary>
    public void Wis()
    {
        _verloop.Clear();
        _bronnen.Clear();
        _vorigeBronnen = [];
        _overdrachtVraag = null;
        LaatsteAntwoord = "";
    }

    /// <summary>Een bewaard gesprek terugzetten: wat het model ervan wist (de bronnen zijn er dan niet meer).</summary>
    public void Herstel(IEnumerable<Beurt> beurten)
    {
        Wis();
        foreach (var beurt in beurten.Where(b => b.Rol is "user" or "assistant"))
        {
            _verloop.Add(new Modelvraag.Bericht(beurt.Rol, beurt.ModelTekst ?? beurt.Tekst));
            if (beurt.Rol == "assistant")
            {
                LaatsteAntwoord = beurt.Tekst;
            }
        }
    }

    /// <summary>
    /// Het laatste antwoord uit het afbeeldingsgesprek overnemen: het komt in het verloop, zodat het volgende antwoord
    /// het kent en het codevoorstel ervan uit kan gaan. Een eerdere overname gaat er eerst uit (niet opstapelen).
    /// </summary>
    public void NeemOver(string vraag, string antwoord)
    {
        if (_overdrachtVraag is not null)
        {
            var plek = _verloop.FindIndex(b => ReferenceEquals(b, _overdrachtVraag));
            if (plek >= 0)
            {
                _verloop.RemoveAt(plek);
                if (plek < _verloop.Count)
                {
                    _verloop.RemoveAt(plek);
                }
            }
        }

        _overdrachtVraag = new Modelvraag.Bericht("user", $"Ter context, uit het gesprek over een afbeelding:\n{Beeldbeschrijver.ZonderBeschrijving(vraag)}");
        _verloop.Add(_overdrachtVraag);
        _verloop.Add(new Modelvraag.Bericht("assistant", antwoord));
        LaatsteAntwoord = antwoord;
    }

    /// <summary>
    /// Stelt de vraag over het project. <paramref name="meld"/> krijgt elke stap (voor de statusregel). Lukt het niet
    /// (broker weg, geen model, beeldmodel faalt), dan is het antwoord null en staat de reden in Fout.
    /// </summary>
    public async Task<(Projectantwoord? Antwoord, string? Fout)> VraagAsync(
        string projectPad, string vraag, IReadOnlyList<string> afbeeldingen, string? htmlBijlage, Action<string> meld)
    {
        if (htmlBijlage is not null)
        {
            vraag = $"{vraag}\n\n[Eerder gegenereerde HTML, ter referentie:\n```html\n{htmlBijlage}\n```]";
        }

        var klok = Stopwatch.StartNew();
        var (keuze, fout) = await Modelvraag.KiesAsync("codeModel");
        if (keuze is null)
        {
            return (null, fout);
        }

        long tokens = 0;
        if (afbeeldingen.Count > 0)
        {
            var (beschrijving, beeldTokens, ontwerp, beeldFout) = await Beeldbeschrijver.BeschrijfAsync(Applicatie, vraag, afbeeldingen, meld);
            if (beeldFout is not null)
            {
                return (null, beeldFout);
            }

            tokens += beeldTokens;
            vraag = Beeldbeschrijver.Verrijk(vraag, beschrijving, ontwerp);
        }

        var projectRoot = Path.GetDirectoryName(projectPad) ?? projectPad;

        // Eén zoekopdracht voor de hele vraag; de rondes bladeren daarna door de ranglijst.
        meld("Zoeken naar wat ermee te maken heeft…");
        var zoekVraag = BouwZoekvraag(vraag);
        var semantisch = await ZoekRelevanteBestandenAsync(projectPad, zoekVraag);
        var genoemd = BepaalGenoemdeBestanden(projectPad, zoekVraag);

        if (IsKortVervolg(vraag) && _vorigeBronnen.Count > 0)
        {
            genoemd = _vorigeBronnen.Select(b => b.VolledigPad).Take(3).Concat(genoemd)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxContextbestanden).ToList();
        }
        else if (genoemd.Count == 0 && semantisch.Count == 0 && _vorigeBronnen.Count > 0)
        {
            genoemd = _vorigeBronnen.Select(b => b.VolledigPad).Take(MaxContextbestanden).ToList();
        }

        var relevant = SamenstelContext(genoemd, semantisch, out var eersteRonde);
        var maxPogingen = 1 + (int)Math.Clamp(await Modelvraag.InstellingAsync("maxContextRondes", 0), 0, 5);
        var systeemBericht = BouwSysteemBericht(magMeerContextVragen: maxPogingen > 1);

        _bronnen.Clear();
        var bestandsBerichten = new List<Modelvraag.Bericht>();
        var gebruikt = 0;
        var laatsteAntwoord = "";
        string? gevraagdBestand = null;
        var rondes = 0;

        for (var poging = 1; poging <= maxPogingen; poging++)
        {
            rondes = poging;
            List<(Modelvraag.Bericht Bericht, Bron Bron)> nieuw;

            var specifiekPad = gevraagdBestand is not null ? Projectbestanden.Vind(projectPad, gevraagdBestand) : null;
            var alVerzonden = specifiekPad is not null && _bronnen.Any(b => string.Equals(b.VolledigPad, specifiekPad, StringComparison.OrdinalIgnoreCase));
            if (specifiekPad is not null && !alVerzonden)
            {
                // Gericht verzoek van het model: dit bestand in plaats van de volgende uit de ranglijst.
                nieuw = await LeesAsync([(specifiekPad, 100)], projectRoot);
            }
            else
            {
                var grootte = poging == 1 ? eersteRonde : MeerPerRonde;
                var batch = relevant.Skip(gebruikt).Take(grootte).ToList();
                gebruikt += batch.Count;
                nieuw = await LeesAsync(batch, projectRoot);
            }

            gevraagdBestand = null;
            foreach (var (bericht, bron) in nieuw)
            {
                if (!_bronnen.Any(b => string.Equals(b.VolledigPad, bron.VolledigPad, StringComparison.OrdinalIgnoreCase)))
                {
                    bestandsBerichten.Add(bericht);
                    _bronnen.Add(bron);
                }
            }

            // Cumulatief: een volgende ronde heeft ook de bestanden van de vorige.
            var berichten = new List<Modelvraag.Bericht> { new("system", systeemBericht) };
            berichten.AddRange(_verloop);
            berichten.AddRange(bestandsBerichten);
            berichten.Add(new Modelvraag.Bericht("user", vraag));

            meld(maxPogingen > 1
                ? $"{keuze.Model} denkt na (ronde {poging} van {maxPogingen}, {bestandsBerichten.Count} bestanden)…"
                : $"{keuze.Model} denkt na ({bestandsBerichten.Count} bestanden)…");
            var onderdeel = maxPogingen > 1 ? $"Gebruikersvraag — ronde {poging} van {maxPogingen}" : "Gebruikersvraag";
            var uitkomst = await Modelvraag.VraagAsync(keuze, berichten, Applicatie, onderdeel);
            tokens += uitkomst.Tokens;

            if (uitkomst.Antwoord is null)
            {
                if (poging == 1)
                {
                    return (null, uitkomst.Fout);
                }

                break;  // ronde 1 gaf al een antwoord; dat blijft staan
            }

            var (schoon, meerContextNodig, nieuwGevraagd) = VerwerkAntwoord(uitkomst.Antwoord);
            laatsteAntwoord = schoon.Length == 0 ? "Het model gaf geen antwoord." : schoon;
            gevraagdBestand = nieuwGevraagd;

            var nogMeerTeHalen = gevraagdBestand is not null || gebruikt < relevant.Count;
            if (!meerContextNodig || poging == maxPogingen || !nogMeerTeHalen)
            {
                break;
            }

            App.AppLog.Schrijf("aistudio", $"Assistent: {keuze.Model} vraagt om meer context (ronde {poging + 1})");
        }

        // Citaatcontrole: elke genoemde bestandsnaam moet ook echt meegestuurd zijn.
        var verzonden = new HashSet<string>(_bronnen.Select(b => Path.GetFileName(b.VolledigPad)), StringComparer.OrdinalIgnoreCase);
        var nietGelezen = HaalGeciteerdeBestandsnamen(laatsteAntwoord).Where(naam => !verzonden.Contains(naam)).ToList();
        if (nietGelezen.Count > 0)
        {
            laatsteAntwoord = $"⚠ Noemt bestand(en) die niet zijn meegestuurd (mogelijk afgeleid, niet gelezen): {string.Join(", ", nietGelezen)}\n\n{laatsteAntwoord}";
        }

        // Kruiscontrole door een ander model, als dat ingesteld is.
        var gecontroleerd = false;
        var (controle, _) = await Modelvraag.KiesAsync("controleModel", terugvalOpChat: false);
        if (controle is not null)
        {
            meld("Soort vraag bepalen…");
            var soort = await BepaalVraagsoortAsync(keuze, vraag);
            var controleBerichten = new List<Modelvraag.Bericht>
            {
                new("system", soort == Vraagsoort.Wijziging ? ControleWijzigingSysteemBericht : ControleSysteemBericht),
            };
            controleBerichten.AddRange(bestandsBerichten);
            controleBerichten.Add(new Modelvraag.Bericht("user", $"Oorspronkelijke vraag: {vraag}\n\nTe controleren antwoord:\n{laatsteAntwoord}"));

            meld($"{controle.Model} controleert het antwoord…");
            var nakijken = await Modelvraag.VraagAsync(controle, controleBerichten, Applicatie, "Controlevraag");
            tokens += nakijken.Tokens;
            if (nakijken.Antwoord is { } controleAntwoord)
            {
                gecontroleerd = true;
                if (!IsControleAkkoord(controleAntwoord))
                {
                    laatsteAntwoord = $"↺ Gecorrigeerd na controle door {controle.Model}:\n\n{controleAntwoord.Trim()}";
                    App.AppLog.Schrijf("aistudio", $"Assistent: controle door {controle.Model} vond een fout, antwoord gecorrigeerd");
                }
            }
            else
            {
                App.AppLog.Schrijf("aistudio", $"Assistent: controle mislukt: {nakijken.Fout}");
            }
        }

        // Het verloop blijft schoon: de vraag zonder context, en het uiteindelijke antwoord.
        _verloop.Add(new Modelvraag.Bericht("user", vraag));
        _verloop.Add(new Modelvraag.Bericht("assistant", laatsteAntwoord));
        if (_bronnen.Count > 0)
        {
            _vorigeBronnen = [.. _bronnen];
        }

        LaatsteAntwoord = laatsteAntwoord;
        App.AppLog.Schrijf("aistudio", $"Assistent: antwoord van {keuze.Model}, {rondes} ronde(s), {_bronnen.Count} bestanden, {tokens} tokens, {klok.Elapsed.TotalSeconds:0} s"
                                       + (gecontroleerd ? ", gecontroleerd" : ""));
        return (new Projectantwoord(laatsteAntwoord, vraag, keuze.Model, tokens, rondes, gecontroleerd, [.. _bronnen]), null);
    }

    /// <summary>
    /// Welke bestanden de Assistent bij deze vraag als context zou nemen, in volgorde, zonder het model te vragen:
    /// precies dezelfde zoekstappen als <see cref="VraagAsync"/> bij een eerste vraag. Voor de zoek-meetlat.
    /// <paramref name="EersteRonde"/>: hoeveel daarvan de eerste ronde meegaan.
    /// </summary>
    public async Task<(List<string> Paden, int EersteRonde)> ContextVoorAsync(string projectPad, string vraag)
    {
        var zoekVraag = BouwZoekvraag(vraag);
        var semantisch = await ZoekRelevanteBestandenAsync(projectPad, zoekVraag);
        var genoemd = BepaalGenoemdeBestanden(projectPad, zoekVraag);
        var lijst = SamenstelContext(genoemd, semantisch, out var eersteRonde);
        return ([.. lijst.Select(t => t.Pad).Take(MaxContextbestanden)], eersteRonde);
    }

    /// <summary>Een korte vraag in een lopend gesprek ("en de ui dan?") hoort bij het onderwerp van de vorige vraag.</summary>
    private bool IsKortVervolg(string vraag) =>
        _verloop.Count > 0 && vraag.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 12;

    /// <summary>De zoektekst: bij een korte vervolgvraag met de vorige vraag erbij, bij een UI-vraag met een hint naar XAML.</summary>
    private string BouwZoekvraag(string vraag)
    {
        var zoek = vraag;
        var vorige = _verloop.LastOrDefault(b => b.Role == "user")?.Content;
        if (IsKortVervolg(vraag) && !string.IsNullOrWhiteSpace(vorige))
        {
            zoek = $"{(vorige.Length > 600 ? vorige[..600] : vorige)}\n{vraag}";
        }

        if (UiVraag().IsMatch(vraag))
        {
            zoek += " XAML window scherm knoppen";
        }

        return zoek;
    }

    /// <summary>
    /// De treffers die de ondergrens halen, beste eerst. Haalt niets de ondergrens (scores verschillen per
    /// embeddingmodel), dan wat de helft ervan haalt; SamenstelContext snoeit daarna relatief tot de beste.
    /// </summary>
    private static async Task<List<Zoekindex.Treffer>> ZoekRelevanteBestandenAsync(string projectPad, string vraag)
    {
        var (treffers, _) = await Zoekindex.ZoekAsync(projectPad, vraag, MaxContextbestanden);
        var gesorteerd = treffers.OrderByDescending(t => t.Score).ToList();
        var boven = gesorteerd.Where(t => t.HaaltGrens).ToList();
        if (boven.Count > 0)
        {
            return boven;
        }

        var vloer = await Modelvraag.InstellingAsync("minimumSemanticScore", 0.5) / 2;
        return gesorteerd.Where(t => t.Score >= vloer).ToList();
    }

    /// <summary>
    /// Eerst wat de vraag bij naam noemt, dan de zoekresultaten dicht bij de beste. <paramref name="eersteRonde"/>:
    /// de genoemde bestanden, of anders de eerste paar zoekresultaten.
    /// </summary>
    private static List<(string Pad, int Percentage)> SamenstelContext(IReadOnlyList<string> genoemd, IReadOnlyList<Zoekindex.Treffer> semantisch, out int eersteRonde)
    {
        var namen = new HashSet<string>(genoemd, StringComparer.OrdinalIgnoreCase);
        var beste = semantisch.Select(t => t.Score).DefaultIfEmpty(0).Max();
        var overig = semantisch.Where(t => !namen.Contains(t.Pad) && t.Score >= beste * RelatieveGrens).ToList();
        var lijst = genoemd.Select(p => (p, 100)).Concat(overig.Select(t => (t.Pad, (int)Math.Round(t.Score * 100)))).ToList();
        eersteRonde = genoemd.Count > 0 ? genoemd.Count : Math.Min(EersteRondeBestanden, lijst.Count);
        return lijst;
    }

    /// <summary>Leest de bestanden echt in (de index bewaart alleen een fragment); een onleesbaar of te groot bestand wordt overgeslagen.</summary>
    private static async Task<List<(Modelvraag.Bericht Bericht, Bron Bron)>> LeesAsync(IEnumerable<(string Pad, int Percentage)> paden, string projectRoot)
    {
        var uit = new List<(Modelvraag.Bericht, Bron)>();
        foreach (var (pad, percentage) in paden)
        {
            try
            {
                if (!File.Exists(pad) || new FileInfo(pad).Length > MaxLeesbareGrootte)
                {
                    continue;
                }

                var inhoud = await File.ReadAllTextAsync(pad);
                var relatief = Relatief(projectRoot, pad);
                uit.Add((new Modelvraag.Bericht("user", $"Bestand: {relatief}\n```\n{inhoud}\n```"), new Bron(relatief, pad, percentage)));
            }
            catch (Exception fout) when (fout is IOException or UnauthorizedAccessException)
            {
            }
        }

        return uit;
    }

    public static string Relatief(string projectRoot, string pad)
    {
        var relatief = Path.GetRelativePath(projectRoot, pad);
        return relatief.StartsWith("..", StringComparison.Ordinal) ? pad : relatief;
    }

    /// <summary>Laat het model kiezen of het een uitlegvraag of een wijzigingsverzoek is; bij twijfel de gewone controle.</summary>
    private async Task<Vraagsoort> BepaalVraagsoortAsync(Modelvraag.Keuze keuze, string vraag)
    {
        var vorig = _verloop.LastOrDefault(b => b.Role == "assistant")?.Content;
        var berichten = new List<Modelvraag.Bericht>
        {
            new("system", VraagsoortSysteemBericht),
            new("user", string.IsNullOrWhiteSpace(vorig) ? $"Vraag: {vraag}"
                : $"Vorig antwoord (ingekort): {(vorig.Length > 500 ? vorig[..500] + "…" : vorig)}\n\nVraag: {vraag}"),
        };
        var eerste = await Modelvraag.VraagAsync(keuze, berichten, Applicatie, "Vraagsoort", limiet: TimeSpan.FromMinutes(1));
        var soort = LeesVraagsoort(eerste.Antwoord ?? "");
        if (soort is null && eerste.Antwoord is { } antwoord)
        {
            berichten.Add(new("assistant", antwoord));
            berichten.Add(new("user", $"Dat is geen van de toegestane woorden. Kies er precies één: {WoordWijziging} of {WoordUitleg}."));
            var tweede = await Modelvraag.VraagAsync(keuze, berichten, Applicatie, "Vraagsoort", limiet: TimeSpan.FromMinutes(1));
            soort = LeesVraagsoort(tweede.Antwoord ?? "");
        }

        return soort ?? Vraagsoort.BestaandeCode;
    }

    /// <summary>
    /// Het systeembericht voor het Controlemodel (zie AiServerSettings.ControleModel
    /// en het kruiscontrole-blok in VraagAsync). Vraagt expliciet om bij een fout
    /// meteen een VOLLEDIG herschreven antwoord te geven in plaats van alleen te
    /// zeggen wat er mis is - de gebruiker moet aan het eind een antwoord
    /// overhouden waar hij op kan vertrouwen, niet een lijst met kanttekeningen
    /// naast het oorspronkelijke (foute) antwoord.
    /// </summary>
    private const string ControleSysteemBericht =
        "Je bent een onafhankelijke controleur binnen AI Studio. Je krijgt een eerder antwoord op een vraag " +
        "over deze projectcode, en dezelfde bestanden die dat antwoord kreeg. Controleer ELKE bewering over wat " +
        "de code doet tegen de bijgevoegde bestanden - lees letterlijk na, neem niets zomaar over van het " +
        "antwoord zelf. Controleer ook elk codefragment dat het antwoord als citaat presenteert: staat dat " +
        "fragment LETTERLIJK zo in een van de bijgevoegde bestanden? Een fragment dat er alleen op lijkt of uit " +
        "het geheugen nagebouwd is (ook al is de strekking juist) telt als een fout. Controleer daarnaast of het " +
        "antwoord VOLLEDIG is: beschrijft het de hele keten van gebeurtenissen die de oorspronkelijke vraag " +
        "vraagt, tot en met het einde (bijvoorbeeld wat er uiteindelijk op schijf of in de staat van het " +
        "programma verandert), of stopt het halverwege bij een tussenstap terwijl de code verderop nog meer " +
        "doet? Een antwoord dat vroegtijdig afbreekt telt ook als een fout, ook als elke losse zin die er wél " +
        "staat klopt. Klopt alles - inclusief elk citaat woord voor woord, EN is het antwoord volledig? Antwoord " +
        "dan UITSLUITEND met het woord \"Klopt\". Klopt of ontbreekt er iets, beantwoord dan de oorspronkelijke " +
        "vraag zelf opnieuw, volledig en gecorrigeerd - geen foutenlijst en geen commentaar op het vorige " +
        "antwoord, gewoon het juiste, volledige antwoord zoals je dat zelf aan de gebruiker zou geven, en citeer " +
        "daarin alleen wat je letterlijk terugvindt.";

    /// <summary>Herkent of het Controlemodel geen fouten vond - de enige andere afspraak dan een volledig herschreven antwoord (zie ControleSysteemBericht).</summary>
    private static bool IsControleAkkoord(string controleAntwoord) =>
        controleAntwoord.Trim().TrimEnd('.', '!').Equals("Klopt", StringComparison.OrdinalIgnoreCase);

    /// <summary>De vaste regel waaraan VerwerkAntwoord een "meer context nodig"-signaal herkent - zie BouwSysteemBericht.</summary>
    private const string MeerContextMarker = "MEER CONTEXT NODIG";

    /// <summary>
    /// Het systeembericht, met of zonder de afspraak over MeerContextMarker
    /// - alleen vermelden als er ook echt een extra ronde mogelijk is
    /// (MaxContextRondes &gt; 0, ingesteld in Jabasoft). Zonder dat zou het
    /// model iets beloven wat de app toch nooit oppakt.
    /// </summary>
    private static string BouwSysteemBericht(bool magMeerContextVragen)
    {
        const string basis =
            "Je bent de Projectassistent binnen AI Studio. Je krijgt fragmenten (bestandspad en inhoud) uit een " +
            ".NET-oplossing, semantisch opgehaald bij de vraag van de gebruiker. Beantwoord de vraag in het Nederlands " +
            "en gebruik alleen wat je gekregen hebt. Noem bij elke bewering over wat code doet uit welk bestand dat " +
            "komt, zodat het na te kijken is. Bij een vraag over wat code doet (bijvoorbeeld een if/else of een " +
            "andere vertakking): lees letterlijk welke tak bij welke voorwaarde hoort voordat je antwoordt, en zeg " +
            "het expliciet als je iets AFLEIDT of vermoedt in plaats van rechtstreeks in de gegeven code leest - " +
            "zeker als je een bestand of klasse noemt die niet in de gegeven fragmenten stond. Citeer je een stukje " +
            "code als bewijs voor hoe de BESTAANDE code werkt, dan moet dat een LETTERLIJKE, exacte kopie uit het " +
            "gegeven fragment zijn - nooit uit het geheugen nagebouwd of een parafrase die er alleen op lijkt. Weet " +
            "je de exacte tekst niet meer zeker, citeer dan niet en beschrijf het in woorden. Je mag in woorden " +
            "uitleggen wat er zou moeten veranderen; een kort, expliciet gemarkeerd VOORBEELD van hoe iets NIEUWS " +
            "eruit zou kunnen zien mag ook verzonnen zijn - zolang duidelijk is dat het een voorbeeld is en geen " +
            "citaat uit bestaande code. Schrijf hier GEEN volledig herschreven bestand of lang codeblok uit en pas " +
            "zelf geen bestanden aan - dat gebeurt pas als de gebruiker daar expliciet om vraagt, via de knop Codevoorstel.";

        if (!magMeerContextVragen)
        {
            return basis + " Is de gegeven context niet genoeg om de vraag te beantwoorden, zeg dat dan gewoon.";
        }

        return basis +
            " Is de gegeven context niet genoeg om de vraag volledig te beantwoorden EN zouden extra bestanden uit " +
            $"dit project daar echt bij helpen, zet dan aan het einde van je antwoord op een eigen regel exact dit: " +
            $"{MeerContextMarker}. Weet je welk bestand je nodig hebt (bijvoorbeeld omdat het ernaar verwijst maar " +
            $"niet is meegestuurd), zet de bestandsnaam erachter: \"{MeerContextMarker}: <bestandsnaam>\", met de " +
            "echte naam van een bestand dat in de context wordt genoemd. Weet je het niet zeker, gebruik dan " +
            "alleen de marker zonder bestandsnaam - verzin nooit een naam. " +
            "Gebruik dit alleen als extra bestanden zouden helpen, niet als het antwoord simpelweg niet in dit " +
            "project te vinden is.";
    }

    /// <summary>
    /// Haalt MeerContextMarker uit het antwoord (welke regel hij ook op
    /// staat - een klein lokaal model houdt zich niet altijd exact aan "aan
    /// het einde"), en de bestandsnaam erachter als die erbij staat. Het
    /// scherm laat de marker zelf nooit zien - dat is interne huishouding
    /// tussen VraagAsync en het model, geen onderdeel van het antwoord.
    /// </summary>
    private static (string Tekst, bool MeerContextNodig, string? GevraagdBestand) VerwerkAntwoord(string antwoord)
    {
        if (!antwoord.Contains(MeerContextMarker, StringComparison.OrdinalIgnoreCase))
        {
            return (antwoord, false, null);
        }

        string? gevraagdBestand = null;
        var overgebleven = new List<string>();

        foreach (var regel in antwoord.Split('\n'))
        {
            var positie = regel.IndexOf(MeerContextMarker, StringComparison.OrdinalIgnoreCase);

            if (positie < 0)
            {
                overgebleven.Add(regel);
                continue;
            }

            var rest = regel[(positie + MeerContextMarker.Length)..].Trim(' ', '\t', ':', '-', '`', '"', '\'', '*');

            if (rest.Length > 0)
            {
                gevraagdBestand = rest;
            }
        }

        return (string.Join('\n', overgebleven).Trim(), true, gevraagdBestand);
    }

    /// <summary>Waar een vraag over gaat - bepaalt welke controle het antwoord krijgt.</summary>
    private enum Vraagsoort
    {
        /// <summary>Uitleg over wat de bestaande code doet, waar iets staat, hoe iets werkt.</summary>
        BestaandeCode,

        /// <summary>Een verzoek om iets aan te passen, toe te voegen of nieuw te maken.</summary>
        Wijziging,
    }

    private const string WoordWijziging = "WIJZIGING";
    private const string WoordUitleg = "UITLEG";

    private const string VraagsoortSysteemBericht =
        "Je deelt een vraag van een gebruiker in, in een gesprek over een .NET-project. Je mag met PRECIES één van " +
        "deze twee woorden antwoorden, en met niets anders: " + WoordWijziging + " of " + WoordUitleg + ". " +
        WoordWijziging + ": de gebruiker vraagt om iets aan te passen, toe te voegen, te maken, te verbeteren, te " +
        "veranderen of te implementeren aan de code - ook als dat indirect wordt gezegd, bijvoorbeeld \"ik zie dat " +
        "niet op de UI\" of \"kun je dat er ook bij zetten\". " + WoordUitleg + ": de gebruiker wil weten wat de " +
        "huidige code doet, hoe iets werkt, waar iets staat, of vraagt om uitleg. Geen uitleg, geen leestekens, " +
        "alleen dat ene woord.";

    /// <summary>
    /// De controle voor een verzoek om iets te WIJZIGEN of toe te voegen. De
    /// gewone controle (ControleSysteemBericht) eist dat elk fragment
    /// letterlijk in de bestanden staat; nieuwe code staat daar per
    /// definitie nog niet in, en zou dus altijd worden afgekeurd.
    /// </summary>
    private const string ControleWijzigingSysteemBericht =
        "Je bent een onafhankelijke controleur binnen AI Studio. De gebruiker vroeg om een WIJZIGING of " +
        "toevoeging aan de projectcode, en kreeg een antwoord met voorgestelde of nieuwe code. Je krijgt de vraag, " +
        "dat antwoord en dezelfde bestanden die het antwoord kreeg. Nieuwe code hoeft NIET letterlijk in de " +
        "bestanden te staan - die is nieuw. Controleer wel: (1) alles wat het antwoord van BESTAANDE code gebruikt " +
        "of aanroept (klassen, methoden, velden, knoppen en andere elementen, bestandsnamen) bestaat echt in de " +
        "bijgevoegde bestanden, met die naam en die parameters; (2) elk fragment dat als HUIDIGE code wordt " +
        "aangehaald staat letterlijk in een bijgevoegd bestand; (3) de voorgestelde wijziging past bij de " +
        "bestaande code en compileert waarschijnlijk - let op ontbrekende methoden of verwijzingen, en op " +
        "bestanden die samen moeten veranderen, zoals een XAML-bestand met zijn bijbehorende code-behind; " +
        "(4) het antwoord beantwoordt de vraag volledig. Klopt alles, antwoord dan UITSLUITEND met het woord " +
        "\"Klopt\". Klopt er iets niet of ontbreekt er iets, beantwoord dan de oorspronkelijke vraag zelf " +
        "opnieuw, volledig en gecorrigeerd - geen foutenlijst en geen commentaar op het vorige antwoord.";

    /// <summary>Alleen een van de twee toegestane woorden telt (leestekens en hoofdletters daargelaten); alles anders is null.</summary>
    private static Vraagsoort? LeesVraagsoort(string antwoord)
    {
        var woord = antwoord.Trim().Trim('.', '"', '\'', '`', '*', '!', ':', ' ');

        if (string.Equals(woord, WoordWijziging, StringComparison.OrdinalIgnoreCase))
        {
            return Vraagsoort.Wijziging;
        }

        return string.Equals(woord, WoordUitleg, StringComparison.OrdinalIgnoreCase)
            ? Vraagsoort.BestaandeCode
            : null;
    }

    /// <summary>
    /// Herkent een woord dat eindigt op een bekende broncode-extensie - dezelfde
    /// soort bestanden als Analyse.Projectbestanden leest. De extensiegroep staat
    /// tussen "(?:...)+" zodat een dubbele extensie zoals ".xaml.cs" (een WPF-
    /// codebehind-bestand) in zijn geheel wordt herkend, niet alleen tot en met
    /// ".xaml" - anders klopt de naam nooit met de echt verzonden bestandsnaam en
    /// waarschuwt HaalGeciteerdeBestandsnamen ten onrechte.
    /// </summary>
    private static readonly Regex BestandsnaamPatroon = new(
        @"\b[\w-]+(?:\.(?:cs|xaml|xml|json|md|csproj|slnx?|razor|cshtml|html?|css|js|ts|sql|py|ps1))+\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Haalt bestandsnaam-achtige woorden uit het antwoord (Iets.cs,
    /// iets.xaml, ...) - een lichte heuristiek, geen ontleding van de zin
    /// eromheen: een woord dat toevallig op een bekende extensie eindigt
    /// telt al mee, ook als het geen echte verwijzing blijkt te zijn.
    /// Bewust: liever een keer onterecht waarschuwen dan een onterechte
    /// bewering ongemerkt laten staan (zie VraagAsync, dat dit naast de
    /// echt verzonden bronnen legt).
    /// </summary>
    public static IReadOnlyList<string> HaalGeciteerdeBestandsnamen(string antwoord) =>
        BestandsnaamPatroon.Matches(antwoord)
            .Select(match => match.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// De bestanden die de vraag zelf noemt: de bestandsnaam (met of zonder
    /// extensie) als heel woord in de vraag - "wat zit er in Rekenhulp" vindt
    /// Rekenhulp.cs, en "MainWindow" zowel .xaml als .xaml.cs. Een
    /// klassennaam is meestal ook de bestandsnaam, dus dat dekt het gros.
    /// Project- en solutionbestanden tellen alleen als de volledige naam er
    /// staat: "TestApp" in een vraag betekent zelden TestApp.csproj.
    /// Namen korter dan vier tekens worden overgeslagen - te veel toevallige treffers.
    /// </summary>
    public static List<string> BepaalGenoemdeBestanden(string projectPad, string vraag)
    {
        if (string.IsNullOrWhiteSpace(projectPad))
        {
            return [];
        }

        var gevonden = new List<string>();

        foreach (var pad in Projectbestanden.Paden(projectPad))
        {
            var naam = Path.GetFileName(pad);
            var punt = naam.IndexOf('.');
            var stam = punt > 0 ? naam[..punt] : naam;
            var alleenVolledigeNaam = Path.GetExtension(naam) is ".csproj" or ".sln" or ".slnx";
            var zoekwoord = alleenVolledigeNaam ? naam : stam;

            if (zoekwoord.Length < 4)
            {
                continue;
            }

            var patroon = $@"(?<![\p{{L}}\p{{N}}_]){System.Text.RegularExpressions.Regex.Escape(zoekwoord)}(?![\p{{L}}\p{{N}}_])";

            if (System.Text.RegularExpressions.Regex.IsMatch(vraag, patroon, System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                gevonden.Add(pad);
            }
        }

        return gevonden.Take(MaxContextbestanden).ToList();
    }
}
