using System.Text.Json;
using Jabasoft.Brug.App.Diensten;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>Eén beeld dat gemaakt moet worden: één beeldmodel voor één opdracht.</summary>
public sealed class WachtrijTaak
{
    public const string Wachtend = "wachtend";
    public const string Bezig = "bezig";
    public const string Klaar = "klaar";
    public const string Mislukt = "mislukt";
    public const string Gestopt = "gestopt";

    public string Model { get; set; } = string.Empty;

    public string Status { get; set; } = Wachtend;

    public string? JobId { get; set; }

    public string? Bestand { get; set; }

    /// <summary>Wat er nu gebeurt (tijdens het maken) of waarom het mislukte.</summary>
    public string? Melding { get; set; }

    public double Voortgang { get; set; }
}

/// <summary>
/// Eén opdracht in de wachtrij. Een beeld: één prompt met een of meer beeldmodellen, elk een taak. Een video of een
/// film: één taak (video in beide fasen achter elkaar, film als volledige opdracht aan de beeldservice).
/// </summary>
public sealed class WachtrijOpdracht
{
    public const string Beeld = "beeld";
    public const string Video = "video";
    public const string Film = "film";

    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];

    /// <summary>"beeld", "video" of "film".</summary>
    public string Soort { get; set; } = Beeld;

    /// <summary>De prompt zoals hij naar het model gaat (omschrijving met de stijltekst erachter).</summary>
    public string Prompt { get; set; } = string.Empty;

    public string Negatief { get; set; } = string.Empty;

    public int Breedte { get; set; } = 1024;

    public int Hoogte { get; set; } = 1024;

    /// <summary>Vast per opdracht en gedeeld door alle modellen, zodat de modellen eerlijk te vergelijken zijn.</summary>
    public int Seed { get; set; }

    public DateTimeOffset GemaaktOp { get; set; } = DateTimeOffset.Now;

    public List<WachtrijTaak> Taken { get; set; } = [];

    // ---- video

    /// <summary>Het beeld dat laat bewegen moet worden; leeg bij Tekst naar video (dan tekent de beeldservice eerst een beginbeeld bij de prompt).</summary>
    public string? Bron { get; set; }

    public int Seconden { get; set; } = 3;

    /// <summary>"snel" of "goed".</summary>
    public string Kwaliteit { get; set; } = "snel";

    /// <summary>Tussenbeelden (RIFE) maal dit aantal; 2 = vloeiend.</summary>
    public int Tussenbeelden { get; set; } = 2;

    // ---- film

    /// <summary>De hele filmopdracht (scènes, cast, instellingen) zoals hij bij het klaarzetten was, als JSON.</summary>
    public string? FilmJson { get; set; }

    public int Scenes { get; set; }
}


/// <summary>Een taak die niet lukte om een reden van de taak zelf (de service meldt een fout): de wachtrij gaat gewoon door.</summary>
public sealed class WachtrijTaakMislukt(string melding) : Exception(melding);

/// <summary>
/// De wachtrij van ImageFunn: opdrachten die klaarstaan voor beeld (Tekst naar beeld), video (Beeld naar video en Tekst
/// naar video) en film. Een opdracht begint zodra de videokaart vrij is (de beurt vraagt de beeldservice of de broker
/// zelf) en de wachtrij loopt vanzelf door tot er niets meer wacht. Wat elke soort doet staat in
/// Beeldwachtrij.Soorten.cs.
///
/// Een model wisselen kost 15 tot 35 seconden (de beeldservice start opnieuw om geheugen vrij te maken) en ComfyUI
/// starten duurt nog langer, dus de wachtrij werkt per model: wat nog wacht voor het model dat nu geladen is, gaat
/// eerst. Pas daarna komt het volgende model aan de beurt. Alle video's hebben samen één "model".
///
/// Los van het scherm, zodat de wachtrij doorloopt als je naar een ander scherm gaat. Alles gebeurt op de UI-thread
/// (aanroepen vanuit het scherm, voortgang en gebeurtenissen). De wachtrij wordt bewaard in
/// ImageFunn\wachtrij.json; na een herstart van de Brug begint hij pas weer na Hervat of na een nieuwe opdracht.
/// </summary>
public static partial class Beeldwachtrij
{
    private static readonly TimeSpan Peilen = TimeSpan.FromSeconds(0.7);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static readonly List<WachtrijOpdracht> Lijst = Laad();

    private static CancellationTokenSource? _stop;
    private static bool _stopGevraagd;
    private static string? _laatsteModel;

    /// <summary>Het id van de opdracht bij de beeldservice die nu loopt, of null.</summary>
    private static string? _huidigJob;

    /// <summary>Het id van de ComfyUI-taak bij de broker die nu loopt, of null.</summary>
    private static string? _huidigComfy;

    public static IReadOnlyList<WachtrijOpdracht> Opdrachten => Lijst;

    /// <summary>De lus loopt: er is (of wordt) een taak gemaakt.</summary>
    public static bool Loopt { get; private set; }

    /// <summary>Gepauzeerd: na de huidige taak begint er geen nieuwe.</summary>
    public static bool Gepauzeerd { get; private set; }

    /// <summary>De taak die nu gemaakt wordt, of null.</summary>
    public static WachtrijTaak? Huidige => Lijst.SelectMany(o => o.Taken).FirstOrDefault(t => t.Status == WachtrijTaak.Bezig);

    public static int Wachtend => Lijst.SelectMany(o => o.Taken).Count(t => t.Status == WachtrijTaak.Wachtend);

    public static bool HeeftAfgehandeld => Lijst.SelectMany(o => o.Taken).Any(t => t.Status is WachtrijTaak.Klaar or WachtrijTaak.Mislukt or WachtrijTaak.Gestopt);

    /// <summary>De samenstelling van de wachtrij is veranderd (iets erbij, weg of van status gewisseld).</summary>
    public static event Action? Veranderd;

    /// <summary>Alleen de tekst of voortgang van de lopende taak is veranderd.</summary>
    public static event Action? Getik;

    /// <summary>Een taak is klaar en heeft een resultaat. De derde waarde: er wacht niets meer (de wachtrij is leeg).</summary>
    public static event Action<WachtrijOpdracht, WachtrijTaak, bool>? TaakKlaar;

    // ---------------------------------------------------------------- beheren

    /// <summary>Zet een beeldopdracht voor elk gekozen model in de wachtrij; begint zodra de kaart vrij is (tenzij gepauzeerd).</summary>
    public static WachtrijOpdracht VoegToe(string prompt, string negatief, int breedte, int hoogte, int seed, IEnumerable<string> modellen)
    {
        var opdracht = new WachtrijOpdracht { Prompt = prompt, Negatief = negatief, Breedte = breedte, Hoogte = hoogte, Seed = seed };
        foreach (var model in modellen.Distinct())
        {
            opdracht.Taken.Add(new WachtrijTaak { Model = model });
        }

        return VoegToe(opdracht);
    }

    /// <summary>Zet een video (beide fasen achter elkaar) in de wachtrij. <paramref name="bron"/> is leeg bij Tekst naar video.</summary>
    public static WachtrijOpdracht VoegVideoToe(string prompt, string? bron, int breedte, int hoogte, int seconden, int seed, string kwaliteit, string negatief, int tussenbeelden, string videomodel) =>
        VoegToe(new WachtrijOpdracht
        {
            Soort = WachtrijOpdracht.Video,
            Prompt = prompt,
            Bron = bron,
            Breedte = breedte,
            Hoogte = hoogte,
            Seconden = seconden,
            Seed = seed,
            Kwaliteit = kwaliteit,
            Negatief = negatief,
            Tussenbeelden = tussenbeelden,
            Taken = [new WachtrijTaak { Model = videomodel }],
        });

    /// <summary>Zet een hele film in de wachtrij, zoals de opdracht nu is (scènes, cast en instellingen).</summary>
    public static WachtrijOpdracht VoegFilmToe(BeeldOpdracht film, string titel) =>
        VoegToe(new WachtrijOpdracht
        {
            Soort = WachtrijOpdracht.Film,
            Prompt = titel,
            Breedte = film.Breedte,
            Hoogte = film.Hoogte,
            Kwaliteit = film.Kwaliteit,
            Scenes = film.Scenes.Count,
            FilmJson = JsonSerializer.Serialize(film),
            Taken = [new WachtrijTaak { Model = WachtrijOpdracht.Film }],
        });

    private static WachtrijOpdracht VoegToe(WachtrijOpdracht opdracht)
    {
        Lijst.Add(opdracht);
        Bewaar();
        Veranderd?.Invoke();
        Start(false);
        return opdracht;
    }

    /// <summary>Haalt wat nog wacht van een opdracht weg; de opdracht zelf blijft staan zolang er resultaat of een lopende taak is.</summary>
    public static void Verwijder(WachtrijOpdracht opdracht)
    {
        opdracht.Taken.RemoveAll(t => t.Status == WachtrijTaak.Wachtend);
        if (opdracht.Taken.Count == 0)
        {
            Lijst.Remove(opdracht);
        }

        Bewaar();
        Veranderd?.Invoke();
    }

    /// <summary>Haalt alles weg dat klaar, mislukt of gestopt is (de resultaten zelf blijven staan).</summary>
    public static void WisAfgehandeld()
    {
        foreach (var opdracht in Lijst)
        {
            opdracht.Taken.RemoveAll(t => t.Status is WachtrijTaak.Klaar or WachtrijTaak.Mislukt or WachtrijTaak.Gestopt);
        }

        Lijst.RemoveAll(o => o.Taken.Count == 0);
        Bewaar();
        Veranderd?.Invoke();
    }

    /// <summary>Zet mislukte en gestopte taken van een opdracht weer in de wachtrij.</summary>
    public static void Opnieuw(WachtrijOpdracht opdracht)
    {
        foreach (var taak in opdracht.Taken.Where(t => t.Status is WachtrijTaak.Mislukt or WachtrijTaak.Gestopt))
        {
            taak.Status = WachtrijTaak.Wachtend;
            taak.Melding = null;
            taak.Voortgang = 0;
        }

        Bewaar();
        Veranderd?.Invoke();
        Start(false);
    }

    // ---------------------------------------------------------------- lopen

    /// <summary>Hervat of start de wachtrij (ook na een herstart van de Brug).</summary>
    public static void Hervat() => Start(true);

    /// <summary>De huidige taak maakt hij nog af; daarna begint er geen nieuwe.</summary>
    public static void Pauzeer()
    {
        Gepauzeerd = true;
        Veranderd?.Invoke();
    }

    /// <summary>Stopt de taak die nu loopt (een beeld of film na zijn huidige stap, een video meteen) en pauzeert de wachtrij.</summary>
    public static async Task StopHuidigeAsync()
    {
        Gepauzeerd = true;
        _stopGevraagd = true;
        _stop?.Cancel();
        if (_huidigJob is { } job)
        {
            try
            {
                await Beeldservice.StopAsync(job);
            }
            catch (Exception)
            {
                // De lus ziet zelf wat er van de taak geworden is.
            }
        }

        if (_huidigComfy is { } comfy)
        {
            await ComfyApi.AnnuleerAsync(comfy);
        }

        Veranderd?.Invoke();
    }

    private static void Start(bool hervat)
    {
        if (hervat)
        {
            Gepauzeerd = false;
        }

        if (!Loopt && !Gepauzeerd && Wachtend > 0)
        {
            _ = LoopAsync();
        }

        Veranderd?.Invoke();
    }

    private static async Task LoopAsync()
    {
        Loopt = true;
        Veranderd?.Invoke();
        try
        {
            // Het model dat al geladen is, gaat eerst: dat scheelt een herstart van de beeldservice.
            if (await Beeldservice.GezondheidAsync() is { ModelGeladen: true } gezond)
            {
                _laatsteModel = gezond.BeeldModel;
            }

            while (!Gepauzeerd && Volgende() is var (opdracht, taak) && taak is not null)
            {
                await VoerUitAsync(opdracht!, taak);
            }
        }
        finally
        {
            Loopt = false;
            _huidigJob = _huidigComfy = null;
            Bewaar();
            Veranderd?.Invoke();
        }
    }

    /// <summary>De volgende taak: eerst wat voor het geladen model wacht, anders de oudste.</summary>
    private static (WachtrijOpdracht? Opdracht, WachtrijTaak? Taak) Volgende()
    {
        (WachtrijOpdracht? Opdracht, WachtrijTaak? Taak) oudste = (null, null);
        foreach (var opdracht in Lijst)
        {
            foreach (var taak in opdracht.Taken.Where(t => t.Status == WachtrijTaak.Wachtend))
            {
                if (taak.Model == _laatsteModel)
                {
                    return (opdracht, taak);
                }

                oudste = oudste.Taak is null ? (opdracht, taak) : oudste;
            }
        }

        return oudste;
    }

    private static async Task VoerUitAsync(WachtrijOpdracht opdracht, WachtrijTaak taak)
    {
        taak.Status = WachtrijTaak.Bezig;
        taak.Melding = "Opdracht starten…";
        taak.Voortgang = 0;
        taak.JobId = null;
        taak.Bestand = null;
        _laatsteModel = taak.Model;
        _stopGevraagd = false;
        _stop = new CancellationTokenSource();
        Bewaar();
        Veranderd?.Invoke();

        try
        {
            switch (opdracht.Soort)
            {
                case WachtrijOpdracht.Video:
                    await VideoAsync(opdracht, taak);
                    break;
                case WachtrijOpdracht.Film:
                    await FilmAsync(opdracht, taak);
                    break;
                default:
                    await BeeldAsync(opdracht, taak);
                    break;
            }
        }
        catch (WachtrijTaakMislukt fout)
        {
            taak.Status = _stopGevraagd || fout.Message == "Gestopt." ? WachtrijTaak.Gestopt : WachtrijTaak.Mislukt;
            taak.Melding = fout.Message;
        }
        catch (Exception fout)
        {
            // De beeldservice of de broker ging niet goed: de rest van de wachtrij niet meteen op dezelfde fout laten lopen.
            taak.Status = _stopGevraagd ? WachtrijTaak.Gestopt : WachtrijTaak.Mislukt;
            taak.Melding = _stopGevraagd ? "Gestopt." : fout is BeeldserviceFout or HttpRequestException or TaskCanceledException ? Beeldservice.Foutmelding(fout) : fout.Message;
            if (!_stopGevraagd)
            {
                Gepauzeerd = true;
            }
        }
        finally
        {
            _stop?.Dispose();
            _stop = null;
            _huidigJob = _huidigComfy = null;
        }

        App.AppLog.Schrijf("imagefunn", $"Wachtrij: {opdracht.Soort} {taak.Model} {taak.Status}{(taak.Status == WachtrijTaak.Klaar ? "" : $" - {taak.Melding}")}");
        Bewaar();
        Veranderd?.Invoke();
        if (taak.Status == WachtrijTaak.Klaar)
        {
            TaakKlaar?.Invoke(opdracht, taak, Wachtend == 0);
        }
    }

    // ---------------------------------------------------------------- bewaren

    private static string Pad => Gegevensmap.Bestand("ImageFunn", "wachtrij.json");

    private static void Bewaar()
    {
        try
        {
            File.WriteAllText(Pad, JsonSerializer.Serialize(Lijst, Json));
        }
        catch (Exception)
        {
            // De wachtrij bewaren is een gemak; niet kunnen is geen reden om iets te laten mislukken.
        }
    }

    private static List<WachtrijOpdracht> Laad()
    {
        try
        {
            var lijst = File.Exists(Pad) ? JsonSerializer.Deserialize<List<WachtrijOpdracht>>(File.ReadAllText(Pad)) ?? [] : [];
            // Wat bezig was toen de Brug stopte, begint opnieuw.
            foreach (var taak in lijst.SelectMany(o => o.Taken).Where(t => t.Status == WachtrijTaak.Bezig))
            {
                taak.Status = WachtrijTaak.Wachtend;
                taak.Melding = null;
                taak.Voortgang = 0;
                taak.JobId = null;
            }

            return lijst;
        }
        catch (Exception)
        {
            return [];
        }
    }
}
