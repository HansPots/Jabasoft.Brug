namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// Een keuze voor hoe de beelden eruitzien: een stuk Engelse stijltekst dat vóór de prompt komt, en
/// wat het model juist NIET moet maken. Het beeldmodel kiest zonder aanwijzing graag voor een getekende
/// look; "realistisch" vraagt daarom ook expliciet om geen tekening, schilderij of 3D-render.
/// </summary>
public sealed record Beeldstijl(string Tag, string Naam, string Prefix, string Negatief)
{
    private const string NietGetekend = "cartoon, illustration, drawing, painting, anime, cgi, 3d render, plastic, oversaturated, deformed, blurry, low quality, text, watermark";

    public static readonly IReadOnlyList<Beeldstijl> Alle =
    [
        new("realistisch", "Realistisch (foto)",
            "photorealistic, professional photograph, shot on a 35mm lens, natural lighting, realistic textures and proportions, sharp focus, high detail",
            NietGetekend),
        new("filmisch", "Filmisch",
            "cinematic film still, shot on 35mm anamorphic lens, dramatic realistic lighting, shallow depth of field, subtle film grain, high detail",
            NietGetekend),
        new("illustratie", "Illustratie",
            "detailed digital illustration, painterly, soft colours",
            "photo, blurry, low quality, text, watermark"),
        new("tekenfilm", "Tekenfilm / animatie",
            "stylized 3D animated movie look, soft studio lighting, appealing character design, high detail",
            "photo, realistic, blurry, low quality, text, watermark"),
        new("anime", "Anime",
            "anime style, high quality anime illustration, clean line art, vibrant cel shading, expressive eyes, detailed background",
            "photo, realistic, 3d render, blurry, low quality, bad anatomy, extra fingers, text, watermark"),
        new("manga", "Manga (zwart-wit)",
            "manga style, black and white manga panel, detailed ink line art, screentone shading, dynamic composition, high contrast",
            "photo, realistic, 3d render, colour, color, blurry, low quality, bad anatomy, extra fingers, text, watermark"),
        new("geen", "Geen (alleen mijn tekst)", string.Empty, "blurry, low quality, text, watermark"),
    ];

    public static Beeldstijl Van(string tag) => Alle.FirstOrDefault(s => s.Tag == tag) ?? Alle[0];

    /// <summary>Zet de stijltekst vóór de prompt, tenzij die er al in staat.</summary>
    public string MetStijl(string tekst)
    {
        if (Prefix.Length == 0 || tekst.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return tekst;
        }

        return string.IsNullOrWhiteSpace(tekst) ? Prefix : $"{Prefix}, {tekst}";
    }

    /// <summary>
    /// Zet de stijltekst áchter de omschrijving (tenzij die er al in staat). Voor Tekst naar beeld: RealVisXL en
    /// Juggernaut lezen maar 77 woorddelen, en zo valt bij een lange omschrijving de stijl weg in plaats van je eigen tekst.
    /// </summary>
    public string AchterTekst(string tekst)
    {
        if (Prefix.Length == 0 || tekst.Contains(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return tekst;
        }

        return string.IsNullOrWhiteSpace(tekst) ? Prefix : $"{tekst.TrimEnd().TrimEnd('.', ',')}, {Prefix}";
    }

    /// <summary>
    /// Haalt een eerder toegevoegde stijltekst (van welke stijl ook) uit <paramref name="tekst"/> en zet die van deze
    /// stijl erachter. Zo kun je van stijl wisselen zonder dat de oude stijltekst blijft staan. "Geen" haalt hem alleen weg.
    /// </summary>
    public string VervangAchter(string tekst)
    {
        foreach (var oud in Alle.Where(s => s.Prefix.Length > 0).OrderByDescending(s => s.Prefix.Length))
        {
            var plek = tekst.IndexOf(oud.Prefix, StringComparison.OrdinalIgnoreCase);
            if (plek >= 0)
            {
                tekst = (tekst[..plek].TrimEnd().TrimEnd(',') + " " + tekst[(plek + oud.Prefix.Length)..].TrimStart(',', ' ')).Trim();
            }
        }

        return AchterTekst(tekst);
    }

    /// <summary>
    /// Scheidt een eerder gemaakte prompt in de omschrijving en de stijltekst (een bekende stijl, waar die ook in staat);
    /// de stijltekst is leeg als er geen bekende in zit. Voor het terugzetten van een prompt uit de galerij.
    /// </summary>
    public static (string Omschrijving, string Stijltekst) Splits(string tekst)
    {
        foreach (var stijl in Alle.Where(s => s.Prefix.Length > 0).OrderByDescending(s => s.Prefix.Length))
        {
            var plek = tekst.IndexOf(stijl.Prefix, StringComparison.OrdinalIgnoreCase);
            if (plek >= 0)
            {
                var rest = (tekst[..plek].TrimEnd().TrimEnd(',') + " " + tekst[(plek + stijl.Prefix.Length)..].TrimStart(',', ' ')).Trim();
                return (rest, stijl.Prefix);
            }
        }

        return (tekst, "");
    }

    /// <summary>Zet de stijltekst achter de omschrijving (zonder dubbel als hij er al in staat); leeg stijltekst laat de omschrijving ongemoeid.</summary>
    public static string Samen(string omschrijving, string stijltekst)
    {
        omschrijving = omschrijving.Trim();
        stijltekst = stijltekst.Trim();
        if (stijltekst.Length == 0 || omschrijving.Contains(stijltekst, StringComparison.OrdinalIgnoreCase))
        {
            return omschrijving;
        }

        return omschrijving.Length == 0 ? stijltekst : $"{omschrijving.TrimEnd('.', ',')}, {stijltekst}";
    }

    /// <summary>De beeldstijlen die getekend zijn: daar zijn de fotomodellen (RealVisXL, Juggernaut) zwak in.</summary>
    public bool Getekend => Tag is "anime" or "manga" or "tekenfilm";

    /// <summary>Een tip als deze stijl slecht past bij het gekozen beeldmodel, anders leeg.</summary>
    public string Tip(string beeldmodel) =>
        Getekend && beeldmodel is "realvis" or "juggernaut" or "cyberrealistic"
            ? $"Tip: {Naam} lukt beter met Pony Diffusion XL of FLUX.1-schnell. RealVisXL, Juggernaut en CyberRealistic zijn op foto's getraind en trekken alles richting realistisch."
            : "";

    /// <summary>Vervangt een bekende stijltekst aan het begin van <paramref name="tekst"/> door die van deze stijl.</summary>
    public string Wissel(string tekst)
    {
        var oud = Alle.Where(s => s.Prefix.Length > 0 && tekst.StartsWith(s.Prefix, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(s => s.Prefix.Length)
            .FirstOrDefault();
        if (oud is null)
        {
            return tekst;
        }

        var rest = tekst[oud.Prefix.Length..].TrimStart(',', ' ');
        return Prefix.Length == 0 ? rest : (rest.Length == 0 ? Prefix : $"{Prefix}, {rest}");
    }
}
