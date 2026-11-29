using Jabasoft.Brug.App.Diensten;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Jabasoft.Brug.App.Regios.Footer;

/// <summary>De footer met statuspillen; zie Statusbalk.xaml.</summary>
public sealed partial class Statusbalk : UserControl
{
    public Statusbalk()
    {
        InitializeComponent();
        VersieTekst.Text = $"JABASOFT.BRUG  {App.Versie}";

        // Dezelfde afstand tussen de pillen als overal (Instellingen › Indeling).
        void ZetRuimte() => Pillen.ColumnSpacing = Layout.Ruimte.Waarde;
        void RuimteGewijzigd(object? s, EventArgs e) => DispatcherQueue.TryEnqueue(ZetRuimte);
        ZetRuimte();
        Loaded += (_, _) => Layout.Ruimte.Gewijzigd += RuimteGewijzigd;
        Unloaded += (_, _) => Layout.Ruimte.Gewijzigd -= RuimteGewijzigd;

        ToonBroker(App.Broker.Toestand);
        App.Broker.Gewijzigd += (_, toestand) => DispatcherQueue.TryEnqueue(() => ToonBroker(toestand));

        App.Meter.Gemeten += (_, meting) => DispatcherQueue.TryEnqueue(() => ToonMeting(meting));
    }

    /// <summary>CPU, RAM en VRAM, uit dezelfde meter als het systeemblok in de header.</summary>
    private void ToonMeting(Systeemmeting meting)
    {
        CpuTekst.Text = $"CPU  {Weergave.Procent(meting.CpuProcent)}";
        RamTekst.Text = $"RAM  {Weergave.Gb(meting.RamGebruikt)} / {Weergave.Gb(meting.RamTotaal)} GB";
        VramTekst.Text = meting.EersteKaart is { } kaart
            ? $"VRAM  {Weergave.GbUitMiB(kaart.VramGebruiktMiB)} / {Weergave.GbUitMiB(kaart.VramTotaalMiB)} GB"
            : "VRAM  —";
    }

    /// <summary>SYSTEM HEALTH volgt voorlopig alleen de broker; in fase 2 komen database, AI-server en modellen erbij.</summary>
    private void ToonBroker(Brokertoestand toestand)
    {
        var (kleur, tekst) = toestand switch
        {
            Brokertoestand.Online => ("HealthOkBrush", "SYSTEM HEALTH  ·  BROKER ONLINE"),
            Brokertoestand.Starten => ("HealthBusyBrush", "SYSTEM HEALTH  ·  BROKER START…"),
            Brokertoestand.Offline => ("HealthErrorBrush", "SYSTEM HEALTH  ·  BROKER OFFLINE"),
            _ => ("AccentForegroundBrush", "SYSTEM HEALTH  —"),
        };

        HealthBolletje.Fill = (Brush)Application.Current.Resources[kleur];
        HealthTekst.Text = tekst;
    }
}
