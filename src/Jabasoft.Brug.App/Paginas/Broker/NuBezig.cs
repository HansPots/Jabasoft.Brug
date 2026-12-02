using Jabasoft.Brug.App.Diensten;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Paginas.Broker;

/// <summary>
/// Broker &gt; Nu bezig: wat de broker op dit moment doet, elke seconde
/// bijgewerkt uit de wachtrij (GET /api/queue). Links wat loopt en wat
/// wacht, met het verloop van elke vraag en een knop om te annuleren;
/// rechts de videokaart en wat net klaar is. De gegevens komen van
/// App.Wachtrij, die de broker op de achtergrond volgt en afgeronde vragen
/// 5 minuten onthoudt - ook als dit scherm dicht was.
/// </summary>
public sealed class NuBezig : BrokerPagina
{
    // Het raster staat vast (één keer gebouwd), alleen de inhoud van de blokken wordt elke seconde vervangen:
    // zo blijven slepen en de scrollstand van elke lijst werken.
    private readonly ContentControl _band = Layout.Blokkenraster.Plek();
    private readonly ContentControl _lopend = Layout.Blokkenraster.Plek();
    private readonly ContentControl _wachtrij = Layout.Blokkenraster.Plek();
    private readonly ContentControl _gpu = Layout.Blokkenraster.Plek();
    private readonly ContentControl _klaar = Layout.Blokkenraster.Plek();
    private readonly Controls.Paneel _lopendPaneel;
    private readonly Controls.Paneel _wachtrijPaneel;
    private readonly Controls.Paneel _klaarPaneel;

    public NuBezig() : base(TimeSpan.FromSeconds(1))
    {
        _lopendPaneel = Bouw.Paneel("Lopend", Layout.Blokkenraster.Rol(_lopend));
        _wachtrijPaneel = Bouw.Paneel("Wachtrij", Layout.Blokkenraster.Rol(_wachtrij));
        _klaarPaneel = Bouw.Paneel("Net klaar", Layout.Blokkenraster.Rol(_klaar), "laatste 5 min");
        ZetIndeling(_band, new Layout.Blokkenraster("broker.nubezig",
            Layout.Blokkenraster.Rest(2, Layout.Blokkenraster.Deel(_lopendPaneel), Layout.Blokkenraster.Deel(_wachtrijPaneel)),
            Layout.Blokkenraster.Rest(1, Layout.Blokkenraster.Passend(_gpu), Layout.Blokkenraster.Deel(_klaarPaneel))));
    }

    protected override Task LaadAsync()
    {
        var volger = App.Wachtrij;
        var items = volger.Actueel();
        var klaar = volger.Klaar();

        _gpu.Content = GpuPaneel();
        _klaar.Content = Lijst(klaar.Select(KlaarRegel), "Nog niets afgerond in de laatste 5 minuten.");
        if (volger.Fout is { } fout && items.Count == 0)
        {
            _band.Content = Bouw.Band(("Broker", "offline"));
            _lopendPaneel.Rechts = _wachtrijPaneel.Rechts = "";
            _lopend.Content = Bouw.Melding($"Geen gegevens: {fout}. Start de broker; dit scherm werkt zichzelf bij zodra hij er is.");
            _wachtrij.Content = Bouw.Melding("—");
            return Task.CompletedTask;
        }

        var lopend = items.Where(i => i.Status == "Bezig").ToList();
        var wachtend = items.Where(i => i.Status == "Wachtend").OrderBy(i => i.Plek).ToList();
        // De open werkplaats staat wel in de lijst (met zijn knop), maar telt niet als werk.
        var werk = lopend.Where(i => !i.IsWerkplaats).ToList();

        _band.Content = Bouw.Band(
            ("Lopend", werk.Count.ToString(Bouw.Nl)),
            ("In de wachtrij", wachtend.Count.ToString(Bouw.Nl)),
            ("Net klaar", klaar.Count.ToString(Bouw.Nl)),
            ("Snelheid", Snelheid(werk.FirstOrDefault()) ?? "—"));

        // Alles in panelen: geen losse koppen en teksten op de achtergrond.
        _lopendPaneel.Rechts = $"{werk.Count}";
        _lopend.Content = Lijst(lopend.Select(VraagBlok), "Er loopt nu geen vraag. Zodra een app, Goose, Hermes of Claude de broker iets vraagt, staat het hier.");
        _wachtrijPaneel.Rechts = $"{wachtend.Count}";
        _wachtrij.Content = Lijst(wachtend.Select(VraagBlok), "Niemand wacht.");
        return Task.CompletedTask;
    }

    private static StackPanel Lijst(IEnumerable<FrameworkElement> regels, string leeg)
    {
        var lijst = new StackPanel();
        foreach (var regel in regels)
        {
            if (lijst.Children.Count > 0)
            {
                lijst.Children.Add(Bouw.Scheiding());
            }

            lijst.Children.Add(regel);
        }

        if (lijst.Children.Count == 0)
        {
            lijst.Children.Add(Bouw.Melding(leeg));
        }

        return lijst;
    }

    private static FrameworkElement VraagBlok(WachtrijItem item)
    {
        var nu = DateTimeOffset.Now;
        var inhoud = new Grid { ColumnSpacing = 24, RowSpacing = 14 };
        inhoud.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        inhoud.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var kop = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        kop.Children.Add(Bouw.Pil($"#{item.Id}", "BorderBrush"));
        kop.Children.Add(Bouw.Pil(item.Applicatie, "AccentBrushLight"));
        if (!string.IsNullOrWhiteSpace(item.Onderdeel))
        {
            kop.Children.Add(Bouw.Pil(item.Onderdeel, "BorderBrush"));
        }

        kop.Children.Add(Bouw.Tekst(item.Model));
        kop.Children.Add(Bouw.Tekst(item.Soort, "LabelStijl"));
        Bouw.Zet(inhoud, kop, 0, 0);

        var annuleer = Bouw.Knop("Annuleren", async (s, _) =>
        {
            if (s is Button knop)
            {
                knop.IsEnabled = false;
            }

            var gelukt = await BrokerApi.AnnuleerAsync(item.Id);
            App.AppLog.Schrijf("brug", gelukt ? $"Vraag #{item.Id} geannuleerd" : $"Vraag #{item.Id} kon niet geannuleerd worden");
        }, "TextMutedBrush");
        Bouw.Zet(inhoud, annuleer, 0, 1);

        // De open werkplaats doorloopt geen stappen: alleen sinds wanneer hij open staat.
        if (item is { IsWerkplaats: true, Status: "Bezig" })
        {
            kop.Children.Add(Bouw.Tekst($"open · {Bouw.Duur(nu - (item.Gestart ?? item.Aangemeld))}", "LabelStijl"));
            return inhoud;
        }

        Bouw.Zet(inhoud, new Controls.Verloop { Stap = Stap(item) }, 1, 0, 2);

        var velden = Bouw.Kolommen(4, 32);
        var wachttijd = (item.Gestart ?? nu) - item.Aangemeld;
        Bouw.Zet(velden, Bouw.Veld("Wachttijd", Bouw.Duur(wachttijd)), 0, 0);
        Bouw.Zet(velden, Bouw.Veld("Bezig", item.Gestart is { } start ? Bouw.Duur(nu - start) : "—"), 0, 1);
        Bouw.Zet(velden, Bouw.Veld(item.IsRekenwerk ? "Rekenen" : "Inlezen", item.Inlezen is { } inlezen ? $"{inlezen * 100:0}%" : "—"), 0, 2);
        Bouw.Zet(velden, Bouw.Veld("Tokens uit", Bouw.Getal(item.Tokens)), 0, 3);
        Bouw.Zet(inhoud, velden, 2, 0, 2);

        var stand = item.Status == "Wachtend"
            ? $"plek {item.Plek} · {Bouw.Duur(nu - item.Aangemeld)}"
            : $"{FaseTekst(item)} · {Bouw.Duur(nu - (item.Gestart ?? item.Aangemeld))}";
        kop.Children.Add(Bouw.Tekst(stand, "LabelStijl"));
        return inhoud;
    }

    private static FrameworkElement KlaarRegel(WachtrijItem item)
    {
        var (kleur, tekst) = item.Status switch
        {
            "Klaar" => ("HealthOkBrush", "Klaar"),
            "Geannuleerd" => ("HealthBusyBrush", "Geannuleerd"),
            _ => ("HealthErrorBrush", "Mislukt"),
        };

        var regel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        regel.Children.Add(Bouw.Bolletje(kleur, 10));
        regel.Children.Add(Bouw.Tekst(item.Fout is { Length: > 0 } fout && item.Status != "Klaar" ? $"{tekst}: {fout}" : tekst, "LabelStijl"));

        var duur = item.Afgerond is { } eind && item.Gestart is { } start ? Bouw.Duur(eind - start) : "";
        return new StackPanel
        {
            Spacing = 4,
            Children =
            {
                Bouw.Tekst($"#{item.Id} · {item.Applicatie} · {item.Model}"),
                Bouw.Tekst($"{Bouw.Getal(item.Tokens)} tokens · {duur}", "LabelStijl"),
                regel,
            },
        };
    }

    private static Controls.Paneel GpuPaneel()
    {
        var meting = App.Meter.Laatste;
        var inhoud = new StackPanel { Spacing = 10 };
        if (meting is null || meting.Kaarten.Count == 0)
        {
            inhoud.Children.Add(Bouw.Melding("Nog geen meting van de videokaart."));
            return Bouw.Paneel("Videokaart", inhoud);
        }

        foreach (var kaart in meting.Kaarten)
        {
            inhoud.Children.Add(Bouw.Tekst(kaart.Naam));
            inhoud.Children.Add(Bouw.Balkregel("VRAM", $"{Weergave.GbUitMiB(kaart.VramGebruiktMiB)} / {Weergave.GbUitMiB(kaart.VramTotaalMiB)} GB",
                kaart.VramTotaalMiB == 0 ? 0 : (double)kaart.VramGebruiktMiB / kaart.VramTotaalMiB));
            inhoud.Children.Add(Bouw.Balkregel("Belasting", $"{kaart.BelastingProcent} % · {kaart.TemperatuurC:0} °C", kaart.BelastingProcent / 100.0));
        }

        return Bouw.Paneel("Videokaart", inhoud, meting.Kaarten.Count == 1 ? "1 kaart" : $"{meting.Kaarten.Count} kaarten");
    }

    /// <summary>Welk van de vijf blokjes van het verloop oranje is.</summary>
    private static int Stap(WachtrijItem item) => item.Status switch
    {
        "Wachtend" => 1,
        "Bezig" when item.Tokens > 0 => 4,
        "Bezig" when item.Inlezen is not null => item.IsRekenwerk ? 4 : 3,
        "Bezig" => 2,
        _ => 4,
    };

    private static string FaseTekst(WachtrijItem item) => Stap(item) switch
    {
        4 when item is { IsRekenwerk: true, Inlezen: { } deel } => $"rekenen {deel * 100:0}%",
        4 => "genereren",
        3 => $"prompt {(item.Inlezen ?? 0) * 100:0}%",
        _ => "model laden",
    };

    /// <summary>Ruwe snelheid van een lopende vraag: tokens sinds de start, gedeeld door de tijd.</summary>
    private static string? Snelheid(WachtrijItem? item)
    {
        if (item is not { Tokens: > 0, Gestart: { } start })
        {
            return null;
        }

        var seconden = (DateTimeOffset.Now - start).TotalSeconds;
        return seconden <= 0 ? null : $"{item.Tokens / seconden:0} tok/s";
    }
}
