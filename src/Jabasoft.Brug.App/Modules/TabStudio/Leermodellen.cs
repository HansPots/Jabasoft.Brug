using System.Text.Json.Serialization;

namespace Jabasoft.Brug.App.Modules.TabStudio;

// Wat de tabservice teruggeeft over leerdata en referenties (leerdata.py); de veldnamen volgen de JSON van de service.

/// <summary>Alle video's met een tab in beeld, wat er nu loopt en de pauzes (GET /leerdata).</summary>
public sealed class LeerdataOverzicht
{
    [JsonPropertyName("videos")] public List<LeerVideo> Videos { get; set; } = [];
    [JsonPropertyName("bezig")] public LeerdataBezig? Bezig { get; set; }
    [JsonPropertyName("gepauzeerd")] public bool Gepauzeerd { get; set; }
    [JsonPropertyName("gepauzeerd_referenties")] public bool GepauzeerdReferenties { get; set; }
    [JsonPropertyName("pauze_reden")] public string? PauzeReden { get; set; }
    [JsonPropertyName("pauze_reden_referenties")] public string? PauzeRedenReferenties { get; set; }

    /// <summary>Gemiddelde verwerkingstijd per video deze sessie (s), of null als er nog geen klaar is.</summary>
    [JsonPropertyName("gemiddeld_s")] public double? GemiddeldS { get; set; }
}

/// <summary>Waar de verwerking van de lopende video is.</summary>
public sealed class LeerdataBezig
{
    [JsonPropertyName("video_id")] public string VideoId { get; set; } = "";
    [JsonPropertyName("titel")] public string Titel { get; set; } = "";
    [JsonPropertyName("stap")] public string Stap { get; set; } = "";
    [JsonPropertyName("voortgang")] public double Voortgang { get; set; }
    [JsonPropertyName("seconden")] public double Seconden { get; set; }
}

/// <summary>Eén video in de leerdata (tabel tabstudio.LeerVideos).</summary>
public sealed class LeerVideo
{
    [JsonPropertyName("video_id")] public string VideoId { get; set; } = "";
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    [JsonPropertyName("titel")] public string Titel { get; set; } = "";

    /// <summary>wachtrij, bezig, klaar of mislukt.</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("stap")] public string Stap { get; set; } = "";
    [JsonPropertyName("afgekeurd")] public bool Afgekeurd { get; set; }

    /// <summary>Noten uit de tab in beeld; daarvan bevestigd door het geluid = <see cref="LeerNoten"/>.</summary>
    [JsonPropertyName("ocr_noten")] public int OcrNoten { get; set; }
    [JsonPropertyName("leer_noten")] public int LeerNoten { get; set; }
    [JsonPropertyName("duur_s")] public double DuurS { get; set; }
    [JsonPropertyName("foutmelding")] public string? Foutmelding { get; set; }

    /// <summary>Een referentie: hoort bij de meting, telt nooit mee voor het leren.</summary>
    [JsonPropertyName("meetstuk")] public bool Meetstuk { get; set; }

    /// <summary>youtube (tab uit beeld) of eigen (eigen opname, in de editor nagekeken).</summary>
    [JsonPropertyName("bron")] public string Bron { get; set; } = "youtube";

    /// <summary>Plek in de wachtrij (1 = de volgende of de lopende), of 0.</summary>
    [JsonPropertyName("plek")] public int Plek { get; set; }

    public bool Eigen => Bron == "eigen";

    public string TitelOfId => string.IsNullOrWhiteSpace(Titel) ? VideoId : Titel;

    /// <summary>Wat er onder de titel in de lijst staat.</summary>
    public string Omschrijving => Status switch
    {
        "wachtrij" when Stap == "Gepauzeerd" => $"Gepauzeerd - nr. {Plek} in de wachtrij",
        "wachtrij" => $"Nr. {Plek} in de wachtrij",
        "bezig" => string.IsNullOrEmpty(Stap) ? "Bezig…" : Stap,
        "mislukt" => $"Mislukt: {Foutmelding}",
        _ when Eigen && Afgekeurd => "Eigen opname - niet meer nagekeken, telt niet mee",
        _ when Eigen => $"Eigen opname - {LeerNoten} noten nagekeken",
        _ when Afgekeurd => $"Afgekeurd - {LeerNoten} van {OcrNoten} noten bevestigd",
        _ when Meetstuk => $"Referentie - {OcrNoten} noten in beeld",
        _ => $"{LeerNoten} van {OcrNoten} noten bevestigd ({(OcrNoten == 0 ? 0 : 100 * LeerNoten / OcrNoten)}%)",
    };
}

/// <summary>Wat toevoegen opleverde (POST /leerdata).</summary>
public sealed class LeerToevoegAntwoord
{
    [JsonPropertyName("nieuw")] public int Nieuw { get; set; }
    [JsonPropertyName("al_aanwezig")] public int AlAanwezig { get; set; }
    [JsonPropertyName("onbekend")] public List<string> Onbekend { get; set; } = [];
    [JsonPropertyName("uit_lijst")] public int UitLijst { get; set; }
    [JsonPropertyName("gepauzeerd")] public bool Gepauzeerd { get; set; }
}

/// <summary>De uitgelezen tab van één leervideo (GET /leerdata/{id}).</summary>
public sealed class LeerVideoDetail
{
    [JsonPropertyName("video_id")] public string VideoId { get; set; } = "";
    [JsonPropertyName("alphatex")] public string AlphaTex { get; set; } = "";
    [JsonPropertyName("duur_s")] public double DuurS { get; set; }
    [JsonPropertyName("tab_kolommen")] public List<TabKolom> Kolommen { get; set; } = [];
    [JsonPropertyName("beat_kolommen")] public List<List<int?>> BeatKolommen { get; set; } = [];
}

/// <summary>Hoe ver het tijdelijk afspeelbaar maken van een leervideo is (GET/POST /leerdata/{id}/afspelen).</summary>
public sealed class LeerAfspeelStatus
{
    /// <summary>niet, bezig, klaar of mislukt.</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "niet";
    [JsonPropertyName("stap")] public string Stap { get; set; } = "";
    [JsonPropertyName("bestanden")] public Dictionary<string, string> Bestanden { get; set; } = [];
    [JsonPropertyName("fout")] public string? Fout { get; set; }
}

/// <summary>Het snaarkeuze-model en een lopende training (GET /model).</summary>
public sealed class ModelStatus
{
    [JsonPropertyName("bestaat")] public bool Bestaat { get; set; }
    [JsonPropertyName("getraind_op")] public DateTime? GetraindOp { get; set; }
    [JsonPropertyName("info")] public ModelInfo Info { get; set; } = new();
    [JsonPropertyName("training")] public ModelTraining Training { get; set; } = new();
}

public sealed class ModelInfo
{
    [JsonPropertyName("videos")] public int Videos { get; set; }
    [JsonPropertyName("songs")] public int? Songs { get; set; }
    [JsonPropertyName("noten")] public int Noten { get; set; }
    [JsonPropertyName("controle_videos")] public int ControleVideos { get; set; }
    [JsonPropertyName("zonder_model")] public double ZonderModel { get; set; }
    [JsonPropertyName("met_model")] public double MetModel { get; set; }
}

public sealed class ModelTraining
{
    [JsonPropertyName("bezig")] public bool Bezig { get; set; }
    [JsonPropertyName("stap")] public string Stap { get; set; } = "";
    [JsonPropertyName("voortgang")] public double Voortgang { get; set; }
    [JsonPropertyName("fout")] public string? Fout { get; set; }
}
