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

/// <summary>Eén opdracht uit Tekst naar beeld: één prompt met een of meer beeldmodellen, elk een taak.</summary>
public sealed class WachtrijOpdracht
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];

    /// <summary>De prompt zoals hij naar het model gaat (omschrijving met de stijltekst erachter).</summary>
    public string Prompt { get; set; } = string.Empty;

    public string Negatief { get; set; } = string.Empty;

    public int Breedte { get; set; } = 1024;

    public int Hoogte { get; set; } = 1024;

    /// <summary>Vast per opdracht en gedeeld door alle modellen, zodat de modellen eerlijk te vergelijken zijn.</summary>
    public int Seed { get; set; }

    public DateTimeOffset GemaaktOp { get; set; } = DateTimeOffset.Now;

    public List<WachtrijTaak> Taken { get; set; } = [];
}

/// <summary>
/// De wachtrij van ImageFunn › Tekst naar beeld: opdrachten die klaarstaan, elk met een of meer beeldmodellen. Een
/// opdracht begint zodra de videokaart vrij is (de beurt vraagt <see cref="Beeldservice"/> zelf bij de broker) en de
/// wachtrij loopt vanzelf door tot er niets meer wacht.
///
/// Een model wisselen kost 15 tot 35 seconden (de beeldservice start opnieuw om geheugen vrij te maken), dus de
/// wachtrij werkt per model: wat nog wacht voor het model dat nu geladen is, gaat eerst. Pas daarna komt het volgende
/// model aan de beurt.
///
/// Los van het scherm, zodat de wachtrij doorloopt als je naar een ander scherm gaat. Alles gebeurt op de UI-thread
/// (aanroepen vanuit het scherm, voortgang en gebeurtenissen). De wachtrij wordt bewaard in
/// ImageFunn\wachtrij.json; na een herstart van de Brug begint hij pas weer na Hervat of na een nieuwe opdracht.
/// </summary>
public static class Beeldwachtrij
{
    private static readonly TimeSpan Peilen = TimeSpan.FromSeconds(0.7);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static readonly List<WachtrijOpdracht> Lijst = Laad();

    private static CancellationTokenSource? _stop;
    private static bool _stopGevraagd;
    private static string? _laatsteModel;
    private static string? _huidigJob;

    public static IReadOnlyList<WachtrijOpdracht> Opdrachten => Lijst;

    /// <summary>De lus loopt: er is (of wordt) een taak gemaakt.</summary>
    public static bool Loopt { get; private set; }

    /// <summary>Gepauzeerd: na de huidige taak begint er geen nieuwe.</summary>
    public static bool Gepauzeerd { get; private set; }

    /// <summary>De taak die nu gemaakt wordt, of null.</summary>
    public static WachtrijTaak? Huidige => Lijst.SelectMany(o => o.Taken).FirstOrDefault(t => t.Status == WachtrijTaak.Bezig);

    public static int Wachtend => Lijst.SelectMany(o => o.Taken).Count(t => t.Status == WachtrijTaak.Wachtend);

    /// <summary>De samenstelling van de wachtrij is veranderd (iets erbij, weg of van status gewisseld).</summary>
    public static event Action? Veranderd;

    /// <summary>Alleen de tekst of voortgang van de lopende taak is veranderd.</summary>
    public static event Action? Getik;

    /// <summary>Een taak is klaar en heeft een beeld. De tweede waarde: er wacht niets meer (de wachtrij is leeg).</summary>
    public static event Action<WachtrijOpdracht, WachtrijTaak, bool>? TaakKlaar;

    // ---------------------------------------------------------------- beheren

    /// <summary>Zet een opdracht voor elk gekozen model in de wachtrij; begint zodra de kaart vrij is (tenzij gepauzeerd).</summary>
    public static WachtrijOpdracht VoegToe(string prompt, string negatief, int breedte, int hoogte, int seed, IEnumerable<string> modellen)
    {
        var opdracht = new WachtrijOpdracht { Prompt = prompt, Negatief = negatief, Breedte = breedte, Hoogte = hoogte, Seed = seed };
        foreach (var model in modellen.Distinct())
        {
            opdracht.Taken.Add(new WachtrijTaak { Model = model });
        }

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

    /// <summary>Haalt alles weg dat klaar, mislukt of gestopt is (de beelden zelf blijven in de galerij).</summary>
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

    public static bool HeeftAfgehandeld => Lijst.SelectMany(o => o.Taken).Any(t => t.Status is WachtrijTaak.Klaar or WachtrijTaak.Mislukt or WachtrijTaak.Gestopt);

    // ---------------------------------------------------------------- lopen

    /// <summary>Hervat of start de wachtrij (ook na een herstart van de Brug).</summary>
    public static void Hervat() => Start(true);

    /// <summary>De huidige taak maakt hij nog af; daarna begint er geen nieuwe.</summary>
    public static void Pauzeer()
    {
        Gepauzeerd = true;
        Veranderd?.Invoke();
    }

    /// <summary>Stopt de taak die nu loopt (na zijn huidige stap) en pauzeert de wachtrij.</summary>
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
            _huidigJob = null;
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
        _laatsteModel = taak.Model;
        _stopGevraagd = false;
        _stop = new CancellationTokenSource();
        Bewaar();
        Veranderd?.Invoke();

        try
        {
            var jobId = await Beeldservice.StartAsync(new BeeldOpdracht
            {
                Beeldmodel = taak.Model,
                Prompt = opdracht.Prompt,
                Negatief = opdracht.Negatief,
                Breedte = opdracht.Breedte,
                Hoogte = opdracht.Hoogte,
                Seed = opdracht.Seed,
            }, new Progress<string>(tekst =>
            {
                // Een late melding mag de stand van de lopende taak niet overschrijven.
                if (taak.Status == WachtrijTaak.Bezig && taak.JobId is null)
                {
                    taak.Melding = tekst;
                    Getik?.Invoke();
                }
            }), _stop.Token);
            taak.JobId = _huidigJob = jobId;
            App.AppLog.Schrijf("imagefunn", $"Wachtrij: beeld maken ({taak.Model})");

            while (true)
            {
                var stand = await Beeldservice.StatusAsync(jobId);
                taak.Melding = stand.Stap;
                taak.Voortgang = stand.Voortgang;
                Getik?.Invoke();

                if (stand.IsKlaar && stand.Bestand is not null)
                {
                    taak.Status = WachtrijTaak.Klaar;
                    taak.Bestand = stand.Bestand;
                    taak.Melding = $"seed {stand.Seed}";
                    taak.Voortgang = 1;
                    break;
                }

                if (stand.IsMislukt)
                {
                    taak.Status = _stopGevraagd || stand.Eindmelding == "Gestopt." ? WachtrijTaak.Gestopt : WachtrijTaak.Mislukt;
                    taak.Melding = stand.Eindmelding;
                    break;
                }

                await Task.Delay(Peilen);
            }
        }
        catch (Exception fout)
        {
            // De beeldservice of de broker ging niet goed: de rest van de wachtrij niet meteen op dezelfde fout laten lopen.
            taak.Status = _stopGevraagd ? WachtrijTaak.Gestopt : WachtrijTaak.Mislukt;
            taak.Melding = _stopGevraagd ? "Gestopt." : Beeldservice.Foutmelding(fout);
            if (!_stopGevraagd)
            {
                Gepauzeerd = true;
            }
        }
        finally
        {
            _stop?.Dispose();
            _stop = null;
            _huidigJob = null;
        }

        App.AppLog.Schrijf("imagefunn", $"Wachtrij: {taak.Model} {taak.Status}{(taak.Status == WachtrijTaak.Klaar ? "" : $" - {taak.Melding}")}");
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
