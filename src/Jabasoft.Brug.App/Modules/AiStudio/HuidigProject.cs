using Jabasoft.Brug.App.Layout;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>
/// Welk Visual Studio-project er in AI Studio open staat: één plek voor alle schermen. Project, Afhankelijkheden,
/// Zoeken en Assistent luisteren naar <see cref="Gewijzigd"/>; kies je een ander project of lees je het opnieuw in,
/// dan is er één melding en verversen ze allemaal zichzelf. De keuze staat in de voorkeuren van de Brug.
/// Overgenomen uit de oude AI Studio.
/// </summary>
public static class HuidigProject
{
    public const string Voorkeur = "AiStudio.Project";

    /// <summary>Er is een ander project gekozen, of hetzelfde moet opnieuw ingelezen worden. Kijk zelf naar <see cref="Pad"/>.</summary>
    public static event EventHandler? Gewijzigd;

    /// <summary>Het .sln-, .slnx- of .csproj-bestand dat nu open staat, of leeg.</summary>
    public static string Pad { get; private set; } = Voorkeuren.Lees(Voorkeur);

    /// <summary>Een ander project gekozen: onthouden en iedereen die meekijkt op de hoogte brengen.</summary>
    public static void Kies(string pad)
    {
        Pad = pad ?? "";
        Voorkeuren.Bewaar(Voorkeur, Pad);
        App.AppLog.Schrijf("aistudio", $"Project gekozen: {Pad}");
        Gewijzigd?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Hetzelfde project opnieuw inlezen: op schijf kan van alles veranderd zijn.</summary>
    public static void Herlees()
    {
        if (!string.IsNullOrWhiteSpace(Pad))
        {
            Gewijzigd?.Invoke(null, EventArgs.Empty);
        }
    }
}
