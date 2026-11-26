using System.Diagnostics;

namespace Jabasoft.Brug.App.Modules.AiStudio.Analyse;

/// <summary>
/// Wat er voor het TOEPASSEN van een codevoorstel gebeurt: nooit zomaar
/// naar schijf schrijven zonder dat er een weg terug is.
///
/// Staat het bestand onder git, dan is git het vangnet - git kent het al,
/// dus hier wordt alleen gewaarschuwd als er AL ongecommitte wijzigingen op
/// staan (overschrijven zou dat werk dan meenemen). Staat het er niet
/// onder - de tool analyseert ook projecten buiten deze familie, en die
/// zijn niet per se een git-repo - dan is een tijdgestempelde kopie
/// naast het origineel het enige vangnet dat er is.
/// </summary>
public sealed record VangnetUitslag(bool IsGitRepo, string? GitWaarschuwing, string? BackupPad);

public static class Schrijfvangnet
{
    /// <summary>Moet vóór het schrijven aangeroepen worden - maakt zo nodig meteen de reservekopie.</summary>
    public static VangnetUitslag VoorToepassen(string bestandsPad)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bestandsPad);

        var gitRoot = ZoekGitRoot(Path.GetDirectoryName(bestandsPad));

        if (gitRoot is not null)
        {
            return new VangnetUitslag(true, GitStatusVoorBestand(gitRoot, bestandsPad), null);
        }

        return new VangnetUitslag(false, null, MaakBackup(bestandsPad));
    }

    /// <summary>Loopt van de map van het bestand omhoog tot de eerste .git-map, of tot de schijf op is.</summary>
    private static string? ZoekGitRoot(string? map)
    {
        while (!string.IsNullOrEmpty(map))
        {
            if (Directory.Exists(Path.Combine(map, ".git")))
            {
                return map;
            }

            map = Path.GetDirectoryName(map);
        }

        return null;
    }

    /// <summary>
    /// De git-status van dit ene bestand, of null als het schoon is (of git
    /// niet aanroepbaar was - dan is er gewoon niets te waarschuwen).
    /// </summary>
    private static string? GitStatusVoorBestand(string gitRoot, string bestandsPad)
    {
        try
        {
            var relatief = Path.GetRelativePath(gitRoot, bestandsPad);

            var start = new ProcessStartInfo("git", $"status --porcelain -- \"{relatief}\"")
            {
                WorkingDirectory = gitRoot,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using var proces = Process.Start(start);

            if (proces is null)
            {
                return null;
            }

            var uitvoer = proces.StandardOutput.ReadToEnd();
            proces.WaitForExit(2000);

            return string.IsNullOrWhiteSpace(uitvoer) ? null : uitvoer.Trim();
        }
        catch (Exception fout) when (fout is System.ComponentModel.Win32Exception or IOException)
        {
            // Geen git op dit systeem aanroepbaar, of iets anders mis - dan
            // is er niets te waarschuwen. De backup-tak hierboven is er
            // niet voor niets: dit is het BESTE-effort vangnet, geen
            // garantie.
            return null;
        }
    }

    /// <summary>Een tijdgestempelde kopie naast het origineel - lukt dat niet, dan komt er null terug en weet CodevoorstelScherm dat er geen vangnet is.</summary>
    private static string? MaakBackup(string bestandsPad)
    {
        var backupPad = $"{bestandsPad}.{DateTime.Now:yyyyMMdd-HHmmss}.bak";

        try
        {
            File.Copy(bestandsPad, backupPad, overwrite: false);
            return backupPad;
        }
        catch (Exception fout) when (fout is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
