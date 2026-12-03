using System.Text.Json.Serialization;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// Wat er gegenereerd moet worden - spiegelt Opdracht in service.py
/// (D:\Repos\JabaSoft.ImageFunn\ImageFunn.Image). Overgenomen uit de oude ImageFunn-app.
/// </summary>
public sealed class BeeldOpdracht
{
    [JsonPropertyName("prompt")]
    public string Prompt { get; set; } = string.Empty;

    [JsonPropertyName("negatief")]
    public string Negatief { get; set; } = string.Empty;

    [JsonPropertyName("breedte")]
    public int Breedte { get; set; } = 1024;

    [JsonPropertyName("hoogte")]
    public int Hoogte { get; set; } = 1024;

    /// <summary>Null = het standaardaantal van het model.</summary>
    [JsonPropertyName("stappen")]
    public int? Stappen { get; set; }

    /// <summary>Null = willekeurig; dezelfde seed met dezelfde prompt geeft hetzelfde beeld.</summary>
    [JsonPropertyName("seed")]
    public int? Seed { get; set; }

    /// <summary>"beeld", "film", "sleutelbeelden" of "cast". Video's maakt de Brug zelf via de broker (zie <see cref="VideoScherm"/>).</summary>
    [JsonPropertyName("soort")]
    public string Soort { get; set; } = "beeld";

    /// <summary>Bij bijsturen of vergroten: het beeld waar het om gaat.</summary>
    [JsonPropertyName("bron_beeld")]
    public string? BronBeeld { get; set; }

    /// <summary>Bij een film: "snel" (4-stappen-LoRA, 2+2) of "goed" (hoge ruis zonder LoRA met guidance, 3+3). Videomodel is altijd Wan 2.2 A14B via ComfyUI.</summary>
    [JsonPropertyName("kwaliteit")]
    public string Kwaliteit { get; set; } = "snel";

    /// <summary>Bij een film: alleen de voorvertoning van de scènes (fase 1). Een volgende opdracht maakt ze af vanaf dezelfde tussenstand.</summary>
    [JsonPropertyName("alleen_voorvertoning")]
    public bool AlleenVoorvertoning { get; set; }

    /// <summary>Tussenbeelden (RIFE) maal dit aantal; 1 = geen, 2 = vloeiend (32 per seconde).</summary>
    [JsonPropertyName("tussenbeelden")]
    public int Tussenbeelden { get; set; } = 2;

    /// <summary>In de modus sleutelbeelden: elke scène loopt naar het sleutelbeeld van de volgende.</summary>
    [JsonPropertyName("naar_volgend")]
    public bool NaarVolgend { get; set; } = true;

    /// <summary>"juggernaut", "realvis", "cyberrealistic", "pony", "flux", "zimage" of "fluxdev"; leeg = de standaard van de service. Geldt voor beelden, sleutelbeelden, cast en bijsturen (bijsturen kan niet met FLUX.1-schnell en gaat dan met RealVisXL).</summary>
    [JsonPropertyName("beeldmodel")]
    public string Beeldmodel { get; set; } = string.Empty;

    /// <summary>De scènes van een film - alleen bij soort "film".</summary>
    [JsonPropertyName("scenes")]
    public List<FilmScene> Scenes { get; set; } = [];

    /// <summary>"doorlopend" (elke scène begint op het laatste beeld van de vorige) of "sleutelbeelden" (elke scène een eigen beeld).</summary>
    [JsonPropertyName("modus")]
    public string Modus { get; set; } = "sleutelbeelden";

    /// <summary>"hard" of "zacht" (korte overvloeiing) tussen de scènes.</summary>
    [JsonPropertyName("overgang")]
    public string Overgang { get; set; } = "zacht";

    /// <summary>Stijl en personagebeschrijving die vóór elk sleutelbeeld komt, zodat de film samenhangt.</summary>
    [JsonPropertyName("stijl")]
    public string Stijl { get; set; } = string.Empty;

    /// <summary>Pad naar een eigen voorbeeldbeeld waar alle sleutelbeelden op moeten lijken (zelfde personages).</summary>
    [JsonPropertyName("referentie")]
    public string? Referentie { get; set; }

    /// <summary>Of anders: het sleutelbeeld van scène 1 als voorbeeld voor de rest.</summary>
    [JsonPropertyName("eerste_als_referentie")]
    public bool EersteAlsReferentie { get; set; }

    /// <summary>0..1: hoe sterk een nieuw beeld op het voorbeeld moet lijken.</summary>
    [JsonPropertyName("referentie_sterkte")]
    public double ReferentieSterkte { get; set; } = 0.45;

    /// <summary>De spelers en plekken met hun referentiebeeld - bij soort "cast" om die beelden te maken.</summary>
    [JsonPropertyName("cast")]
    public List<CastItem> Cast { get; set; } = [];

    /// <summary>Hoe sterk een speler uit de cast op zijn referentiebeeld moet lijken (0..1).</summary>
    [JsonPropertyName("speler_sterkte")]
    public double SpelerSterkte { get; set; } = 0.5;

    /// <summary>Hoe sterk een plek op zijn referentiebeeld moet lijken (0..1).</summary>
    [JsonPropertyName("plek_sterkte")]
    public double PlekSterkte { get; set; } = 0.4;

    /// <summary>Hoe sterk een belangrijk voorwerp op zijn referentiebeeld moet lijken (0..1).</summary>
    [JsonPropertyName("voorwerp_sterkte")]
    public double VoorwerpSterkte { get; set; } = 0.35;

    /// <summary>Bij bijsturen (soort "beeld" met <see cref="BronBeeld"/>): een zwart-wit masker, waarbij wit het gebied is dat mag veranderen. Leeg = het hele beeld.</summary>
    [JsonPropertyName("masker")]
    public string? Masker { get; set; }

    /// <summary>Bij bijsturen: hoeveel er mag veranderen, 0,05 (bijna niets) tot 1 (alles).</summary>
    [JsonPropertyName("sterkte")]
    public double Sterkte { get; set; } = 0.5;

    /// <summary>Soort "beeld" met <see cref="BronBeeld"/>: het beeld 2× vergroten (Real-ESRGAN) in plaats van bijsturen.</summary>
    [JsonPropertyName("vergroot")]
    public bool Vergroot { get; set; }
}

/// <summary>Een speler of plek in de cast van een film - spiegelt service.py's CastItem.</summary>
public sealed class CastItem
{
    [JsonPropertyName("naam")]
    public string Naam { get; set; } = string.Empty;

    /// <summary>"speler", "plek" of "voorwerp".</summary>
    [JsonPropertyName("soort")]
    public string Soort { get; set; } = "speler";

    /// <summary>Omschrijving in gewone taal - voor jou. De service ziet dit veld niet.</summary>
    [JsonPropertyName("beschrijving")]
    public string Beschrijving { get; set; } = string.Empty;

    /// <summary>Engelse omschrijving om het referentiebeeld van te maken.</summary>
    [JsonPropertyName("beeld")]
    public string Beeld { get; set; } = string.Empty;

    /// <summary>Het gemaakte referentiebeeld (png).</summary>
    [JsonPropertyName("referentie")]
    public string? Referentie { get; set; }

    [JsonPropertyName("opnieuw")]
    public bool Opnieuw { get; set; }
}

/// <summary>Eén scène van een film - spiegelt service.py's Scene.</summary>
public sealed class FilmScene
{
    [JsonPropertyName("titel")]
    public string Titel { get; set; } = string.Empty;

    /// <summary>Wat er gebeurt, in gewone taal (Nederlands) - voor jou.</summary>
    [JsonPropertyName("gebeurt")]
    public string Gebeurt { get; set; } = string.Empty;

    /// <summary>Engelse omschrijving van het eerste beeld - voor het beeldmodel.</summary>
    [JsonPropertyName("beeld")]
    public string Beeld { get; set; } = string.Empty;

    /// <summary>Engelse omschrijving van de beweging en de camera - voor het videomodel.</summary>
    [JsonPropertyName("beweging")]
    public string Beweging { get; set; } = string.Empty;

    [JsonPropertyName("seconden")]
    public int Seconden { get; set; } = 4;

    /// <summary>De al gemaakte scène (mp4); is die er, dan wordt hij hergebruikt in plaats van opnieuw gemaakt.</summary>
    [JsonPropertyName("bestand")]
    public string? Bestand { get; set; }

    /// <summary>"wachtend" | "bezig" | "voorvertoning" | "klaar" | "mislukt".</summary>
    [JsonPropertyName("status")]
    public string Status { get; set; } = "wachtend";

    /// <summary>Null = de service kiest er een (en zet hem hier terug). Opnieuw maken met een andere uitkomst: leegmaken.</summary>
    [JsonPropertyName("seed")]
    public int? Seed { get; set; }

    /// <summary>De voorvertoning (fase 1, mp4): dezelfde beweging en hetzelfde kader als de afgemaakte scène, nog grof.</summary>
    [JsonPropertyName("voorvertoning")]
    public string? Voorvertoning { get; set; }

    /// <summary>De tussenstand (.latent) waarmee fase 2 precies deze voorvertoning afmaakt.</summary>
    [JsonPropertyName("tussenstand")]
    public string? Tussenstand { get; set; }

    /// <summary>Waarmee de tussenstand gemaakt is; de service maakt hem opnieuw als er sindsdien iets veranderd is.</summary>
    [JsonPropertyName("vingerafdruk")]
    public string? Vingerafdruk { get; set; }

    /// <summary>0..1: hoever het animeren van deze scène is.</summary>
    [JsonPropertyName("voortgang")]
    public double Voortgang { get; set; }

    /// <summary>Het beeld waarmee deze scène begint (sleutelbeeld of laatste beeld van de vorige scène).</summary>
    [JsonPropertyName("sleutel")]
    public string? Sleutel { get; set; }

    /// <summary>Alleen bij het maken van sleutelbeelden: dit beeld opnieuw maken.</summary>
    [JsonPropertyName("opnieuw")]
    public bool Opnieuw { get; set; }

    /// <summary>Namen van de spelers uit de cast die in deze scène voorkomen.</summary>
    [JsonPropertyName("spelers")]
    public List<string> Spelers { get; set; } = [];

    /// <summary>Naam van de plek uit de cast waar deze scène speelt.</summary>
    [JsonPropertyName("plek")]
    public string? Plek { get; set; }

    /// <summary>Namen van de belangrijke voorwerpen uit de cast in deze scène. Alleen het eerste krijgt een eigen voorbeeldbeeld.</summary>
    [JsonPropertyName("voorwerpen")]
    public List<string> Voorwerpen { get; set; } = [];

    /// <summary>De referentiebeelden van de spelers - de app zet deze in vlak voor het versturen.</summary>
    [JsonPropertyName("speler_refs")]
    public List<string> SpelerRefs { get; set; } = [];

    /// <summary>Het referentiebeeld van de plek - de app zet dit in vlak voor het versturen.</summary>
    [JsonPropertyName("plek_ref")]
    public string? PlekRef { get; set; }

    /// <summary>Het referentiebeeld van het voorwerp - de app zet dit in vlak voor het versturen.</summary>
    [JsonPropertyName("voorwerp_ref")]
    public string? VoorwerpRef { get; set; }
}

/// <summary>De stand van één taak bij de beeldservice - spiegelt service.py's Taak.als_dict().</summary>
public sealed class BeeldJobStatus
{
    [JsonPropertyName("job_id")]
    public string JobId { get; set; } = string.Empty;

    [JsonPropertyName("prompt")]
    public string Prompt { get; set; } = string.Empty;

    [JsonPropertyName("gemaakt_op")]
    public DateTimeOffset GemaaktOp { get; set; }

    /// <summary>"wachtend" | "bezig" | "klaar" | "mislukt" - zie service.py's Status.</summary>
    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("stap")]
    public string Stap { get; set; } = string.Empty;

    /// <summary>0..1, alleen tijdens het genereren zelf.</summary>
    [JsonPropertyName("voortgang")]
    public double Voortgang { get; set; }

    /// <summary>Pad naar de PNG zodra de taak klaar is.</summary>
    [JsonPropertyName("bestand")]
    public string? Bestand { get; set; }

    [JsonPropertyName("breedte")]
    public int Breedte { get; set; }

    [JsonPropertyName("hoogte")]
    public int Hoogte { get; set; }

    [JsonPropertyName("seed")]
    public int? Seed { get; set; }

    [JsonPropertyName("soort")]
    public string Soort { get; set; } = "beeld";

    [JsonPropertyName("bron_beeld")]
    public string? BronBeeld { get; set; }

    /// <summary>"comfy_a14b"; oude video's kunnen nog "wan" of "wan_snel" (Wan 2.2 5B) noemen.</summary>
    [JsonPropertyName("videomodel")]
    public string Videomodel { get; set; } = string.Empty;

    [JsonPropertyName("kwaliteit")]
    public string Kwaliteit { get; set; } = "snel";

    [JsonPropertyName("beeldmodel")]
    public string Beeldmodel { get; set; } = string.Empty;

    [JsonPropertyName("scenes")]
    public List<FilmScene> Scenes { get; set; } = [];

    [JsonPropertyName("modus")]
    public string Modus { get; set; } = string.Empty;

    [JsonPropertyName("overgang")]
    public string Overgang { get; set; } = string.Empty;

    [JsonPropertyName("stijl")]
    public string Stijl { get; set; } = string.Empty;

    [JsonPropertyName("cast")]
    public List<CastItem> Cast { get; set; } = [];

    /// <summary>Bij een film: "sleutelbeelden" | "model" | "scenes" | "voorvertoning" | "samenvoegen" | "klaar".</summary>
    [JsonPropertyName("fase")]
    public string Fase { get; set; } = string.Empty;

    [JsonPropertyName("foutmelding")]
    public string? Foutmelding { get; set; }

    public bool IsKlaar => Status == "klaar";

    public bool IsMislukt => Status == "mislukt";

    /// <summary>Wat er op het scherm komt als de taak niet gelukt is; zelf stoppen is geen fout.</summary>
    public string Eindmelding => Foutmelding == "Gestopt." ? "Gestopt." : $"Mislukt: {Foutmelding}";
}

/// <summary>Antwoord van /health.</summary>
public sealed class BeeldServiceGezondheid
{
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("model_geladen")]
    public bool ModelGeladen { get; set; }

    /// <summary>Welk beeldmodel er nu geladen is.</summary>
    [JsonPropertyName("beeld_model")]
    public string BeeldModel { get; set; } = string.Empty;

    /// <summary>Null zolang PyTorch nog niet geladen is: dan is het nog niet bekend.</summary>
    [JsonPropertyName("cuda")]
    public bool? Cuda { get; set; }

    [JsonPropertyName("gpu")]
    public string? Gpu { get; set; }
}
