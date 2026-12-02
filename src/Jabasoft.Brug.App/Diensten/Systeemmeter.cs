using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Jabasoft.Brug.App.Diensten;

/// <summary>Een videokaart zoals nvidia-smi hem meldt.</summary>
public sealed record Videokaart(string Naam, long VramGebruiktMiB, long VramTotaalMiB, int BelastingProcent, double TemperatuurC);

/// <summary>Een meting van de pc. <paramref name="KlokGHz"/> is de huidige kloksnelheid zoals Taakbeheer hem toont (null als onbekend).</summary>
public sealed record Systeemmeting(double CpuProcent, long RamGebruikt, long RamTotaal, IReadOnlyList<Videokaart> Kaarten, double? KlokGHz = null)
{
    public Videokaart? EersteKaart => Kaarten.Count > 0 ? Kaarten[0] : null;
}

/// <summary>
/// Meet elke seconde CPU (met kloksnelheid), RAM en per videokaart VRAM,
/// belasting en temperatuur. Een meter voor de hele Brug: het systeemblok in
/// de header, de pillen in de footer en Broker &gt; Systeem lezen allemaal
/// <see cref="Gemeten"/>. De laatste <see cref="Bewaard"/> metingen blijven
/// bewaard (<see cref="Geschiedenis"/>), zodat de live grafieken meteen vol
/// staan als je ze opent.
///
/// Bronnen: CPU en RAM via kernel32 (zoals WindowsSystemStatsService in
/// Jabasoft.Base), de kloksnelheid via de Windows-teller "% Processor
/// Performance" maal de basisklok (zoals Taakbeheer), de videokaarten via
/// nvidia-smi (zit bij de NVIDIA-driver). nvidia-smi draait als één
/// doorlopend proces dat elke seconde een regel per kaart schrijft (-lms),
/// in plaats van elke seconde een nieuw proces. Alle kaarten worden gemeld,
/// zodat de RTX 3060 er straks vanzelf bij komt.
/// </summary>
public sealed class Systeemmeter : IDisposable
{
    /// <summary>Hoeveel metingen bewaard blijven: 60 seconden.</summary>
    public const int Bewaard = 60;

    private readonly CancellationTokenSource _stop = new();
    private readonly Queue<Systeemmeting> _geschiedenis = new();
    private readonly SortedDictionary<int, (Videokaart Kaart, DateTime Tijd)> _kaarten = [];
    private (ulong Idle, ulong Kernel, ulong User)? _vorigeCpu;
    private Klokteller? _klok;
    private Process? _smi;
    private Task? _lus;

    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(1);

    public Systeemmeting? Laatste { get; private set; }

    /// <summary>Nieuwe meting. Komt op een achtergronddraad.</summary>
    public event EventHandler<Systeemmeting>? Gemeten;

    /// <summary>De laatste metingen, oudste eerst (hooguit <see cref="Bewaard"/>).</summary>
    public IReadOnlyList<Systeemmeting> Geschiedenis()
    {
        lock (_geschiedenis)
        {
            return [.. _geschiedenis];
        }
    }

    public void Start()
    {
        if (_lus is not null)
        {
            return;
        }

        _ = Task.Run(() => KaartenLusAsync(_stop.Token));
        _lus = Task.Run(() => LusAsync(_stop.Token));
    }

    private async Task LusAsync(CancellationToken stop)
    {
        _klok = Klokteller.Maak();
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var (ramGebruikt, ramTotaal) = Ram();
                var meting = new Systeemmeting(Cpu(), ramGebruikt, ramTotaal, Kaarten(), _klok?.Lees());
                Laatste = meting;
                lock (_geschiedenis)
                {
                    _geschiedenis.Enqueue(meting);
                    while (_geschiedenis.Count > Bewaard)
                    {
                        _geschiedenis.Dequeue();
                    }
                }

                Gemeten?.Invoke(this, meting);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                // Een meting die mislukt slaan we over; de volgende komt zo.
            }

            try
            {
                await Task.Delay(Interval, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private double Cpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
        {
            return 0;
        }

        var nu = (Getal(idle), Getal(kernel), Getal(user));
        var vorige = _vorigeCpu;
        _vorigeCpu = nu;
        if (vorige is null)
        {
            return 0;
        }

        var stil = nu.Item1 - vorige.Value.Idle;
        // "kernel" bevat de stille tijd al.
        var totaal = (nu.Item2 - vorige.Value.Kernel) + (nu.Item3 - vorige.Value.User);
        return totaal == 0 ? 0 : Math.Clamp((double)(totaal - stil) / totaal * 100, 0, 100);
    }

    private static (long Gebruikt, long Totaal) Ram()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref status))
        {
            return (0, 0);
        }

        return ((long)(status.ullTotalPhys - status.ullAvailPhys), (long)status.ullTotalPhys);
    }

    /// <summary>De kaarten zoals nvidia-smi ze het laatst meldde; een kaart zonder regel in de laatste 5 s telt niet mee.</summary>
    private IReadOnlyList<Videokaart> Kaarten()
    {
        var grens = DateTime.UtcNow.AddSeconds(-5);
        lock (_kaarten)
        {
            return [.. _kaarten.Values.Where(k => k.Tijd >= grens).Select(k => k.Kaart)];
        }
    }

    /// <summary>
    /// Houdt één nvidia-smi draaiend dat elke seconde een regel per kaart schrijft. Stopt hij, dan start hij na 10 s
    /// opnieuw; is er geen nvidia-smi (geen NVIDIA-kaart), dan wordt het elke minuut opnieuw geprobeerd.
    /// </summary>
    private async Task KaartenLusAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var wacht = TimeSpan.FromSeconds(10);
            try
            {
                var info = new ProcessStartInfo("nvidia-smi",
                    $"--query-gpu=index,name,memory.used,memory.total,utilization.gpu,temperature.gpu --format=csv,noheader,nounits -lms {(int)Interval.TotalMilliseconds}")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };

                using var proces = Process.Start(info);
                if (proces is null)
                {
                    wacht = TimeSpan.FromMinutes(1);
                }
                else
                {
                    _smi = proces;
                    while (!stop.IsCancellationRequested && await proces.StandardOutput.ReadLineAsync(stop).ConfigureAwait(false) is { } regel)
                    {
                        Verwerk(regel);
                    }

                    if (!proces.HasExited)
                    {
                        proces.Kill();
                    }
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Geen nvidia-smi: geen NVIDIA-kaart of driver.
                wacht = TimeSpan.FromMinutes(1);
            }
            catch (Exception)
            {
                // nvidia-smi hing of viel om; straks opnieuw.
            }
            finally
            {
                _smi = null;
            }

            try
            {
                await Task.Delay(wacht, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void Verwerk(string regel)
    {
        var d = regel.Split(',', StringSplitOptions.TrimEntries);
        if (d.Length == 6
            && int.TryParse(d[0], out var index)
            && long.TryParse(d[2], out var gebruikt)
            && long.TryParse(d[3], out var totaal)
            && int.TryParse(d[4], out var belasting)
            && double.TryParse(d[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var temp))
        {
            lock (_kaarten)
            {
                _kaarten[index] = (new Videokaart(d[1], gebruikt, totaal, belasting, temp), DateTime.UtcNow);
            }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            if (_smi is { HasExited: false } smi)
            {
                smi.Kill();
            }
        }
        catch (Exception)
        {
            // Al weg.
        }

        _klok?.Dispose();
        _stop.Dispose();
    }

    private static ulong Getal(System.Runtime.InteropServices.ComTypes.FILETIME t) => ((ulong)(uint)t.dwHighDateTime << 32) | (uint)t.dwLowDateTime;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out System.Runtime.InteropServices.ComTypes.FILETIME idle, out System.Runtime.InteropServices.ComTypes.FILETIME kernel, out System.Runtime.InteropServices.ComTypes.FILETIME user);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }
}

/// <summary>
/// De huidige kloksnelheid zoals Taakbeheer hem toont: de Windows-teller "% Processor Performance" (_Total) maal de
/// basisklok uit het register. Via pdh.dll, zodat er geen extra pakket nodig is. Geeft null tot de tweede meting
/// (een tempoteller heeft twee punten nodig) of als de teller er niet is.
/// </summary>
internal sealed class Klokteller : IDisposable
{
    private const uint PdhFmtDouble = 0x00000200;

    private readonly IntPtr _vraag;
    private readonly IntPtr _teller;
    private readonly double _basisMhz;

    private Klokteller(IntPtr vraag, IntPtr teller, double basisMhz) => (_vraag, _teller, _basisMhz) = (vraag, teller, basisMhz);

    public static Klokteller? Maak()
    {
        try
        {
            using var sleutel = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (sleutel?.GetValue("~MHz") is not int basis || basis <= 0)
            {
                return null;
            }

            if (PdhOpenQuery(null, IntPtr.Zero, out var vraag) != 0)
            {
                return null;
            }

            if (PdhAddEnglishCounter(vraag, @"\Processor Information(_Total)\% Processor Performance", IntPtr.Zero, out var teller) != 0)
            {
                PdhCloseQuery(vraag);
                return null;
            }

            PdhCollectQueryData(vraag);
            return new Klokteller(vraag, teller, basis);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>De kloksnelheid in GHz, of null als er (nog) geen waarde is.</summary>
    public double? Lees()
    {
        if (PdhCollectQueryData(_vraag) != 0
            || PdhGetFormattedCounterValue(_teller, PdhFmtDouble, IntPtr.Zero, out var waarde) != 0
            || waarde.CStatus != 0)
        {
            return null;
        }

        return _basisMhz * waarde.Waarde / 100 / 1000;
    }

    public void Dispose() => PdhCloseQuery(_vraag);

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhWaarde
    {
        public uint CStatus;
        public double Waarde;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? bron, IntPtr gebruiker, out IntPtr vraag);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounter(IntPtr vraag, string pad, IntPtr gebruiker, out IntPtr teller);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr vraag);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(IntPtr teller, uint formaat, IntPtr soort, out PdhWaarde waarde);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr vraag);
}

/// <summary>Getallen zoals de Brug ze toont (Nederlands: komma, punt voor duizendtallen).</summary>
public static class Weergave
{
    private static readonly CultureInfo Nl = CultureInfo.GetCultureInfo("nl-NL");

    public static string Gb(long bytes) => (bytes / 1024d / 1024 / 1024).ToString("0.0", Nl);

    public static string GbUitMiB(long mib) => (mib / 1024d).ToString("0.0", Nl);

    public static string Procent(double waarde) => $"{Math.Round(waarde):0} %";

    public static string Ghz(double ghz) => ghz.ToString("0.00", Nl) + " GHz";
}
