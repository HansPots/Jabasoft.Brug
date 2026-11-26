using System.Diagnostics;

namespace Jabasoft.Brug.App.Diensten;

/// <summary>Welke processen op een TCP-poort luisteren: om een service van eerder (oude code, oude app) te kunnen stoppen.</summary>
public static class Poorten
{
    public static IReadOnlyList<int> ProcessenOp(int poort)
    {
        try
        {
            using var netstat = Process.Start(new ProcessStartInfo
            {
                FileName = "netstat.exe",
                Arguments = "-ano -p tcp",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
            });
            var uitvoer = netstat?.StandardOutput.ReadToEnd() ?? "";
            netstat?.WaitForExit(5000);
            return uitvoer.Split('\n')
                .Select(r => r.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Where(d => d.Length >= 5 && d[1].EndsWith($":{poort}", StringComparison.Ordinal) && d[3] == "LISTENING")
                .Select(d => int.TryParse(d[4], out var pid) ? pid : 0)
                .Where(pid => pid > 0)
                .Distinct()
                .ToList();
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>Stopt alles wat op deze poort luistert (met onderliggende processen).</summary>
    public static void Stop(int poort)
    {
        foreach (var pid in ProcessenOp(poort))
        {
            try
            {
                using var proces = Process.GetProcessById(pid);
                proces.Kill(entireProcessTree: true);
            }
            catch (Exception)
            {
                // Al weg of geen rechten.
            }
        }
    }
}
