using Jabasoft.Brug.App.Diensten;
using Jabasoft.Brug.App.Modules.AiStudio.Analyse;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>
/// Het codevoorstel bij het projectgesprek: welke bestanden het antwoord besloeg, per bestand de volledige nieuwe
/// inhoud van het codemodel, en dan een proefbouw in een tijdelijke kopie met hoogstens twee herstelrondes. De echte
/// bestanden worden hier nooit aangeraakt; toepassen gebeurt op het scherm Codevoorstel. Overgenomen uit de oude
/// Projectassistent.
/// </summary>
public sealed partial class Projectgesprek
{
    /// <summary>Hoe vaak het codemodel een voorstel mag proberen te herstellen voordat het toch getoond wordt, met de fouten erbij.</summary>
    private const int MaxHerstelrondes = 2;

    private const string VoorstelSysteemBericht =
        "Je bent de Projectassistent binnen AI Studio. De gebruiker heeft in het gesprek hierboven een " +
        "wijziging besproken voor een bestand uit een .NET-oplossing - dat kan een bestaand bestand zijn dat " +
        "herschreven moet worden, of een nieuw bestand dat nog aangemaakt moet worden (dat staat er dan " +
        "expliciet bij). Behoud ALLE bestaande code, velden en x:Name's/Click-handlers die niets met de besproken " +
        "wijziging te maken hebben - alleen de besproken wijziging zelf mag het bestand veranderen, de rest van het " +
        "bestand blijft ongewijzigd staan. Geef de VOLLEDIGE inhoud terug - geen diff, geen samenvatting, geen " +
        "uitleg erbuiten. Antwoord uitsluitend in het gevraagde formaat.";

    private const string HerstelSysteemBericht =
        "Je bent de Projectassistent binnen AI Studio. Je krijgt een bestand uit een .NET-oplossing dat zojuist " +
        "herschreven is, samen met de compilerfouten die de bouw van het project daarna gaf. Herstel UITSLUITEND die " +
        "fouten. De bedoelde wijziging in het bestand blijft staan, en alle overige code, velden en x:Name's/Click-handlers " +
        "blijven ongewijzigd. Lees elke foutcode en regelnummer zorgvuldig en los de oorzaak op, niet alleen het symptoom. " +
        "Geef de VOLLEDIGE inhoud terug - geen diff, geen samenvatting, geen uitleg erbuiten. Antwoord uitsluitend in het " +
        "gevraagde formaat.";

    /// <summary>
    /// De bestanden waar een codevoorstel over zou gaan. Eerst wat het laatste antwoord bij naam noemt en ook als
    /// context meeging; noemt het een bestand dat niet meeging maar wel bestaat, dan dat ook; noemt het een bestand
    /// dat nog niet bestaat, dan als nieuw bestand (direct in de projectmap). Bij een .xaml hoort de .xaml.cs erbij.
    /// Noemt het antwoord geen enkel bestand, dan alle bestanden die als context meegingen; is er geen antwoord of
    /// context, dan wat de laatste vraag noemt.
    /// </summary>
    public IReadOnlyList<Bron> BepaalDoelwitten(string projectPad)
    {
        var projectRoot = Path.GetDirectoryName(projectPad) ?? projectPad;
        if (LaatsteAntwoord.Length == 0)
        {
            return DoelwittenUitVraag(projectPad, projectRoot);
        }

        var genoemd = HaalGeciteerdeBestandsnamen(LaatsteAntwoord);
        var geciteerd = _bronnen
            .Where(bron => genoemd.Contains(Path.GetFileName(bron.Pad), StringComparer.OrdinalIgnoreCase))
            .DistinctBy(bron => bron.Pad, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var naam in genoemd.Where(naam => !_bronnen.Any(bron => string.Equals(Path.GetFileName(bron.Pad), naam, StringComparison.OrdinalIgnoreCase))))
        {
            if (Projectbestanden.Vind(projectPad, naam) is { } volledigPad)
            {
                if (!geciteerd.Any(bron => string.Equals(bron.VolledigPad, volledigPad, StringComparison.OrdinalIgnoreCase)))
                {
                    geciteerd.Add(new Bron(Relatief(projectRoot, volledigPad), volledigPad, 100));
                }
            }
            else if (NieuwBestandsPad(projectRoot, naam) is { } nieuwPad
                     && !geciteerd.Any(bron => string.Equals(bron.VolledigPad, nieuwPad, StringComparison.OrdinalIgnoreCase)))
            {
                geciteerd.Add(new Bron(Relatief(projectRoot, nieuwPad), nieuwPad, 100, IsNieuw: true));
            }
        }

        // Code-behind hoort praktisch altijd bij zijn .xaml, ook als het antwoord de .xaml.cs niet letterlijk noemt.
        foreach (var doelwit in geciteerd.Where(d => d.VolledigPad.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            var codeBehind = doelwit.VolledigPad + ".cs";
            if (File.Exists(codeBehind) && !geciteerd.Any(bron => string.Equals(bron.VolledigPad, codeBehind, StringComparison.OrdinalIgnoreCase)))
            {
                geciteerd.Add(new Bron(Relatief(projectRoot, codeBehind), codeBehind, 100));
            }
        }

        if (geciteerd.Count > 0)
        {
            return geciteerd;
        }

        var bronnen = _bronnen.DistinctBy(bron => bron.Pad, StringComparer.OrdinalIgnoreCase).ToList();
        return bronnen.Count > 0 ? bronnen : DoelwittenUitVraag(projectPad, projectRoot);
    }

    private List<Bron> DoelwittenUitVraag(string projectPad, string projectRoot)
    {
        var laatsteVraag = _verloop.LastOrDefault(bericht => bericht.Role == "user")?.Content ?? "";
        return BepaalGenoemdeBestanden(projectPad, laatsteVraag)
            .Select(pad => new Bron(Relatief(projectRoot, pad), pad, 100))
            .ToList();
    }

    /// <summary>Waar een genoemd bestand dat nog niet bestaat zou komen: direct in de projectmap, en nooit erbuiten.</summary>
    private static string? NieuwBestandsPad(string projectRoot, string naam)
    {
        var root = Path.GetFullPath(projectRoot);
        var kandidaat = Path.GetFullPath(Path.Combine(root, naam));
        return kandidaat.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? kandidaat : null;
    }

    /// <summary>
    /// Maakt de voorstellen voor de gekozen bestanden, na elkaar (één vraag tegelijk naar de broker), en proefbouwt
    /// ze. Een .xaml.cs krijgt het net voorgestelde .xaml als naslag mee. Null met een reden als er geen enkel
    /// bruikbaar voorstel uit kwam; een bestand dat mislukt wordt overgeslagen en staat in de meldingen.
    /// </summary>
    public async Task<(Bouwbaarheid? Uitslag, long Tokens, string? Fout)> MaakVoorstelAsync(
        string projectPad, IReadOnlyList<Bron> doelwitten, Action<string> meld, CancellationToken stop = default)
    {
        var (keuze, kiesFout) = await Modelvraag.KiesAsync("codeModel");
        if (keuze is null)
        {
            return (null, 0, kiesFout);
        }

        var voorstellen = new List<Codevoorstelbestand>();
        var mislukt = new List<string>();
        long tokens = 0;
        foreach (var doelwit in doelwitten)
        {
            stop.ThrowIfCancellationRequested();
            var partner = Proefbouw.Partner(doelwit.VolledigPad);
            var gerelateerd = partner is null
                ? null
                : voorstellen.FirstOrDefault(v => string.Equals(v.VolledigPad, partner, StringComparison.OrdinalIgnoreCase));
            var (voorstel, voorstelTokens, fout) = await VoorstelVoorAsync(keuze, doelwit, gerelateerd, meld, stop);
            tokens += voorstelTokens;
            if (voorstel is null)
            {
                mislukt.Add($"{doelwit.Pad}: {fout}");
                continue;
            }

            voorstellen.Add(voorstel);
        }

        if (voorstellen.Count == 0)
        {
            return (null, tokens, string.Join("\n", mislukt));
        }

        var (uitslag, herstelTokens) = await MaakBouwbaarAsync(projectPad, voorstellen, null, meld, stop);
        foreach (var regel in mislukt)
        {
            meld($"Geen voorstel voor {regel}");
        }

        return (uitslag, tokens + herstelTokens, mislukt.Count == 0 ? null : string.Join("\n", mislukt));
    }

    private async Task<(Codevoorstelbestand? Voorstel, long Tokens, string? Fout)> VoorstelVoorAsync(
        Modelvraag.Keuze keuze, Bron bron, Codevoorstelbestand? gerelateerd, Action<string> meld, CancellationToken stop)
    {
        // Een nieuw bestand dat intussen tóch bestaat behandelen we als bestaand: veiliger dan doen alsof het leeg is.
        var isNieuw = bron.IsNieuw && !File.Exists(bron.VolledigPad);
        string huidig;
        try
        {
            huidig = isNieuw ? "" : await File.ReadAllTextAsync(bron.VolledigPad, stop);
        }
        catch (Exception fout) when (fout is IOException or UnauthorizedAccessException)
        {
            return (null, 0, $"kon niet gelezen worden ({fout.Message})");
        }

        var berichten = new List<Modelvraag.Bericht> { new("system", VoorstelSysteemBericht) };
        berichten.AddRange(_verloop);
        if (gerelateerd is not null)
        {
            berichten.Add(new Modelvraag.Bericht("user",
                $"Bijbehorend bestand {gerelateerd.RelatiefPad} is zojuist in dezelfde ronde voorgesteld met " +
                "deze NIEUWE inhoud - gebruik die als naslag voor welke namen (x:Name) en Click-handlers moeten " +
                $"kloppen, niet de oude versie op schijf:\n```\n{gerelateerd.NieuweInhoud}\n```"));
        }

        berichten.Add(new Modelvraag.Bericht("user", isNieuw
            ? $"Bestand: {bron.Pad}\n(Dit bestand bestaat nog niet in het project.)\n\n" +
              "Maak dit nieuwe bestand aan met de hierboven besproken inhoud. Antwoord UITSLUITEND in dit formaat:\n" +
              $"***BESTAND: {bron.Pad}***\n```\n<volledige inhoud>\n```"
            : $"Bestand: {bron.Pad}\n```\n{huidig}\n```\n\n" +
              "Herschrijf dit bestand met de hierboven besproken wijziging. Antwoord UITSLUITEND in dit formaat:\n" +
              $"***BESTAND: {bron.Pad}***\n```\n<volledige nieuwe inhoud>\n```"));

        meld($"{keuze.Model} schrijft het voorstel voor {bron.Pad}…");
        var uitkomst = await Modelvraag.VraagAsync(keuze, berichten, Applicatie, $"Codevoorstel — {bron.Pad}", stop: stop);
        if (uitkomst.Antwoord is null)
        {
            return (null, uitkomst.Tokens, uitkomst.Fout);
        }

        if (Codevoorstel.Probeer(uitkomst.Antwoord, bron.Pad) is not { } voorstel)
        {
            App.AppLog.Schrijf("aistudio", $"Codevoorstel {bron.Pad}: antwoord van {keuze.Model} niet leesbaar ({uitkomst.Antwoord.Length} tekens)");
            return (null, uitkomst.Tokens, "het antwoord had niet de afgesproken vorm");
        }

        var oud = TelRegels(huidig);
        var nieuw = TelRegels(voorstel.NieuweInhoud);
        App.AppLog.Schrijf("aistudio", $"Codevoorstel {bron.Pad}: {nieuw} regels (was {oud}), {uitkomst.Tokens} tokens"
                                      + (oud >= 5 && nieuw < oud * 0.7 ? " - let op: fors korter dan het origineel" : ""));
        return (new Codevoorstelbestand(bron.Pad, bron.VolledigPad, huidig, voorstel.NieuweInhoud, isNieuw), uitkomst.Tokens, null);
    }

    /// <summary>
    /// Proefbouwt de voorstellen (in een tijdelijke kopie, zie Proefbouw) en laat het codemodel de bouwfouten
    /// herstellen, hoogstens <see cref="MaxHerstelrondes"/> keer. Geeft altijd de laatste versie terug, ook als die
    /// nog steeds niet bouwt: de fouten staan er dan bij. Met <paramref name="bekendeFouten"/> (een mislukte
    /// controlebouw na toepassen) begint het meteen met herstellen.
    /// </summary>
    public async Task<(Bouwbaarheid Uitslag, long Tokens)> MaakBouwbaarAsync(
        string projectPad, IReadOnlyList<Codevoorstelbestand> voorstellen, string? bekendeFouten, Action<string> meld, CancellationToken stop = default)
    {
        var huidig = voorstellen.ToList();
        var fouten = bekendeFouten is null ? null : Proefbouw.Foutregels(bekendeFouten);
        long tokens = 0;

        if (string.IsNullOrEmpty(fouten))
        {
            meld("Proefbouw in een tijdelijke kopie…");
            var eerste = await Proefbouw.BouwAsync(projectPad, huidig);
            App.AppLog.Schrijf("aistudio", $"Codevoorstel: proefbouw {eerste.Type}");
            if (eerste.Type != BouwUitslagType.Mislukt)
            {
                return (new Bouwbaarheid(huidig, eerste.Type, eerste.Type == BouwUitslagType.NietUitgevoerd ? eerste.Uitvoer : "", 0), tokens);
            }

            fouten = Proefbouw.Foutregels(eerste.Uitvoer);
            if (string.IsNullOrEmpty(fouten))
            {
                // Mislukt zonder herkenbare compilerfout (restore, SDK): daar kan het codemodel niets aan doen.
                return (new Bouwbaarheid(huidig, BouwUitslagType.Mislukt, eerste.Uitvoer, 0), tokens);
            }
        }

        var (keuze, _) = await Modelvraag.KiesAsync("codeModel");
        if (keuze is null)
        {
            return (new Bouwbaarheid(huidig, BouwUitslagType.Mislukt, fouten, 0), tokens);
        }

        for (var ronde = 1; ronde <= MaxHerstelrondes; ronde++)
        {
            if (stop.IsCancellationRequested)
            {
                return (new Bouwbaarheid(huidig, BouwUitslagType.Mislukt, fouten, ronde - 1), tokens);
            }

            meld($"Herstelronde {ronde} van {MaxHerstelrondes}: {Proefbouw.Fouten(fouten).Count} fout(en)…");
            var (hersteld, rondeTokens) = await HerstelAsync(keuze, huidig, fouten, ronde, meld, stop);
            tokens += rondeTokens;
            if (hersteld is null)
            {
                return (new Bouwbaarheid(huidig, BouwUitslagType.Mislukt, fouten, ronde - 1), tokens);
            }

            huidig = hersteld;
            meld($"Proefbouw na herstelronde {ronde}…");
            var uitslag = await Proefbouw.BouwAsync(projectPad, huidig);
            App.AppLog.Schrijf("aistudio", $"Codevoorstel: proefbouw na herstelronde {ronde}: {uitslag.Type}");
            if (uitslag.Type != BouwUitslagType.Mislukt)
            {
                return (new Bouwbaarheid(huidig, uitslag.Type, "", ronde), tokens);
            }

            var nieuweFouten = Proefbouw.Foutregels(uitslag.Uitvoer);
            if (string.IsNullOrEmpty(nieuweFouten))
            {
                return (new Bouwbaarheid(huidig, BouwUitslagType.Mislukt, uitslag.Uitvoer, ronde), tokens);
            }

            fouten = nieuweFouten;
        }

        return (new Bouwbaarheid(huidig, BouwUitslagType.Mislukt, fouten, MaxHerstelrondes), tokens);
    }

    /// <summary>
    /// Welke fouten bij welk voorgesteld bestand horen: eerst op het bestand zelf, anders op zijn partner (een
    /// ontbrekende Click-handler is een fout in X.xaml, de oplossing zit in X.xaml.cs). De rest is "elders".
    /// </summary>
    private static (Dictionary<Codevoorstelbestand, List<Bouwfout>> PerBestand, List<Bouwfout> Elders) VerdeelFouten(
        IReadOnlyList<Codevoorstelbestand> voorstellen, IReadOnlyList<Bouwfout> fouten)
    {
        var perBestand = voorstellen.ToDictionary<Codevoorstelbestand, Codevoorstelbestand, List<Bouwfout>>(
            voorstel => voorstel, _ => [], ReferenceEqualityComparer.Instance);
        var elders = new List<Bouwfout>();
        foreach (var fout in fouten)
        {
            var doel = voorstellen.FirstOrDefault(voorstel => Proefbouw.Over(fout, voorstel.VolledigPad))
                       ?? voorstellen.FirstOrDefault(voorstel => Proefbouw.Partner(voorstel.VolledigPad) is { } partner && Proefbouw.Over(fout, partner));
            if (doel is null)
            {
                elders.Add(fout);
            }
            else
            {
                perBestand[doel].Add(fout);
            }
        }

        return (perBestand, elders);
    }

    /// <summary>
    /// Eén herstelronde: elk bestand met fouten gaat met die fouten en het origineel van vóór de wijziging terug naar
    /// het codemodel (een klein model laat bij herschrijven vaak code weg; met het origineel hoeft het die niet te
    /// raden). Hoort geen enkele fout bij een voorgesteld bestand, dan krijgt elk bestand ze allemaal.
    /// </summary>
    private static async Task<(List<Codevoorstelbestand>? Hersteld, long Tokens)> HerstelAsync(
        Modelvraag.Keuze keuze, List<Codevoorstelbestand> voorstellen, string fouten, int ronde, Action<string> meld, CancellationToken stop)
    {
        var alleFouten = Proefbouw.Fouten(fouten);
        var (perBestand, elders) = VerdeelFouten(voorstellen, alleFouten);
        var geenEnkeleRaak = perBestand.Values.All(lijst => lijst.Count == 0);
        long tokens = 0;
        var resultaat = new List<Codevoorstelbestand>();

        foreach (var voorstel in voorstellen)
        {
            var eigenFouten = geenEnkeleRaak
                ? alleFouten.Select(fout => fout.Volledig).ToList()
                : perBestand[voorstel].Select(fout => fout.Volledig).ToList();
            if (eigenFouten.Count == 0)
            {
                resultaat.Add(voorstel);
                continue;
            }

            var berichten = new List<Modelvraag.Bericht> { new("system", HerstelSysteemBericht) };
            foreach (var ander in voorstellen.Where(ander => ander != voorstel))
            {
                berichten.Add(new Modelvraag.Bericht("user",
                    $"Ter naslag, bijbehorend bestand {ander.RelatiefPad} uit hetzelfde voorstel (NIET herschrijven):\n```\n{ander.NieuweInhoud}\n```"));
            }

            if (!voorstel.IsNieuw && !string.IsNullOrWhiteSpace(voorstel.OudeInhoud))
            {
                berichten.Add(new Modelvraag.Bericht("user",
                    $"Zo zag {voorstel.RelatiefPad} eruit VÓÓR de wijziging (het origineel, dat wel bouwde):\n```\n{voorstel.OudeInhoud}\n```\n\n" +
                    "Code die in dit origineel stond en in de nieuwe versie ontbreekt, terwijl de fouten erom vragen " +
                    "(bijvoorbeeld een methode of Click-handler die elders nog gebruikt wordt), zet je terug precies zoals " +
                    "die in het origineel stond."));
            }

            var eldersTekst = !geenEnkeleRaak && elders.Count > 0
                ? $"\n\nTer informatie, fouten elders in het project (niet in dit bestand, maar mogelijk door deze wijziging):\n{string.Join("\n", elders.Select(fout => fout.Volledig))}"
                : "";
            berichten.Add(new Modelvraag.Bericht("user",
                $"De NIEUWE versie van {voorstel.RelatiefPad}, met de bedoelde wijziging:\n```\n{voorstel.NieuweInhoud}\n```\n\n" +
                $"De bouw gaf deze fouten:\n{string.Join("\n", eigenFouten)}{eldersTekst}\n\n" +
                "Herstel deze fouten in de nieuwe versie. Antwoord UITSLUITEND in dit formaat:\n" +
                $"***BESTAND: {voorstel.RelatiefPad}***\n```\n<volledige herstelde inhoud>\n```"));

            meld($"{keuze.Model} herstelt {voorstel.RelatiefPad} (ronde {ronde})…");
            var uitkomst = await Modelvraag.VraagAsync(keuze, berichten, Applicatie, $"Codevoorstel herstel — {voorstel.RelatiefPad}", stop: stop);
            tokens += uitkomst.Tokens;
            if (uitkomst.Antwoord is null || Codevoorstel.Probeer(uitkomst.Antwoord, voorstel.RelatiefPad) is not { } hersteld)
            {
                App.AppLog.Schrijf("aistudio", $"Codevoorstel: herstelronde {ronde} voor {voorstel.RelatiefPad} mislukt - {uitkomst.Fout ?? "antwoord niet leesbaar"}");
                return (null, tokens);
            }

            resultaat.Add(voorstel with { NieuweInhoud = hersteld.NieuweInhoud });
        }

        return (resultaat, tokens);
    }

    private static int TelRegels(string tekst) => string.IsNullOrEmpty(tekst) ? 0 : tekst.Split('\n').Length;
}
