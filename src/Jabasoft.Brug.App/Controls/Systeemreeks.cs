using Jabasoft.Brug.App.Diensten;
using Microsoft.UI.Xaml.Media;

namespace Jabasoft.Brug.App.Controls;

/// <summary>
/// De vier live metingen zoals Taakbeheer &gt; Prestaties ze toont: Processor, Geheugen, GPU en VRAM (in die volgorde). Op één plek,
/// zodat het systeemblok in de header en Broker &gt; Systeem dezelfde namen, kleuren, schalen en teksten gebruiken.
/// </summary>
public sealed record Systeemreeks(
    string Naam,
    string Hex,
    Func<Systeemmeting, double> Waarde,
    Func<Systeemmeting, double> Maximum,
    Func<Systeemmeting, string> Tekst,
    string Uitleg)
{
    public static IReadOnlyList<Systeemreeks> Alle { get; } =
    [
        new("Processor", "#FF9900",
            m => m.CpuProcent,
            _ => 100,
            m => m.KlokGHz is { } ghz ? $"{Weergave.Procent(m.CpuProcent)} · {Weergave.Ghz(ghz)}" : Weergave.Procent(m.CpuProcent),
            "% gebruik"),
        new("Geheugen", "#9999CC",
            m => m.RamGebruikt / 1024d / 1024 / 1024,
            m => m.RamTotaal / 1024d / 1024 / 1024,
            m => m.RamTotaal > 0
                ? $"{Weergave.Gb(m.RamGebruikt)} / {Weergave.Gb(m.RamTotaal)} GB ({Weergave.Procent(100d * m.RamGebruikt / m.RamTotaal)})"
                : "—",
            "GB in gebruik"),
        new("GPU", "#CC6666",
            m => m.EersteKaart?.BelastingProcent ?? 0,
            _ => 100,
            m => m.EersteKaart is { } k ? $"{Weergave.Procent(k.BelastingProcent)} · {Math.Round(k.TemperatuurC):0} °C" : "geen NVIDIA-kaart",
            "% gebruik"),
        new("VRAM", "#FFCC99",
            m => (m.EersteKaart?.VramGebruiktMiB ?? 0) / 1024d,
            m => (m.EersteKaart?.VramTotaalMiB ?? 0) / 1024d,
            m => m.EersteKaart is { VramTotaalMiB: > 0 } k
                ? $"{Weergave.GbUitMiB(k.VramGebruiktMiB)} / {Weergave.GbUitMiB(k.VramTotaalMiB)} GB ({Weergave.Procent(100d * k.VramGebruiktMiB / k.VramTotaalMiB)})"
                : "—",
            "GB videogeheugen in gebruik"),
    ];

    public Brush Kleur() => new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(
        0xFF,
        Convert.ToByte(Hex[1..3], 16),
        Convert.ToByte(Hex[3..5], 16),
        Convert.ToByte(Hex[5..7], 16)));

    /// <summary>Zet de grafiek op de geschiedenis: de waarden en de schaal van de laatste meting.</summary>
    public void Vul(Livegrafiek grafiek, IReadOnlyList<Systeemmeting> geschiedenis)
    {
        if (geschiedenis.Count == 0)
        {
            return;
        }

        grafiek.Maximum = Maximum(geschiedenis[^1]);
        grafiek.Toon([.. geschiedenis.Select(Waarde)]);
    }
}
