using System.Text.Json.Serialization;

namespace Jabasoft.Brug.App.Modules.TabStudio;

// Wat de tabservice (TabStudio.Audio\service.py) teruggeeft over taken; de veldnamen volgen de JSON van de service.

/// <summary>De stemmingen die TabStudio kent: halve tonen t.o.v. standaard (zoals notes_to_tab.STEMMINGEN), met hun naam.</summary>
public static class Stemmingen
{
    public static readonly (string Tag, string Naam)[] Alle =
    [
        ("0", "Standaard (E A D G B E)"),
        ("-1", "Eb - een halve toon lager"),
        ("-2", "D - een hele toon lager"),
    ];
}

/// <summary>Een taak in de bibliotheek (GET /jobs).</summary>
public sealed class TaakSamenvatting
{
    [JsonPropertyName("job_id")] public string JobId { get; set; } = "";
    [JsonPropertyName("bron")] public string Bron { get; set; } = "";
    [JsonPropertyName("titel")] public string Titel { get; set; } = "";
    [JsonPropertyName("gemaakt_op")] public DateTimeOffset GemaaktOp { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("eigen")] public bool Eigen { get; set; }
    [JsonPropertyName("nagekeken")] public bool Nagekeken { get; set; }
    [JsonPropertyName("stemming")] public int Stemming { get; set; }
}

/// <summary>De stand van één taak (GET /jobs/{id}), met het resultaat als hij klaar is.</summary>
public sealed class TaakStatus
{
    [JsonPropertyName("job_id")] public string JobId { get; set; } = "";
    [JsonPropertyName("bron")] public string Bron { get; set; } = "";
    [JsonPropertyName("titel")] public string Titel { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("stap")] public string Stap { get; set; } = "";
    [JsonPropertyName("foutmelding")] public string? Foutmelding { get; set; }
    [JsonPropertyName("eigen")] public bool Eigen { get; set; }
    [JsonPropertyName("nagekeken")] public bool Nagekeken { get; set; }
    [JsonPropertyName("stemming")] public int Stemming { get; set; }
    [JsonPropertyName("resultaat")] public TabResultaat? Resultaat { get; set; }

    public bool Klaar => Status == "klaar";

    public bool Mislukt => Status == "mislukt";
}

/// <summary>Een gebouwde tab: de bestanden, de tab als tekst en als AlphaTex, en de kolommen voor de editor.</summary>
public sealed class TabResultaat
{
    [JsonPropertyName("output_map")] public string Map { get; set; } = "";
    [JsonPropertyName("bestanden")] public Dictionary<string, string> Bestanden { get; set; } = [];
    [JsonPropertyName("tab_tekst")] public string TabTekst { get; set; } = "";
    [JsonPropertyName("tab_kolommen")] public List<TabKolom> Kolommen { get; set; } = [];
    [JsonPropertyName("alphatex")] public string AlphaTex { get; set; } = "";
    [JsonPropertyName("beat_kolommen")] public List<List<int?>> BeatKolommen { get; set; } = [];
    [JsonPropertyName("aantal_noten")] public int AantalNoten { get; set; }
    [JsonPropertyName("extra_noten")] public List<NootPlek> ExtraNoten { get; set; } = [];
}

/// <summary>Een noot op een plek in de tab: tijd van de kolom en toonhoogte.</summary>
public sealed class NootPlek
{
    [JsonPropertyName("tijd")] public double Tijd { get; set; }
    [JsonPropertyName("midi")] public int Midi { get; set; }
}

/// <summary>Een kolom van de tab: tijd en per snaar (laag naar hoog) de fret of niets.</summary>
public sealed class TabKolom
{
    [JsonPropertyName("tijd")] public double Tijd { get; set; }
    [JsonPropertyName("snaren")] public int?[] Snaren { get; set; } = new int?[6];
    [JsonPropertyName("mogelijk_akkoord")] public bool MogelijkAkkoord { get; set; }
}

/// <summary>In de editor koos de gebruiker een andere snaar/fret voor een noot.</summary>
public sealed record Correctie(double Tijd, int Midi, int VoorgesteldeSnaar, int VoorgesteldeFret, int GekozenSnaar, int GekozenFret);

/// <summary>In de editor zette de gebruiker een tweede noot bij een noot (dubbelgreep).</summary>
public sealed record NootErbij(double Tijd, int MelodieMidi, int Midi, int Snaar, int Fret);

/// <summary>In de editor haalde de gebruiker een noot weg.</summary>
public sealed record NootWeg(double Tijd, int Midi);
