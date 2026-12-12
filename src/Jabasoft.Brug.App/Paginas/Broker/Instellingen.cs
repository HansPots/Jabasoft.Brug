using System.Text.Json.Nodes;
using Jabasoft.Brug.App.Diensten;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Paginas.Broker;

/// <summary>
/// Instellingen.
///
/// Opbouw:
/// 1. AI: de actieve server, het adres van elke server, en één lijst
///    "model per taak". Een model hoort bij de taak, niet bij de server: de
///    broker stuurt de vraag naar de actieve server en die laadt het model
///    zelf als het nog niet geladen is. De broker bewaart per server een
///    eigen set taakmodellen; de Brug schrijft de ene lijst in beide sets,
///    zodat de broker zelf niet hoeft te veranderen.
/// 2. Applicaties: ondergrens, extra context en wachttijd. Die horen bij de
///    applicaties (AI Studio, Proefbank) en verhuizen naar hun module zodra
///    die in de Brug zit; tot dan staan ze hier.
/// 3. Goose, Hermes, Bestanden (de gegevensmap van de Brug) en ImageFunn;
///    de andere modules volgen als ze in de Brug zitten.
///
/// De instellingen gaan als JSON-boom heen en weer: alleen de velden op dit
/// scherm worden veranderd, de rest gaat ongewijzigd terug naar de broker.
/// </summary>
public sealed class Instellingen : BrokerPagina
{
    private static readonly (string Veld, string Label)[] Taken =
    [
        ("chatModel", "Daily chat"),
        ("codeModel", "Code (gesprek)"),
        ("controleModel", "Controle"),
        ("beeldModel", "Beeld lezen"),
        ("embedModel", "Zoeken (embedding)"),
    ];

    /// <summary>De twee servers: naam in de broker, sectie in de instellingen, naam op het scherm.</summary>
    private static readonly (string Provider, string Sectie, string Naam)[] Servers =
    [
        ("LmStudio", "lmStudio", "LM Studio"),
        ("Ollama", "ollama", "Ollama"),
    ];

    protected override async Task LaadAsync()
    {
        var instellingen = await BrokerApi.InstellingenAsync();
        var goose = BrokerApi.GooseAsync();
        var hermes = BrokerApi.HermesAsync();

        Lijf.Children.Clear();
        if (instellingen.Waarde is not { } geheel)
        {
            Lijf.Children.Add(Bouw.Meldingpaneel("Instellingen", $"Niet op te halen: {instellingen.Fout}. Start de broker en ververs dit scherm."));
            return;
        }

        var actief = geheel["provider"]?.GetValue<string>() ?? "LmStudio";
        var actieveSectie = Sectie(geheel, Servers.First(s => s.Provider == actief).Sectie);

        // De modellijst van de actieve server; het scherm wacht er niet op.
        var lijstTaak = BrokerApi.ModellenVanAsync(actief, actieveSectie["url"]?.GetValue<string>() ?? "");

        // Drie even brede kolommen, elk paneel zo hoog als zijn inhoud en bovenaan uitgelijnd: geen uitgerekte,
        // halflege kaders meer. Links de broker en de Brug, midden de applicaties, rechts de Brug zelf.
        var ruimte = Layout.Ruimte.Waarde;
        var (brugPaneel, keuzes, stand) = BrugPaneel(geheel, actief, actieveSectie);
        var links = Kolom(ruimte, BrokerPaneel(geheel, actief), brugPaneel, ComfyPaneel());
        var midden = Kolom(ruimte, ApplicatiesPaneel(geheel));
        var rechts = Kolom(ruimte, IndelingPaneel(), BestandenPaneel(), ImageFunnPaneel(), TabStudioPaneel());
        var raster = new Grid { ColumnSpacing = ruimte };
        _raster = raster;
        _kolommen = [links, midden, rechts];
        foreach (var (kolom, i) in new[] { links, midden, rechts }.Select((k, i) => (k, i)))
        {
            raster.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(kolom, i);
            raster.Children.Add(kolom);
        }

        Lijf.Children.Add(raster);

        var lijst = await lijstTaak;
        var modellen = lijst.Waarde?.Success == true ? lijst.Waarde.Models?.Order(StringComparer.OrdinalIgnoreCase).ToList() ?? [] : [];
        VulKeuzes(keuzes, modellen);
        stand.Text = modellen.Count > 0
            ? $"{modellen.Count} modellen op {Servers.First(s => s.Provider == actief).Naam}. Het gekozen model wordt geladen zodra er een vraag voor is."
            : $"Geen modellijst van de actieve server ({lijst.Waarde?.ErrorMessage ?? lijst.Fout}); je kunt de namen wel intypen.";

        midden.Children.Add(GoosePaneel(await goose, modellen));
        midden.Children.Add(HermesPaneel(await hermes, modellen));
    }

    private Grid? _raster;
    private StackPanel[] _kolommen = [];

    /// <summary>Dezelfde afstand tussen de kolommen en tussen de panelen als overal.</summary>
    protected override void RuimteVeranderd()
    {
        if (_raster is not null)
        {
            _raster.ColumnSpacing = Layout.Ruimte.Waarde;
        }

        foreach (var kolom in _kolommen)
        {
            kolom.Spacing = Layout.Ruimte.Waarde;
        }
    }

    private static StackPanel Kolom(double ruimte, params UIElement[] panelen)
    {
        var kolom = new StackPanel { Spacing = ruimte, VerticalAlignment = VerticalAlignment.Top };
        foreach (var paneel in panelen)
        {
            kolom.Children.Add(paneel);
        }

        return kolom;
    }

    /// <summary>
    /// ComfyUI via de broker: hoe hij erbij staat, en de werkplaats. Openen laat de broker de videokaart vrijmaken
    /// (taalmodellen wachten zolang) en ComfyUI starten, en opent dan de ComfyUI-app in de browser; sluiten stopt
    /// ComfyUI en geeft de kaart terug. Taken uit de Brug (Beeld naar video met A14B) gaan in de werkplaats gewoon door.
    /// </summary>
    private static Controls.Paneel ComfyPaneel()
    {
        var stand = Bouw.Melding("Ophalen…");
        var open = Bouw.Knop("Werkplaats openen", (_, _) => { });
        var dicht = Bouw.Knop("Werkplaats sluiten", (_, _) => { }, "AccentBrushLight");
        ToolTipService.SetToolTip(open, "Maakt de videokaart vrij en opent de ComfyUI-app. Zolang de werkplaats open is, wachten taalmodelvragen.");
        ToolTipService.SetToolTip(dicht, "Stopt ComfyUI; de videokaart is weer vrij voor taalmodellen en de beeldservice.");
        var sluitNa = new NumberBox
        {
            Header = "Voorstel om te sluiten na stilstand (minuten, 0 = nooit)",
            Value = Diensten.Werkplaatswachter.SluitNaMinuten,
            Minimum = 0,
            Maximum = 240,
            SmallChange = 5,
            LargeChange = 15,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
        };
        ToolTipService.SetToolTip(sluitNa, "Staat de werkplaats zo lang stil (niets in de wachtrij van ComfyUI), dan vraagt de Brug of hij dicht mag. Hij sluit nooit vanzelf.");
        sluitNa.ValueChanged += (_, e) =>
        {
            if (!double.IsNaN(e.NewValue))
            {
                Layout.Voorkeuren.Bewaar(Diensten.Werkplaatswachter.VoorkeurSluitNa, ((int)Math.Round(e.NewValue)).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        };

        async Task ToonAsync()
        {
            var meting = await Diensten.ComfyApi.StatusAsync();
            if (meting.Waarde is not { } st)
            {
                stand.Text = $"Niet op te halen: {meting.Fout}.";
                open.IsEnabled = dicht.IsEnabled = false;
                return;
            }

            stand.Text = st switch
            {
                { WerkplaatsOpen: true } => $"Werkplaats open sinds {st.WerkplaatsSinds?.ToLocalTime():HH:mm}"
                                            + (st.LaatsteActiviteit is { } l ? $", stil sinds {(DateTimeOffset.Now - l).TotalMinutes:0} min." : ".")
                                            + " Taalmodelvragen wachten tot je hem sluit.",
                { BuitenomBezig: true } => "ComfyUI is buiten de Brug om bezig; taalmodelvragen wachten tot het klaar is.",
                { DraaitBuitenom: true } => "ComfyUI draait buiten de Brug om en houdt de videokaart vast. Sluit hem, of open hier de werkplaats.",
                { Draait: true } => "ComfyUI is bezig met een taak; daarna stopt de broker hem weer.",
                _ => $"In rust. De broker start ComfyUI per taak ({st.Map}).",
            };
            open.IsEnabled = !st.WerkplaatsOpen;
            dicht.IsEnabled = st.WerkplaatsOpen;
        }

        open.Click += async (_, _) =>
        {
            open.IsEnabled = false;
            stand.Text = "Videokaart vrijmaken en ComfyUI starten… (wacht zo nodig tot een lopende vraag klaar is)";
            var (adres, fout) = await Diensten.ComfyApi.OpenWerkplaatsAsync();
            if (adres is not null)
            {
                await Windows.System.Launcher.LaunchUriAsync(new Uri(adres));
                App.AppLog.Schrijf("brug", "ComfyUI-werkplaats geopend");
            }
            else
            {
                stand.Text = $"Openen lukte niet: {fout}";
                open.IsEnabled = true;
                return;
            }

            await ToonAsync();
        };
        dicht.Click += async (_, _) =>
        {
            dicht.IsEnabled = false;
            stand.Text = "ComfyUI stoppen…";
            await Diensten.ComfyApi.SluitWerkplaatsAsync();
            App.AppLog.Schrijf("brug", "ComfyUI-werkplaats gesloten");
            await Task.Delay(TimeSpan.FromSeconds(3));
            await ToonAsync();
        };

        _ = ToonAsync();
        return Bouw.Paneel("ComfyUI", new StackPanel { Spacing = 14, Children = { stand, Onderdelen(open, dicht), sluitNa } }, "werkplaats");

        static StackPanel Onderdelen(params UIElement[] knoppen)
        {
            var rij = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            foreach (var knop in knoppen)
            {
                rij.Children.Add(knop);
            }

            return rij;
        }
    }

    /// <summary>
    /// Indeling: de ene ruimte van de Brug (zoals SPACING in de oude Jabasoft.App), overal dezelfde afstand.
    /// Schuiven werkt meteen en wordt bewaard; de knop zet hem terug op de basis. De maten van de blokken op een
    /// pagina zet je terug met rechtsklik op de verversknop in de actiebalk.
    /// </summary>
    private static Controls.Paneel IndelingPaneel()
    {
        static string Pixels(double waarde) => $"{waarde:0} px";
        var (ruimte, schuif) = Schuif("Ruimte tussen alles (regio's en blokken)", 0, Layout.Ruimte.Max, 1, Layout.Ruimte.Waarde, Pixels);
        schuif.ValueChanged += (_, e) => Layout.Ruimte.Zet(e.NewValue);
        var basis = Bouw.Knop("Terug naar de basis", (_, _) => schuif.Value = Layout.Ruimte.Basis, "AccentBrushLight");
        return Bouw.Paneel("Indeling", new StackPanel { Spacing = 14, Children = { ruimte, basis } }, "ruimte");
    }

    /// <summary>Bestanden: de gegevensmap waarin alle bestanden van de Brug en de modules komen.</summary>
    private static Controls.Paneel BestandenPaneel()
    {
        var map = new TextBox { Header = "Gegevensmap", Text = Gegevensmap.Gekozen };
        var melding = Bouw.Melding(Gegevensmap.Gekozen == Gegevensmap.Pad
            ? "Hier komen voorkeuren, indeling, foutenlog en alles wat de modules maken (zoals de beelden en films van ImageFunn)."
            : $"Nu nog in gebruik: {Gegevensmap.Pad}. De nieuwe map geldt na het opnieuw starten van de Brug.");

        var opslaan = Bouw.Knop("Opslaan", (_, _) =>
        {
            var fout = Gegevensmap.Kies(map.Text);
            melding.Text = fout is not null
                ? $"Niet bewaard: {fout}"
                : string.Equals(Gegevensmap.Gekozen, Gegevensmap.Pad, StringComparison.OrdinalIgnoreCase)
                    ? "Bewaard; dit is de map die nu al in gebruik is."
                    : "Bewaard. De nieuwe map geldt na het opnieuw starten van de Brug; wat in de oude map staat, blijft daar.";
            App.AppLog.Schrijf("brug", fout is null ? $"Gegevensmap: {Gegevensmap.Gekozen}" : $"Gegevensmap niet bewaard: {fout}");
        });

        return Bouw.Paneel("Bestanden", new StackPanel { Spacing = 14, Children = { map, opslaan, melding } });
    }

    /// <summary>ImageFunn: het standaard beeldmodel en wanneer de beeldservice zijn geheugen teruggeeft.</summary>
    private static Controls.Paneel ImageFunnPaneel()
    {
        (string Tag, string Naam)[] modellen =
        [
            ("realvis", "RealVisXL - fotorealistisch (standaard)"),
            ("juggernaut", "Juggernaut XL - fotorealistisch"),
            ("cyberrealistic", "CyberRealistic XL - fotorealistisch, schoon"),
            ("pony", "Pony Diffusion XL - anime, cartoon en strip"),
            ("flux", "FLUX.1-schnell - snel, zonder bijsturen of cast"),
            ("zimage", "Z-Image Turbo - fotografisch, zonder cast"),
            ("fluxdev", "FLUX.1-dev - hoogste kwaliteit, trager, zonder cast"),
        ];
        (int Seconden, string Naam)[] ontladen =
        [
            (60, "Na 1 minuut stilstand (standaard)"),
            (300, "Na 5 minuten stilstand"),
            (900, "Na 15 minuten stilstand"),
            (3600, "Na een uur stilstand"),
            (0, "Nooit"),
        ];

        var huidigModel = Layout.Voorkeuren.Lees(Modules.ImageFunn.Beeldservice.VoorkeurBeeldmodel, "realvis");
        var huidigOntladen = Layout.Voorkeuren.Lees(Modules.ImageFunn.Beeldservice.VoorkeurOntladenNa, 60);
        var model = Keuze("Standaard beeldmodel", modellen.Select(m => m.Naam), modellen.FirstOrDefault(m => m.Tag == huidigModel).Naam ?? modellen[0].Naam, bewerkbaar: false);
        var stoppen = Keuze("Beeldservice geeft het geheugen terug", ontladen.Select(o => o.Naam), ontladen.FirstOrDefault(o => o.Seconden == huidigOntladen).Naam ?? ontladen[1].Naam, bewerkbaar: false);

        var melding = Bouw.Melding($"Beelden, video's en films staan in {Modules.ImageFunn.Beeldservice.Uitvoermap}.");
        var opslaan = Bouw.Knop("Opslaan", async (_, _) =>
        {
            var tag = modellen.First(m => m.Naam == (model.SelectedItem as string)).Tag;
            var seconden = ontladen.First(o => o.Naam == (stoppen.SelectedItem as string)).Seconden;
            var veranderd = tag != Layout.Voorkeuren.Lees(Modules.ImageFunn.Beeldservice.VoorkeurBeeldmodel, "realvis")
                            || seconden != Layout.Voorkeuren.Lees(Modules.ImageFunn.Beeldservice.VoorkeurOntladenNa, 60);
            Layout.Voorkeuren.Bewaar(Modules.ImageFunn.Beeldservice.VoorkeurBeeldmodel, tag);
            Layout.Voorkeuren.Bewaar(Modules.ImageFunn.Beeldservice.VoorkeurOntladenNa, seconden.ToString(Bouw.Nl));

            // De service leest deze keuzes bij het starten: draait hij en loopt er niets, dan stopt hij nu, zodat de
            // volgende opdracht hem met de nieuwe keuzes start.
            var vrij = !veranderd || await Modules.ImageFunn.Beeldservice.MaakVideogeheugenVrijAsync();
            melding.Text = vrij
                ? $"Bewaard om {DateTime.Now:HH:mm:ss}."
                : "Bewaard. Er loopt nog een opdracht; de keuzes gelden zodra de beeldservice opnieuw start.";
            App.AppLog.Schrijf("imagefunn", $"Instellingen bewaard: beeldmodel {tag}, geheugen terug na {seconden} s");
        });

        return Bouw.Paneel("ImageFunn", new StackPanel { Spacing = 14, Children = { model, stoppen, opslaan, melding } });
    }

    /// <summary>TabStudio: van welke browser yt-dlp de YouTube-cookies leest (tegen 403 en leeftijdscontrole), met een test.</summary>
    private static Controls.Paneel TabStudioPaneel()
    {
        var browsers = Modules.TabStudio.Tabservice.Browsers;
        var huidig = Modules.TabStudio.Tabservice.CookieBrowser;
        var keuze = Keuze("Browser voor YouTube-cookies", browsers.Select(b => b.Naam), browsers.FirstOrDefault(b => b.Tag == huidig).Naam ?? browsers[0].Naam, bewerkbaar: false);
        string GekozenTag() => browsers.First(b => b.Naam == (keuze.SelectedItem as string)).Tag;

        var melding = Bouw.Melding($"Taken, leerdata en modellen staan in {Gegevensmap.Pad}\\TabStudio. Chrome versleutelt zijn cookies; Firefox werkt meestal wel.");

        Button? testen = null;
        testen = Bouw.Knop("Testen", async (_, _) =>
        {
            testen!.IsEnabled = false;
            melding.Text = "Bezig met testen…";
            var voortgang = new Progress<string>(t => melding.Text = t);
            var (gelukt, uitleg) = await Modules.TabStudio.Tabservice.TestCookiesAsync(GekozenTag(), voortgang);
            melding.Text = gelukt ? $"YouTube accepteert dit. {uitleg}" : $"Niet gelukt. {uitleg}";
            testen.IsEnabled = true;
        }, "AccentBrushLight");

        var opslaan = Bouw.Knop("Opslaan", async (_, _) =>
        {
            var tag = GekozenTag();
            var veranderd = tag != Modules.TabStudio.Tabservice.CookieBrowser;
            Layout.Voorkeuren.Bewaar(Modules.TabStudio.Tabservice.VoorkeurCookies, tag);
            if (veranderd)
            {
                // De service leest de keuze bij het starten: nu stoppen, de volgende download start hem opnieuw.
                await Modules.TabStudio.Tabservice.HerstartBijVolgendGebruikAsync();
            }

            melding.Text = $"Bewaard om {DateTime.Now:HH:mm:ss}.";
            App.AppLog.Schrijf("tabstudio", $"Instellingen bewaard: cookies van {(tag.Length > 0 ? tag : "geen browser")}");
        });

        var knoppen = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { testen, opslaan } };
        return Bouw.Paneel("TabStudio", new StackPanel { Spacing = 14, Children = { keuze, knoppen, melding } });
    }

    /// <summary>Broker: naar welke server hij alles stuurt, en waar die servers zitten.</summary>
    private static Controls.Paneel BrokerPaneel(JsonObject geheel, string actief)
    {
        var inhoud = new StackPanel { Spacing = 14 };

        var server = Keuze("Actieve server", Servers.Select(s => s.Naam), Servers.First(s => s.Provider == actief).Naam, bewerkbaar: false);
        inhoud.Children.Add(server);

        var adressen = new List<(string Sectie, TextBox Adres)>();
        foreach (var (_, sectie, naam) in Servers)
        {
            var adres = new TextBox { Header = $"Adres van {naam}", Text = Sectie(geheel, sectie)["url"]?.GetValue<string>() ?? "" };
            adressen.Add((sectie, adres));
            inhoud.Children.Add(adres);
        }

        var melding = Bouw.Melding("");
        melding.VerticalAlignment = VerticalAlignment.Center;
        var opslaan = Bouw.Knop("Opslaan", async (_, _) =>
        {
            var gekozen = Servers.First(s => s.Naam == (server.SelectedItem as string)).Provider;
            geheel["provider"] = gekozen;
            geheel["zoekProvider"] = gekozen; // zoeken volgt de actieve server

            foreach (var (sectie, adres) in adressen)
            {
                var waarden = Sectie(geheel, sectie).DeepClone().AsObject();
                waarden["url"] = adres.Text.Trim();
                geheel[sectie] = waarden;
            }

            var fout = await BrokerApi.BewaarInstellingenAsync(geheel);
            melding.Text = fout is null ? $"Bewaard om {DateTime.Now:HH:mm:ss}." : $"Niet bewaard: {fout}";
            App.AppLog.Schrijf("brug", fout is null ? $"Broker-instellingen bewaard (actief: {gekozen})" : $"Broker-instellingen niet bewaard: {fout}");
        });
        inhoud.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { opslaan, melding } });

        return Bouw.Paneel("Broker", inhoud, Servers.First(s => s.Provider == actief).Naam);
    }

    /// <summary>Brug: één lijst model per taak; bij opslaan in beide serversecties van de broker.</summary>
    private static (Controls.Paneel Paneel, List<(string Veld, ComboBox Keuze)> Keuzes, TextBlock Stand) BrugPaneel(
        JsonObject geheel, string actief, JsonObject actieveSectie)
    {
        var inhoud = new StackPanel { Spacing = 14 };
        var stand = Bouw.Melding("Modellijst ophalen…");
        inhoud.Children.Add(stand);

        // De taakmodellen komen uit de actieve server; bij het opslaan gaan ze naar beide.
        var keuzes = new List<(string Veld, ComboBox Keuze)>();
        foreach (var (veld, label) in Taken)
        {
            var keuze = Keuze(label, [], actieveSectie[veld]?.GetValue<string>() ?? "", bewerkbaar: true);
            keuzes.Add((veld, keuze));
            inhoud.Children.Add(keuze);
        }

        var melding = Bouw.Melding("");
        melding.VerticalAlignment = VerticalAlignment.Center;
        var opslaan = Bouw.Knop("Opslaan", async (_, _) =>
        {
            // Eén lijst, in beide serversecties: het model hoort bij de taak, niet bij de server.
            foreach (var (_, sectie, _) in Servers)
            {
                var waarden = Sectie(geheel, sectie).DeepClone().AsObject();
                foreach (var (veld, keuze) in keuzes)
                {
                    waarden[veld] = Waarde(keuze);
                }

                geheel[sectie] = waarden;
            }

            var fout = await BrokerApi.BewaarInstellingenAsync(geheel);
            melding.Text = fout is null ? $"Bewaard om {DateTime.Now:HH:mm:ss}." : $"Niet bewaard: {fout}";
            App.AppLog.Schrijf("brug", fout is null ? "Model per taak bewaard" : $"Model per taak niet bewaard: {fout}");
        });
        inhoud.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { opslaan, melding } });

        return (Bouw.Paneel("Brug", inhoud, "model per taak"), keuzes, stand);
    }

    /// <summary>Instellingen die bij de applicaties horen; staan hier tot hun module in de Brug zit.</summary>
    private static Controls.Paneel ApplicatiesPaneel(JsonObject geheel)
    {
        var ondergrens = Schuif("Ondergrens semantisch zoeken", 0, 100, 1,
            Math.Round((geheel["minimumSemanticScore"]?.GetValue<double>() ?? 0.5) * 100), w => $"{w:0}%");
        var rondes = Schuif("Automatisch meer context ophalen", 0, 5, 1,
            geheel["maxContextRondes"]?.GetValue<int>() ?? 0, w => $"max {w:0} extra ronde(s)");
        var wachttijd = Schuif("Wachttijd op een antwoord", 1, 30, 1,
            Math.Round((geheel["chatTimeoutSeconden"]?.GetValue<int>() ?? 300) / 60.0), w => $"{w:0} minuten");

        var melding = Bouw.Melding("");
        melding.VerticalAlignment = VerticalAlignment.Center;
        var opslaan = Bouw.Knop("Opslaan", async (_, _) =>
        {
            geheel["minimumSemanticScore"] = ondergrens.Schuif.Value / 100.0;
            geheel["maxContextRondes"] = (int)rondes.Schuif.Value;
            geheel["chatTimeoutSeconden"] = (int)wachttijd.Schuif.Value * 60;
            var fout = await BrokerApi.BewaarInstellingenAsync(geheel);
            melding.Text = fout is null ? $"Bewaard om {DateTime.Now:HH:mm:ss}." : $"Niet bewaard: {fout}";
        });

        var inhoud = new StackPanel
        {
            Spacing = 14,
            Children =
            {
                Bouw.Melding("Voor AI Studio en Proefbank. Deze verhuizen naar hun eigen module zodra die in de Brug zit."),
                ondergrens.Paneel,
                rondes.Paneel,
                wachttijd.Paneel,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { opslaan, melding } },
            },
        };
        return Bouw.Paneel("Applicaties", inhoud, "voorlopig hier");
    }

    private static void VulKeuzes(List<(string Veld, ComboBox Keuze)> keuzes, List<string> modellen)
    {
        foreach (var (_, keuze) in keuzes)
        {
            var huidig = keuze.Text;
            var items = modellen.ToList();
            if (!string.IsNullOrEmpty(huidig) && !items.Contains(huidig))
            {
                items.Insert(0, huidig);
            }

            keuze.ItemsSource = items;
            keuze.Text = huidig;
        }
    }

    private static Controls.Paneel GoosePaneel(Meting<JsonObject> goose, List<string> modellen)
    {
        if (goose.Waarde is not { } instelling)
        {
            return Bouw.Paneel("Goose", Bouw.Melding($"Niet op te halen: {goose.Fout}"));
        }

        var model = Keuze("Model", modellen, instelling["model"]?.GetValue<string>() ?? "", bewerkbaar: true);
        var context = Getalveld("Maximale context (0 = standaard)", instelling["maxContext"]?.GetValue<int>() ?? 0);
        var melding = Bouw.Melding("");

        var inhoud = new StackPanel { Spacing = 14, Children = { model, context } };
        inhoud.Children.Add(Bouw.Knop("Opslaan", async (_, _) =>
        {
            instelling["model"] = Waarde(model);
            instelling["maxContext"] = (int)(double.IsNaN(context.Value) ? 0 : context.Value);
            var fout = await BrokerApi.BewaarGooseAsync(instelling);
            melding.Text = fout is null ? $"Bewaard om {DateTime.Now:HH:mm:ss}." : $"Niet bewaard: {fout}";
        }));
        inhoud.Children.Add(melding);
        return Bouw.Paneel("Goose", inhoud, "Block");
    }

    /// <summary>Wat Hermes minimaal aan context eist (HermesStatus.MinimaleContext in Jabasoft.Base).</summary>
    private const int HermesMinimumContext = 64_000;

    private static Controls.Paneel HermesPaneel(Meting<JsonObject> hermes, List<string> modellen)
    {
        if (hermes.Waarde is not { } instelling)
        {
            return Bouw.Paneel("Hermes", Bouw.Melding($"Niet op te halen: {hermes.Fout}"));
        }

        // Alleen modellen waar Hermes mee kan werken: de broker zegt per lokaal model hoeveel context het aankan.
        var lokaleModellen = (instelling["lokaleModellen"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(m => (Naam: m["naam"]?.GetValue<string>() ?? "", Max: m["maxContext"]?.GetValue<int>() ?? 0))
            .ToList();
        var teKlein = lokaleModellen.Where(m => m.Max > 0 && m.Max < HermesMinimumContext).Select(m => m.Naam).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var geschikt = modellen.Count > 0
            ? modellen.Where(naam => lokaleModellen.Any(m => m.Max >= HermesMinimumContext && string.Equals(m.Naam, naam, StringComparison.OrdinalIgnoreCase))).ToList()
            : lokaleModellen.Where(m => m.Max >= HermesMinimumContext).Select(m => m.Naam).ToList();

        var huidigModel = instelling["model"]?.GetValue<string>() ?? "";
        var huidigLokaal = instelling["lokaalModel"]?.GetValue<string>() ?? "";
        var provider = new TextBox { Header = "Hoofdmodel via", Text = instelling["provider"]?.GetValue<string>() ?? "" };
        var model = Keuze("Model", geschikt, huidigModel, bewerkbaar: true);
        var lokaal = Keuze("Model voor bijtaken en als reserve", geschikt, huidigLokaal, bewerkbaar: true);
        var mcp = new ToggleSwitch { Header = "Jabasoft-tools (MCP) aan", IsOn = instelling["jabasoftMcp"]?.GetValue<bool>() ?? false };
        var context = Getalveld("Maximale context (0 = standaard)", instelling["maxContext"]?.GetValue<int>() ?? 0);
        var ongeschikt = new[] { huidigModel, huidigLokaal }.Where(teKlein.Contains).Distinct().ToList();
        var melding = Bouw.Melding(ongeschikt.Count == 0
            ? ""
            : $"{string.Join(" en ", ongeschikt)} kan te weinig context aan voor Hermes (minstens {HermesMinimumContext:N0}). Kies een ander model.");

        var inhoud = new StackPanel { Spacing = 14, Children = { provider, model, lokaal, mcp, context } };
        inhoud.Children.Add(Bouw.Knop("Opslaan", async (_, _) =>
        {
            instelling["provider"] = provider.Text.Trim();
            instelling["model"] = Waarde(model);
            instelling["lokaalModel"] = Waarde(lokaal);
            instelling["jabasoftMcp"] = mcp.IsOn;
            instelling["maxContext"] = (int)(double.IsNaN(context.Value) ? 0 : context.Value);
            var fout = await BrokerApi.BewaarHermesAsync(instelling);
            melding.Text = fout is null ? $"Bewaard om {DateTime.Now:HH:mm:ss}." : $"Niet bewaard: {fout}";
        }));
        inhoud.Children.Add(melding);
        return Bouw.Paneel("Hermes", inhoud, "Agent");
    }

    private static JsonObject Sectie(JsonObject geheel, string sectie) => geheel[sectie] as JsonObject ?? new JsonObject();

    private static ComboBox Keuze(string kop, IEnumerable<string> keuzes, string huidig, bool bewerkbaar)
    {
        var lijst = keuzes.ToList();
        if (!string.IsNullOrEmpty(huidig) && !lijst.Contains(huidig))
        {
            lijst.Insert(0, huidig);
        }

        var keuze = new ComboBox
        {
            Header = kop,
            ItemsSource = lijst,
            IsEditable = bewerkbaar,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        if (lijst.Contains(huidig))
        {
            keuze.SelectedItem = huidig;
        }

        if (bewerkbaar)
        {
            keuze.Text = huidig;
        }

        return keuze;
    }

    private static string Waarde(ComboBox keuze) =>
        (keuze.IsEditable ? keuze.Text : keuze.SelectedItem as string)?.Trim() ?? "";

    private static NumberBox Getalveld(string kop, int waarde) => new()
    {
        Header = kop,
        Value = waarde,
        Minimum = 0,
        SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
        SmallChange = 1024,
        LargeChange = 8192,
    };

    private static (StackPanel Paneel, Slider Schuif) Schuif(string kop, double min, double max, double stap, double waarde, Func<double, string> tekst)
    {
        var label = Bouw.Tekst($"{kop} — {tekst(waarde)}", "LabelStijl");
        var schuif = new Slider { Minimum = min, Maximum = max, StepFrequency = stap, Value = Math.Clamp(waarde, min, max) };
        schuif.ValueChanged += (_, e) => label.Text = $"{kop} — {tekst(e.NewValue)}";
        return (new StackPanel { Spacing = 2, Children = { label, schuif } }, schuif);
    }
}
