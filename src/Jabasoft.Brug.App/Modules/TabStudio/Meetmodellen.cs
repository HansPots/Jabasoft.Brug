using System.Text.Json.Serialization;

namespace Jabasoft.Brug.App.Modules.TabStudio;

// Wat de tabservice teruggeeft over de meting (meting.py); de veldnamen volgen de JSON van de service.

/// <summary>Alle meetruns, oudste eerst (GET /meting).</summary>
public sealed class MetingOverzicht
{
    [JsonPropertyName("runs")] public List<MeetRun> Runs { get; set; } = [];
}

/// <summary>Eén meting: alle methodes op de hele testset.</summary>
public sealed class MeetRun
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";

    /// <summary>Het model van na zoveel trainingssongs (leercurve); null = een losse meting.</summary>
    [JsonPropertyName("songs")] public int? Songs { get; set; }
    [JsonPropertyName("datum")] public DateTimeOffset Datum { get; set; }
    [JsonPropertyName("leer_noten")] public int LeerNoten { get; set; }
    [JsonPropertyName("stukken")] public int Stukken { get; set; }

    /// <summary>Per methode (zonder leerdata, met leerdata, model) de scores.</summary>
    [JsonPropertyName("methodes")] public Dictionary<string, MeetScores> Methodes { get; set; } = [];
}

public sealed class MeetScores
{
    [JsonPropertyName("pitch_f1")] public double PitchF1 { get; set; }
    [JsonPropertyName("tab_recall")] public double TabRecall { get; set; }
    [JsonPropertyName("tab_precisie")] public double TabPrecisie { get; set; }
    [JsonPropertyName("tab_f1")] public double TabF1 { get; set; }
}

/// <summary>De scores per stuk van één run (GET /meting/{id}).</summary>
public sealed class MeetDetails
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("stukken")] public List<MeetStuk> Stukken { get; set; } = [];
}

public sealed class MeetStuk
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("naam")] public string Naam { get; set; } = "";

    /// <summary>handmatig (meetlat) of tab in beeld (referentie).</summary>
    [JsonPropertyName("bron")] public string Bron { get; set; } = "";
    [JsonPropertyName("noten")] public int Noten { get; set; }
    [JsonPropertyName("methodes")] public Dictionary<string, MeetScores> Methodes { get; set; } = [];
}

/// <summary>De leercurve en een lopende hermeting (GET /meting/curve).</summary>
public sealed class Leercurve
{
    [JsonPropertyName("punten")] public List<LeercurvePunt> Punten { get; set; } = [];
    [JsonPropertyName("hermeten")] public ModelTraining Hermeten { get; set; } = new();
}

/// <summary>Eén mijlpaal: het model (ensemble van de runs) na zoveel trainingssongs, met de spreiding over de runs.</summary>
public sealed class LeercurvePunt
{
    [JsonPropertyName("songs")] public int Songs { get; set; }
    [JsonPropertyName("run_id")] public string RunId { get; set; } = "";
    [JsonPropertyName("datum")] public DateTimeOffset Datum { get; set; }
    [JsonPropertyName("stukken")] public int Stukken { get; set; }
    [JsonPropertyName("model_tab_f1")] public double? ModelTabF1 { get; set; }
    [JsonPropertyName("model_min")] public double? ModelMin { get; set; }
    [JsonPropertyName("model_max")] public double? ModelMax { get; set; }
    [JsonPropertyName("model_runs")] public int ModelRuns { get; set; }
    [JsonPropertyName("zonder_tab_f1")] public double? ZonderTabF1 { get; set; }
}
