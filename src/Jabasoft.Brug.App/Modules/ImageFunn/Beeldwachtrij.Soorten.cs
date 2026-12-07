using System.Text.Json;
using Jabasoft.Brug.App.Diensten;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>Wat de wachtrij per soort opdracht doet: een beeld, een video (beide fasen) en een film.</summary>
public static partial class Beeldwachtrij
{
    // ---------------------------------------------------------------- beeld

    private static async Task BeeldAsync(WachtrijOpdracht opdracht, WachtrijTaak taak)
    {
        var jobId = await Beeldservice.StartAsync(new BeeldOpdracht
        {
            Beeldmodel = taak.Model,
            Prompt = opdracht.Prompt,
            Negatief = opdracht.Negatief,
            Breedte = opdracht.Breedte,
            Hoogte = opdracht.Hoogte,
            Seed = opdracht.Seed,
        }, Melding(taak), _stop!.Token);
        taak.JobId = _huidigJob = jobId;
        App.AppLog.Schrijf("imagefunn", $"Wachtrij: beeld maken ({taak.Model})");

        var stand = await VolgJobAsync(taak, jobId);
        Rond(taak, stand.Bestand ?? throw new WachtrijTaakMislukt("De beeldservice gaf geen beeld terug."), $"seed {stand.Seed}");
    }

    // ---------------------------------------------------------------- video

    /// <summary>
    /// Een video in beide fasen achter elkaar (voorvertoning, dan afmaken met de tussenstand daarvan), zoals "Meteen
    /// helemaal" bij Beeld naar video. Bij Tekst naar video (geen bronbeeld) tekent de beeldservice eerst een beginbeeld
    /// bij de prompt. Het resultaat komt als gewone opdracht in de uitvoermap, dus in "Eerder gemaakt" van het videoscherm.
    /// </summary>
    private static async Task VideoAsync(WachtrijOpdracht opdracht, WachtrijTaak taak)
    {
        var metBegin = string.IsNullOrEmpty(opdracht.Bron);
        var bron = opdracht.Bron;
        double van = 0;
        if (metBegin)
        {
            // Zoals Tekst naar video: rond 1 megapixel in de verhouding van de video.
            var schaal = Math.Sqrt(1024.0 * 1024 / (opdracht.Breedte * opdracht.Hoogte));
            var jobId = await Beeldservice.StartAsync(new BeeldOpdracht
            {
                Soort = "beeld",
                Prompt = opdracht.Prompt,
                Breedte = (int)Math.Round(opdracht.Breedte * schaal / 64) * 64,
                Hoogte = (int)Math.Round(opdracht.Hoogte * schaal / 64) * 64,
            }, Melding(taak, "Beginbeeld: "), _stop!.Token);
            taak.JobId = _huidigJob = jobId;
            var stand = await VolgJobAsync(taak, jobId, "Beginbeeld: ", 0, 0.1);
            _huidigJob = null;
            bron = stand.Bestand ?? throw new WachtrijTaakMislukt("De beeldservice gaf geen beginbeeld terug.");
            van = 0.1;
        }
        else if (!File.Exists(bron))
        {
            throw new WachtrijTaakMislukt($"Het beeld {Path.GetFileName(bron)} bestaat niet meer.");
        }

        var onderdeel = metBegin ? "Tekst naar video (wachtrij" : "Beeld naar video (wachtrij";
        var werkstroom = VideoScherm.Werkstroom(taak.Model);
        App.AppLog.Schrijf("imagefunn", $"Wachtrij: video ({taak.Model} {opdracht.Kwaliteit}, {opdracht.Seconden} s, {opdracht.Breedte}x{opdracht.Hoogte})");

        var invoer = VideoScherm.Invoer(opdracht.Prompt, bron!, opdracht.Breedte, opdracht.Hoogte, opdracht.Seconden, opdracht.Seed, opdracht.Kwaliteit, opdracht.Negatief);
        var midden = van + ((1 - van) * 0.4);
        var fase1 = await ComfyAsync(taak, werkstroom + "_fase1", invoer, onderdeel + ", voorvertoning)", "Voorvertoning: ", van, midden);
        var latent = fase1.Bestanden.FirstOrDefault(b => b.EndsWith(".latent", StringComparison.OrdinalIgnoreCase));
        if (latent is null || !fase1.Bestanden.Any(b => b.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)))
        {
            throw new WachtrijTaakMislukt("Mislukt: ComfyUI gaf geen voorvertoning of tussenstand terug.");
        }

        ControleerStop();
        invoer = VideoScherm.Invoer(opdracht.Prompt, bron!, opdracht.Breedte, opdracht.Hoogte, opdracht.Seconden, opdracht.Seed, opdracht.Kwaliteit, opdracht.Negatief);
        invoer["latent"] = latent;
        invoer["tussenbeelden"] = opdracht.Tussenbeelden;
        var fase2 = await ComfyAsync(taak, werkstroom + "_fase2", invoer, onderdeel + ", afmaken)", "Afmaken: ", midden, 1);
        if (fase2.Bestanden.FirstOrDefault(b => b.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) is not { } mp4)
        {
            throw new WachtrijTaakMislukt("Mislukt: ComfyUI gaf geen video terug.");
        }

        // Bij Tekst naar video zonder bronbeeld in de galerij, anders staat hij bij Beeld naar video.
        var maal = opdracht.Tussenbeelden;
        var resultaat = VideoScherm.ZetInGalerij(mp4, opdracht.Prompt, metBegin ? null : bron, opdracht.Breedte, opdracht.Hoogte,
            (opdracht.Seconden * VideoScherm.Fps / 4 * 4 * maal) + 1, opdracht.Seed, opdracht.Kwaliteit, taak.Model);
        Rond(taak, resultaat.Bestand!, $"seed {opdracht.Seed}");
    }

    // ---------------------------------------------------------------- film

    /// <summary>
    /// Een hele film, helemaal: eerst de cast-beelden die nog ontbreken (of opnieuw moeten), dan de film zelf, waarbij de
    /// beeldservice sleutelbeelden, scènes en samenvoegen doet en al gemaakte scènes hergebruikt. Zo is niets vooraf nodig.
    /// De scènes in Film maken tonen de stand niet; de film staat na afloop bij "Eerder gemaakte films".
    /// </summary>
    private static async Task FilmAsync(WachtrijOpdracht opdracht, WachtrijTaak taak)
    {
        var film = JsonSerializer.Deserialize<BeeldOpdracht>(opdracht.FilmJson ?? "")
                   ?? throw new WachtrijTaakMislukt("De filmopdracht is onleesbaar.");

        var vanaf = 0.0;
        var nodig = film.Cast.Where(c => c.Opnieuw || c.Referentie is not { } p || !File.Exists(p)).ToList();
        if (nodig.Count > 0)
        {
            await CastAsync(taak, film, nodig);
            vanaf = CastDeel;
        }

        ZetCastVerwijzingen(film);
        film.Cast = [];
        ControleerStop();

        var jobId = await Beeldservice.StartAsync(film, Melding(taak), _stop!.Token);
        taak.JobId = _huidigJob = jobId;
        App.AppLog.Schrijf("imagefunn", $"Wachtrij: film maken ({opdracht.Scenes} scènes)");

        var stand = await VolgJobAsync(taak, jobId, "", vanaf, 1);
        Rond(taak, stand.Bestand ?? throw new WachtrijTaakMislukt("De beeldservice gaf geen film terug."), $"{opdracht.Scenes} scènes");
    }

    /// <summary>Hoeveel van de voortgangsbalk de cast-beelden van een film mogen beslaan (de rest is de film zelf).</summary>
    private const double CastDeel = 0.15;

    /// <summary>
    /// Maakt de referentiebeelden die nog ontbreken en zet ze in <paramref name="film"/>. Scènes met zo'n speler, plek of
    /// voorwerp krijgen een nieuw sleutelbeeld, want het oude hoort bij het oude voorbeeld.
    /// </summary>
    private static async Task CastAsync(WachtrijTaak taak, BeeldOpdracht film, List<CastItem> nodig)
    {
        if (nodig.FirstOrDefault(c => string.IsNullOrWhiteSpace(c.Beeld)) is { } zonder)
        {
            throw new WachtrijTaakMislukt($"'{zonder.Naam}' heeft geen omschrijving voor het beeldmodel.");
        }

        // Een kopie van de filmopdracht met alleen de cast, zoals Film maken die naar de service stuurt.
        var castOpdracht = JsonSerializer.Deserialize<BeeldOpdracht>(JsonSerializer.Serialize(film))!;
        castOpdracht.Soort = "cast";
        castOpdracht.Seed = Random.Shared.Next();
        castOpdracht.Scenes = [];

        ControleerStop();
        var jobId = await Beeldservice.StartAsync(castOpdracht, Melding(taak, "Cast: "), _stop!.Token);
        taak.JobId = _huidigJob = jobId;
        App.AppLog.Schrijf("imagefunn", $"Wachtrij: {nodig.Count} cast-beelden maken");

        var stand = await VolgJobAsync(taak, jobId, "Cast: ", 0, CastDeel);
        if (stand.Cast.Count != film.Cast.Count)
        {
            throw new WachtrijTaakMislukt("De beeldservice gaf de cast niet terug.");
        }

        for (var i = 0; i < film.Cast.Count; i++)
        {
            film.Cast[i].Referentie = stand.Cast[i].Referentie;
        }

        foreach (var item in nodig)
        {
            item.Opnieuw = false;
            foreach (var scene in film.Scenes.Where(s => s.Plek == item.Naam || s.Spelers.Contains(item.Naam) || s.Voorwerpen.Contains(item.Naam)))
            {
                scene.Bestand = null;
                scene.Status = "wachtend";
                scene.Sleutel = null;
            }
        }

        _huidigJob = null;
    }

    /// <summary>Zet bij elke scène de referentiebeelden van zijn spelers, plek en voorwerp, zoals Film maken dat doet.</summary>
    private static void ZetCastVerwijzingen(BeeldOpdracht film)
    {
        if (film.Cast.Count == 0)
        {
            return;
        }

        string? Pad(string soort, string? naam) =>
            film.Cast.FirstOrDefault(c => c.Soort == soort && c.Naam == naam)?.Referentie is { } p && File.Exists(p) ? p : null;

        foreach (var scene in film.Scenes)
        {
            scene.SpelerRefs = [.. scene.Spelers.Select(n => Pad("speler", n)).OfType<string>()];
            scene.PlekRef = Pad("plek", scene.Plek);
            scene.VoorwerpRef = scene.Voorwerpen.Select(n => Pad("voorwerp", n)).FirstOrDefault(p => p is not null);
        }
    }

    // ---------------------------------------------------------------- beschrijving (Beeld naar tekst)

    /// <summary>
    /// Een beeld laten lezen door het beeldmodel van de broker, met dezelfde instructies als Beeld naar tekst. Het
    /// resultaat staat bij de taak en is op de wachtrijpagina te lezen en te kopiëren.
    /// </summary>
    private static async Task TekstAsync(WachtrijOpdracht opdracht, WachtrijTaak taak)
    {
        if (opdracht.Bron is not { } bron || !File.Exists(bron))
        {
            throw new WachtrijTaakMislukt("Het beeld bestaat niet meer.");
        }

        taak.Melding = "Videogeheugen vrijmaken…";
        Getik?.Invoke();
        var vrij = await Beeldservice.MaakVideogeheugenVrijAsync();
        taak.Melding = "Het model bekijkt het beeld…";
        Getik?.Invoke();

        var vraag = string.IsNullOrWhiteSpace(opdracht.Wens)
            ? "Voer de opdracht uit op deze afbeelding."
            : $"Voer de opdracht uit op deze afbeelding. Extra wens van de gebruiker: {opdracht.Wens.Trim()}";
        var base64 = Convert.ToBase64String(await File.ReadAllBytesAsync(bron));
        App.AppLog.Schrijf("imagefunn", $"Wachtrij: beeld lezen ({opdracht.Doel})");

        var (tekst, fout, model) = await Taalvraag.VraagAsync(
            "beeldModel",
            [
                new("system", BeeldNaarTekst.Instructie(opdracht.Doel) + (opdracht.Doel == "prompt" ? "" : " Antwoord in het Nederlands.")),
                new("user", vraag, [base64]),
            ],
            $"Beeld naar tekst ({BeeldNaarTekst.DoelNaam(opdracht.Doel)}, wachtrij)",
            temperatuur: opdracht.Doel == "ocr" ? 0.0 : 0.3,
            limiet: TimeSpan.FromMinutes(10),
            stop: _stop!.Token);

        if (tekst is null)
        {
            throw new WachtrijTaakMislukt($"Mislukt: {fout}" + (vrij ? "" : " Er liep nog een beeld- of video-opdracht."));
        }

        taak.Tekst = tekst;
        Rond(taak, bron, $"gelezen door {model}");
    }

    // ---------------------------------------------------------------- prompt

    /// <summary>
    /// Een omschrijving door het taalmodel laten omschrijven tot een prompt (zie <see cref="Promptschrijver"/>; die
    /// maakt zelf eerst ruimte voor het taalmodel). Het resultaat staat bij de taak; het scherm dat erom vroeg haalt het
    /// daar op.
    /// </summary>
    private static async Task PromptAsync(WachtrijOpdracht opdracht, WachtrijTaak taak)
    {
        taak.Melding = "Het taalmodel schrijft de prompt…";
        Getik?.Invoke();
        App.AppLog.Schrijf("imagefunn", $"Wachtrij: prompt maken ({opdracht.Schrijfsoort}, {opdracht.Taalmodel ?? "standaardmodel"})");

        var (prompt, fout) = await Promptschrijver.VerbeterAsync(
            opdracht.Prompt, opdracht.Schrijfsoort, opdracht.Beeldmodel, opdracht.Taalmodel, _stop!.Token);
        if (prompt is null)
        {
            throw new WachtrijTaakMislukt($"Mislukt: {fout}");
        }

        taak.Tekst = prompt;
        taak.Status = WachtrijTaak.Klaar;
        taak.Melding = $"{prompt.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length} woorden";
        taak.Voortgang = 1;
    }

    // ---------------------------------------------------------------- hulp

    /// <summary>Meldingen van de beeldservice tijdens het wachten op de beurt, tot de opdracht zelf loopt.</summary>
    private static Progress<string> Melding(WachtrijTaak taak, string voorvoegsel = "") => new(tekst =>
    {
        // Een late melding mag de stand van de lopende taak niet overschrijven.
        if (taak.Status == WachtrijTaak.Bezig && _huidigJob is null && _huidigComfy is null)
        {
            taak.Melding = voorvoegsel + tekst;
            Getik?.Invoke();
        }
    });

    private static void Rond(WachtrijTaak taak, string bestand, string melding)
    {
        taak.Status = WachtrijTaak.Klaar;
        taak.Bestand = bestand;
        taak.Melding = melding;
        taak.Voortgang = 1;
    }

    private static void ControleerStop()
    {
        if (_stopGevraagd)
        {
            throw new WachtrijTaakMislukt("Gestopt.");
        }
    }

    /// <summary>Volgt een opdracht bij de beeldservice tot hij klaar is; een mislukte opdracht is een <see cref="WachtrijTaakMislukt"/>. De voortgang wordt in het deel <paramref name="van"/> tot <paramref name="tot"/> gezet.</summary>
    private static async Task<BeeldJobStatus> VolgJobAsync(WachtrijTaak taak, string jobId, string voorvoegsel = "", double van = 0, double tot = 1)
    {
        while (true)
        {
            var stand = await Beeldservice.StatusAsync(jobId);
            taak.Melding = voorvoegsel + stand.Stap;
            taak.Voortgang = van + ((tot - van) * stand.Voortgang);
            Getik?.Invoke();

            if (stand.IsKlaar)
            {
                return stand;
            }

            if (stand.IsMislukt)
            {
                throw new WachtrijTaakMislukt(stand.Eindmelding);
            }

            await Task.Delay(Peilen);
        }
    }

    /// <summary>Eén ComfyUI-taak via de broker: starten, volgen en de afgeronde taak teruggeven. Mislukt of gestopt is een <see cref="WachtrijTaakMislukt"/>.</summary>
    private static async Task<ComfyTaak> ComfyAsync(WachtrijTaak taak, string werkstroom, Dictionary<string, object?> invoer, string onderdeel, string voorvoegsel, double van, double tot)
    {
        ControleerStop();
        taak.Melding = voorvoegsel + "opdracht naar de broker…";
        Getik?.Invoke();
        var comfy = await ComfyApi.StartAsync(werkstroom, invoer, onderdeel);
        _huidigComfy = comfy.Id;
        if (_stopGevraagd)
        {
            await ComfyApi.AnnuleerAsync(comfy.Id);
        }

        while (!comfy.IsAfgelopen)
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            comfy = await ComfyApi.TaakAsync(comfy.Id);
            taak.Melding = voorvoegsel + (comfy.Status == "wachtend" ? "wacht op de videokaart (zie Nu bezig)…" : comfy.Stand);
            taak.Voortgang = van + ((tot - van) * (comfy.Voortgang ?? 0));
            Getik?.Invoke();
        }

        _huidigComfy = null;
        return comfy.IsKlaar
            ? comfy
            : throw new WachtrijTaakMislukt(comfy.Status == "geannuleerd" ? "Gestopt." : $"Mislukt: {comfy.Fout ?? "onbekende fout"}");
    }
}
