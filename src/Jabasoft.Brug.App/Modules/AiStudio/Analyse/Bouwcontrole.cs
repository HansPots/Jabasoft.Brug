using System.Diagnostics;

namespace Jabasoft.Brug.App.Modules.AiStudio.Analyse;

/// <summary>Hoe de controlebouw afliep - CodevoorstelScherm handelt elke uitkomst anders af.</summary>
public enum BouwUitslagType
{
    Geslaagd,

    /// <summary>Bouwen lukte niet - de aanroeper hoort de wijziging terug te draaien.</summary>
    Mislukt,

    /// <summary>Binnen de tijd geen antwoord - geen reden om terug te draaien, wel om het zelf na te kijken.</summary>
    Timeout,

    /// <summary>dotnet kon niet eens gestart worden, of er is geen project om te bouwen.</summary>
    NietUitgevoerd,
}

public sealed record BouwUitslag(BouwUitslagType Type, string Uitvoer);

/// <summary>
/// Bouwt het geanalyseerde project na het toepassen van een codevoorstel -
/// het veiligheidsnet dat de vorige Blazor-poging miste: "vandaag wordt een
/// voorstel toegepast zonder build/test-check erna, zonder rollback"
/// (plan van de oude AI Studio). Faalt de bouw, dan weet CodevoorstelScherm dat het
/// bestand terug moet naar wat er stond.
///
/// Geen automatische git-commit vooraf, in afwijking van dat document: dat
/// zou de hele werkboom committen, ook wijzigingen die niets met dit
/// voorstel te maken hebben - een verrassing die de gebruiker niet
/// gevraagd heeft. Terugdraaien gebeurt in plaats daarvan met de
/// oorspronkelijke inhoud die het scherm toch al in het geheugen heeft
/// (zie Codevoorstelbestand.OudeInhoud) - dat werkt ook zonder git of bij een
/// bestand dat nog niet is toegevoegd.
/// </summary>
public static class Bouwcontrole
{
    /// <summary>Een controlebouw, geen volle CI-run - twee minuten is ruim voor een enkel project, en dit mag TOEPASSEN niet minutenlang blokkeren.</summary>
    private static readonly TimeSpan Tijdslimiet = TimeSpan.FromMinutes(2);

    /// <summary>Wat er nog getoond wordt van de bouwuitvoer - de rest is bijna altijd ruis vóór de eigenlijke fout.</summary>
    private const int MaxUitvoerlengte = 3000;

    /// <param name="maxUitvoer">Hoeveel van de uitvoer bewaard blijft (het staartstuk). De proefbouw wil alles - die haalt er zelf de foutregels uit, en een afgekapte eerste regel is dan een kapotte fout.</param>
    public static async Task<BouwUitslag> BouwAsync(string projectPad, int maxUitvoer = MaxUitvoerlengte)
    {
        if (string.IsNullOrWhiteSpace(projectPad) || !File.Exists(projectPad))
        {
            return new BouwUitslag(BouwUitslagType.NietUitgevoerd, string.Empty);
        }

        Process? proces;

        try
        {
            var start = new ProcessStartInfo("dotnet", $"build \"{projectPad}\" --nologo -v quiet")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            proces = Process.Start(start);
        }
        catch (Exception fout) when (fout is System.ComponentModel.Win32Exception or IOException)
        {
            return new BouwUitslag(BouwUitslagType.NietUitgevoerd, fout.Message);
        }

        if (proces is null)
        {
            return new BouwUitslag(BouwUitslagType.NietUitgevoerd, string.Empty);
        }

        using (proces)
        {
            // Allebei de stromen AL laten lezen terwijl we op het einde
            // wachten - niet erna, want een proces dat zijn uitvoerbuffer
            // vol schrijft blokkeert anders op elkaar (de klassieke
            // Process-valkuil).
            var uitvoerTaak = proces.StandardOutput.ReadToEndAsync();
            var foutenTaak = proces.StandardError.ReadToEndAsync();

            using var tijdslimiet = new CancellationTokenSource(Tijdslimiet);

            try
            {
                await proces.WaitForExitAsync(tijdslimiet.Token);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    proces.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // Was intussen toch al gestopt - niets meer aan te doen.
                }

                return new BouwUitslag(BouwUitslagType.Timeout, string.Empty);
            }

            var samen = string.Join(
                Environment.NewLine,
                new[] { await uitvoerTaak, await foutenTaak }.Where(stuk => !string.IsNullOrWhiteSpace(stuk)));

            if (samen.Length > maxUitvoer)
            {
                // De fout staat vrijwel altijd aan het EIND van dotnet build's
                // uitvoer, niet aan het begin - dus het staartstuk bewaren.
                samen = "…" + samen[^maxUitvoer..];
            }

            return new BouwUitslag(proces.ExitCode == 0 ? BouwUitslagType.Geslaagd : BouwUitslagType.Mislukt, samen);
        }
    }
}
