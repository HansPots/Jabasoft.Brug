namespace Jabasoft.Brug.App.Layout;

/// <summary>
/// De ene instelbare ruimte van de Brug (Instellingen › Indeling), zoals SPACING in de oude Jabasoft.App:
/// overal precies dezelfde afstand. Tussen de vijf regio's (header, menu, inhoud, actiebalk, footer), tussen de
/// blokken van een pagina (daar zitten ook de schuifgrepen), en tussen een regio en het eerste blok: de pagina
/// zelf heeft geen eigen rand meer, want het inhoudsvlak heeft dezelfde achtergrond als de schil. Bewaard in
/// voorkeuren.json; een wijziging is meteen overal te zien.
/// </summary>
public static class Ruimte
{
    public const double Basis = 12;
    public const double Max = 48;

    // Dezelfde sleutel als de vroegere regioruimte: wie die al had ingesteld, houdt zijn waarde.
    private const string Sleutel = "Brug.RuimteRegio";

    /// <summary>De ruimte is veranderd.</summary>
    public static event EventHandler? Gewijzigd;

    /// <summary>De afstand in pixels tussen alles: regio's, blokken, en regio en blok.</summary>
    public static double Waarde { get; private set; } = Lees();

    public static void Zet(double waarde)
    {
        Waarde = Math.Clamp(Math.Round(waarde), 0, Max);
        Voorkeuren.Bewaar(Sleutel, Waarde.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Gewijzigd?.Invoke(null, EventArgs.Empty);
    }

    private static double Lees() =>
        double.TryParse(Voorkeuren.Lees(Sleutel, ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var waarde)
            ? Math.Clamp(waarde, 0, Max)
            : Basis;
}
