using Jabasoft.Brug.App.Controls;
using Jabasoft.Brug.App.Diensten;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Paginas.Broker;

/// <summary>
/// Broker &gt; Systeem: hoe vol de pc zit, live, zoals Taakbeheer &gt; Prestaties. Bovenaan de band met de vier
/// waarden, daaronder vier blokken (twee bij twee): links Processor en GPU, rechts Geheugen en VRAM, elk met een grote grafiek over
/// de laatste 60 seconden en een tekstregel eronder.
///
/// De metingen doet App.Meter op de achtergrond (elke seconde, ook als deze pagina dicht is, en de laatste 60
/// bewaard). De pagina wacht dus nergens op: hij tekent meteen, met "Ophalen…" tot de eerste meting er is, en
/// tekent bij elke nieuwe meting de grafieken bij.
/// </summary>
public sealed class Systeem : BrokerPagina
{
    private readonly ContentControl _band = Layout.Blokkenraster.Plek();
    private readonly List<(Systeemreeks Reeks, Livegrafiek Grafiek, TextBlock Tekst, Controls.Paneel Paneel)> _blokken = [];
    private readonly string _processor = Processornaam();

    public Systeem()
    {
        var plekken = new List<FrameworkElement>();
        foreach (var reeks in Systeemreeks.Alle)
        {
            var grafiek = new Livegrafiek(reeks.Kleur()) { Hulplijnen = true, MinHeight = 80 };
            var tekst = Bouw.Tekst("Ophalen…");
            var onder = new Grid();
            onder.Children.Add(tekst);
            onder.Children.Add(new TextBlock
            {
                Text = $"{reeks.Uitleg} · 60 seconden",
                HorizontalAlignment = HorizontalAlignment.Right,
                FontSize = Bouw.Maat("FontSizeSmall"),
                Foreground = Bouw.Kleur("TextMutedBrush"),
                VerticalAlignment = VerticalAlignment.Center,
            });

            var paneel = Bouw.Paneel(reeks.Naam, Layout.Blokkenraster.Vul((grafiek, true), (onder, false)));
            _blokken.Add((reeks, grafiek, tekst, paneel));
            plekken.Add(paneel);
        }

        _band.Content = Bouw.Band(Systeemreeks.Alle.Select(r => (r.Naam, "Ophalen…")).ToArray());
        ZetIndeling(_band, new Layout.Blokkenraster("broker.systeem",
            Layout.Blokkenraster.Rest(1, Layout.Blokkenraster.Deel(plekken[0]), Layout.Blokkenraster.Deel(plekken[2])),
            Layout.Blokkenraster.Rest(1, Layout.Blokkenraster.Deel(plekken[1]), Layout.Blokkenraster.Deel(plekken[3]))));

        void Gemeten(object? s, Systeemmeting m) => DispatcherQueue.TryEnqueue(Teken);
        Loaded += (_, _) => App.Meter.Gemeten += Gemeten;
        Unloaded += (_, _) => App.Meter.Gemeten -= Gemeten;
    }

    /// <summary>Bij openen en met de verversknop: meteen tekenen wat de meter al heeft.</summary>
    protected override Task LaadAsync()
    {
        Teken();
        return Task.CompletedTask;
    }

    private void Teken()
    {
        var geschiedenis = App.Meter.Geschiedenis();
        if (geschiedenis.Count == 0)
        {
            return;
        }

        var laatste = geschiedenis[^1];
        _band.Content = Bouw.Band(_blokken.Select(b => (b.Reeks.Naam, Kort(b.Reeks, laatste))).ToArray());

        foreach (var (reeks, grafiek, tekst, paneel) in _blokken)
        {
            reeks.Vul(grafiek, geschiedenis);
            tekst.Text = reeks.Tekst(laatste);
            var rechts = reeks.Naam switch
            {
                "Processor" => _processor,
                "GPU" or "VRAM" => laatste.EersteKaart?.Naam.Replace("NVIDIA GeForce ", string.Empty, StringComparison.Ordinal) ?? "",
                _ => "",
            };
            paneel.Rechts = rechts.ToUpper(Bouw.Nl);
        }
    }

    /// <summary>De waarde in de band: kort, zonder de tweede helft (klok, temperatuur, percentage).</summary>
    private static string Kort(Systeemreeks reeks, Systeemmeting meting)
    {
        var tekst = reeks.Tekst(meting);
        var punt = tekst.IndexOf(" · ", StringComparison.Ordinal);
        if (punt > 0)
        {
            return tekst[..punt];
        }

        var haak = tekst.IndexOf(" (", StringComparison.Ordinal);
        return haak > 0 ? tekst[..haak] : tekst;
    }

    private static string Processornaam()
    {
        try
        {
            using var sleutel = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var naam = (sleutel?.GetValue("ProcessorNameString") as string)?.Trim() ?? "";
            return naam.Replace("Intel(R) Core(TM) ", string.Empty, StringComparison.Ordinal);
        }
        catch (Exception)
        {
            return "";
        }
    }
}
