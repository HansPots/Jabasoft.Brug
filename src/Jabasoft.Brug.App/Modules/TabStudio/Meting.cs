using Jabasoft.Brug.App.Layout;
using Jabasoft.Brug.App.Modules.ImageFunn;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Modules.TabStudio;

/// <summary>
/// TabStudio &gt; Meting: hoe goed de tabs zijn. Na elke 25 trainingssongs traint de service een nieuw snaarkeuze-model
/// (drie runs, samen een ensemble) en meet het op de referenties. De leercurve zet het aantal songs uit tegen de
/// tab-score (juiste snaar én fret), met en zonder model; daaronder alle runs en per run de stukken.
/// Overgenomen uit de oude app (meting.py doet het werk).
/// </summary>
public sealed class Meting : UserControl, IVerversbaar
{
    private const string Zonder = "zonder leerdata";
    private const string Met = "met leerdata";
    private const string Model = "model";

    private static readonly (string Kop, double Breedte)[] RunKolommen =
        [("Datum", 130), ("Label", -1), ("Songs", 60), ("Leernoten", 90), ("Stukken", 70), ("Zonder", 70), ("Leerdata", 80), ("Model", 70), ("Winst", 80)];

    private static readonly (string Kop, double Breedte)[] StukKolommen =
        [("Stuk", -1), ("Antwoord", 110), ("Noten", 60), ("Gehoord", 80), ("Tab zonder", 90), ("Tab leerdata", 100), ("Tab model", 90)];

    private readonly TextBox _label = new() { Header = "Label (mag leeg)", PlaceholderText = "Bijvoorbeeld: na stemmingsherkenning" };
    private readonly Button _draai;
    private readonly Button _hermeet;
    private readonly Button _herbouw;
    private readonly TextBlock _status = Bouw.Melding("Ophalen…");
    private readonly Leercurvegrafiek _grafiek = new();
    private readonly ListView _runs = new() { SelectionMode = ListViewSelectionMode.Single };
    private readonly StackPanel _stukken = new() { Spacing = 2 };
    private readonly TextBlock _stukStatus = Bouw.Melding("Kies een run om de scores per stuk te zien.");
    private readonly DispatcherQueueTimer _hermeetPeiler;
    private List<MeetRun> _runLijst = [];

    public Meting()
    {
        _draai = Bouw.Knop("Meting draaien", async (_, _) => await DraaiAsync());
        _hermeet = Bouw.Knop("Alle modellen opnieuw meten", async (_, _) => await StartAchtergrondAsync(herbouw: false), "AccentBrushLight");
        _herbouw = Bouw.Knop("Leercurve opnieuw opbouwen", async (_, _) => await StartAchtergrondAsync(herbouw: true), "AccentBrushLight");
        ToolTipService.SetToolTip(_hermeet, "Meet elk bewaard model opnieuw op de huidige referenties - nodig als er referenties bij kwamen of verbeterd zijn.");
        ToolTipService.SetToolTip(_herbouw, "Traint elke mijlpaal opnieuw in drie runs en meet ze. Duurt lang; de oude modellen blijven bewaard in modellen\\voor_herbouw.");
        _runs.SelectionChanged += async (_, _) => await ToonStukkenAsync();

        var meten = Bouw.Paneel("Meten", new StackPanel { Spacing = 12, Children = { _label, Onderdelen.Knoppen(_draai, _hermeet, _herbouw), _status } });
        var curve = Bouw.Paneel("Leercurve: juiste snaar én fret op de referenties", _grafiek);
        var runs = Bouw.Paneel("Runs", Blokkenraster.Vul((Rij(RunKolommen, RunKolommen.Select(k => k.Kop), kop: true), false), (_runs, true)));
        var stukken = Bouw.Paneel("Per stuk", new StackPanel { Spacing = 4, Children = { Rij(StukKolommen, StukKolommen.Select(k => k.Kop), kop: true), _stukStatus, _stukken } });

        var onder = new Blokkenraster("tabstudio.meting.onder", false,
            Blokkenraster.Rest(1, Blokkenraster.Deel(runs)),
            Blokkenraster.Rest(1, Blokkenraster.Deel(Blokkenraster.Rek(stukken))));

        // Meten, de leercurve en runs | per stuk onder elkaar tot onderaan; alles schuifbaar en onthouden.
        Content = new Blokkenraster("tabstudio.meting",
            Blokkenraster.Rest(1,
                Blokkenraster.Passend(Blokkenraster.Rek(meten)),
                Blokkenraster.Deel(Blokkenraster.Rek(curve), 2),
                Blokkenraster.Deel(onder, 2)));

        _hermeetPeiler = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _hermeetPeiler.Interval = TimeSpan.FromSeconds(3);
        _hermeetPeiler.Tick += async (_, _) => await VolgHermetingAsync();
        Loaded += async (_, _) => await VerversAsync();
        Unloaded += (_, _) => _hermeetPeiler.Stop();
    }

    public Task VerversAsync() => VulAsync(null);

    private async Task VulAsync(string? kiesId)
    {
        // Runs en curve tegelijk ophalen; elk deel vult zich zodra het er is.
        var runsTaak = Tabservice.MetingAsync();
        var curveTaak = Tabservice.LeercurveAsync();
        try
        {
            var curve = await curveTaak;
            _grafiek.Toon(curve.Punten);
            if (curve.Hermeten.Bezig)
            {
                _hermeet.IsEnabled = _herbouw.IsEnabled = false;
                _status.Text = curve.Hermeten.Stap;
                _hermeetPeiler.Start();
            }
            else
            {
                _status.Text = Samenvatting(curve.Punten);
            }
        }
        catch (Exception fout)
        {
            _status.Text = $"Leercurve niet opgehaald: {fout.Message}";
        }

        try
        {
            _runLijst = (await runsTaak).Runs;
            var gekozen = kiesId ?? (_runs.SelectedItem as FrameworkElement)?.Tag as string;
            _runs.Items.Clear();
            foreach (var run in Enumerable.Reverse(_runLijst))
            {
                var verschil = Tab(run, Beste(run)) - Tab(run, Zonder);
                _runs.Items.Add(Rij(RunKolommen,
                [
                    run.Datum.ToLocalTime().ToString("dd-MM-yyyy HH:mm", Bouw.Nl), run.Label, run.Songs?.ToString(Bouw.Nl) ?? "",
                    Bouw.Getal(run.LeerNoten), run.Stukken.ToString(Bouw.Nl), PctAls(run, Zonder), PctAls(run, Met), PctAls(run, Model),
                    $"{(verschil >= 0 ? "+" : "")}{(verschil * 100).ToString("0.0", Bouw.Nl)} pt",
                ], tag: run.Id));
            }

            if (_runLijst.Count == 0)
            {
                _status.Text = "Nog geen metingen. Klik op Meting draaien voor de 0-meting (het beginpunt van de leercurve, zonder model).";
            }

            _runs.SelectedItem = _runs.Items.OfType<FrameworkElement>().FirstOrDefault(r => (string)r.Tag == gekozen) ?? _runs.Items.FirstOrDefault();
        }
        catch (Exception fout)
        {
            _stukStatus.Text = $"Runs niet opgehaald: {fout.Message}";
        }
    }

    private static string Samenvatting(List<LeercurvePunt> punten)
    {
        var bruikbaar = punten.Where(p => p.ModelTabF1 is not null && p.ZonderTabF1 is not null).ToList();
        if (bruikbaar.Count == 0)
        {
            return "Nog geen punt op de leercurve: klik op Meting draaien voor de 0-meting.";
        }

        var p = bruikbaar.MaxBy(x => x.Songs)!;
        var spreiding = p.ModelRuns > 1 ? $" (runs: {Pct(p.ModelMin)} tot {Pct(p.ModelMax)})" : "";
        return p.Songs == 0
            ? $"0-meting: {Pct(p.ZonderTabF1)} juiste snaar + fret op {p.Stukken} referenties, zonder model. Na 25 trainingssongs komt het eerste model erbij."
            : $"Laatste model (na {p.Songs} songs): {Pct(p.ModelTabF1)} juiste snaar + fret{spreiding} op {p.Stukken} referenties, {Pct(p.ZonderTabF1)} zonder model.";
    }

    private async Task ToonStukkenAsync()
    {
        if ((_runs.SelectedItem as FrameworkElement)?.Tag is not string id)
        {
            _stukken.Children.Clear();
            return;
        }

        _stukStatus.Text = "Ophalen…";
        _stukStatus.Visibility = Visibility.Visible;
        try
        {
            var details = await Tabservice.MeetDetailsAsync(id);
            if ((_runs.SelectedItem as FrameworkElement)?.Tag as string != id)
            {
                return;
            }

            _stukken.Children.Clear();
            foreach (var s in details.Stukken)
            {
                s.Methodes.TryGetValue(Zonder, out var z);
                s.Methodes.TryGetValue(Met, out var m);
                s.Methodes.TryGetValue(Model, out var mo);
                _stukken.Children.Add(Rij(StukKolommen,
                    [s.Naam, s.Bron, s.Noten.ToString(Bouw.Nl), z is null ? "" : Pct(z.PitchF1), z is null ? "" : Pct(z.TabF1),
                     m is null ? "-" : Pct(m.TabF1), mo is null ? "-" : Pct(mo.TabF1)]));
            }

            _stukStatus.Visibility = details.Stukken.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            _stukStatus.Text = "Deze run heeft geen stukken.";
        }
        catch (Exception fout)
        {
            _stukStatus.Text = $"Details niet opgehaald: {fout.Message}";
        }
    }

    private async Task DraaiAsync()
    {
        _draai.IsEnabled = false;
        _status.Text = "Meting draait…";
        try
        {
            var label = string.IsNullOrWhiteSpace(_label.Text) && _runLijst.Count == 0 ? "0-meting" : _label.Text.Trim();
            var run = await Tabservice.DraaiMetingAsync(label);
            _label.Text = "";
            await VulAsync(run?.Id);
            _status.Text = run is null
                ? "Meting klaar."
                : $"Meting klaar: {PctAls(run, Model)} met het model, {PctAls(run, Met)} met leerdata (eenvoudig), {Pct(Tab(run, Zonder))} zonder, op {run.Stukken} stukken.";
            App.AppLog.Schrijf("tabstudio", $"Meting gedraaid: {(run is null ? "" : PctAls(run, Model))} model op {run?.Stukken} stukken");
        }
        catch (Exception fout)
        {
            _status.Text = $"Meting mislukt: {fout.Message}";
        }
        finally
        {
            _draai.IsEnabled = true;
        }
    }

    private async Task StartAchtergrondAsync(bool herbouw)
    {
        if (herbouw && (XamlRoot is null || !await Onderdelen.BevestigAsync(XamlRoot, "Leercurve opnieuw opbouwen",
                "Elke mijlpaal wordt opnieuw getraind in drie runs en gemeten. Dat duurt lang en vraagt veel van de processor. De oude modellen blijven bewaard in modellen\\voor_herbouw.",
                ja: "Opnieuw opbouwen")))
        {
            return;
        }

        _hermeet.IsEnabled = _herbouw.IsEnabled = false;
        try
        {
            var gestart = herbouw ? await Tabservice.HerbouwLeercurveAsync() : await Tabservice.HermeetAlleModellenAsync();
            _status.Text = !gestart ? "Er loopt al een hermeting."
                : herbouw ? "De leercurve wordt opnieuw opgebouwd…" : "Alle modellen worden opnieuw gemeten op de huidige referenties…";
            App.AppLog.Schrijf("tabstudio", herbouw ? "Leercurve opnieuw opbouwen gestart" : "Alle modellen opnieuw meten gestart");
            _hermeetPeiler.Start();
        }
        catch (Exception fout)
        {
            _status.Text = $"Starten mislukt: {fout.Message}";
            _hermeet.IsEnabled = _herbouw.IsEnabled = true;
        }
    }

    /// <summary>Toont de voortgang van een lopende hermeting; ververst alles als hij klaar is.</summary>
    private async Task VolgHermetingAsync()
    {
        Leercurve curve;
        try
        {
            curve = await Tabservice.LeercurveAsync();
        }
        catch (Exception)
        {
            return;
        }

        if (curve.Hermeten.Bezig)
        {
            _status.Text = curve.Hermeten.Stap;
            return;
        }

        _hermeetPeiler.Stop();
        _hermeet.IsEnabled = _herbouw.IsEnabled = true;
        await VulAsync(null);
        _status.Text = string.IsNullOrEmpty(curve.Hermeten.Fout) ? curve.Hermeten.Stap : $"Hermeten mislukt: {curve.Hermeten.Fout}";
    }

    // ---------------------------------------------------------------- tabellen

    /// <summary>Een tabelregel met vaste kolombreedtes (-1 = de rest), zodat kop en regels onder elkaar uitlijnen.</summary>
    private static Grid Rij((string Kop, double Breedte)[] kolommen, IEnumerable<string> waarden, bool kop = false, string? tag = null)
    {
        var rij = new Grid { ColumnSpacing = 8, Tag = tag, Padding = new Thickness(kop ? 12 : 0, 0, kop ? 12 : 0, 0) };
        var i = 0;
        foreach (var waarde in waarden)
        {
            var breedte = kolommen[i].Breedte;
            rij.ColumnDefinitions.Add(new ColumnDefinition { Width = breedte < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(breedte) });
            var tekst = new TextBlock
            {
                Text = waarde,
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontSize = Bouw.Maat("FontSizeSmall"),
                Foreground = Bouw.Kleur(kop ? "TextMutedBrush" : "TextPrimaryBrush"),
                HorizontalAlignment = breedte < 0 || i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            };
            if (kop)
            {
                tekst.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            }

            ToolTipService.SetToolTip(tekst, waarde);
            Grid.SetColumn(tekst, i);
            rij.Children.Add(tekst);
            i++;
        }

        return rij;
    }

    private static string Pct(double waarde) => (waarde * 100).ToString("0.0", Bouw.Nl) + "%";

    private static string Pct(double? waarde) => waarde is { } v ? Pct(v) : "-";

    /// <summary>Oudere runs hebben nog geen 'model' (of 'met leerdata'): die methode telt dan niet mee.</summary>
    private static bool Heeft(MeetRun run, string methode) => run.Methodes.TryGetValue(methode, out var s) && s.TabRecall + s.TabPrecisie > 0;

    private static double Tab(MeetRun run, string methode) => run.Methodes.TryGetValue(methode, out var s) ? s.TabF1 : 0;

    private static string PctAls(MeetRun run, string methode) => Heeft(run, methode) ? Pct(Tab(run, methode)) : "-";

    /// <summary>Het beste wat er in deze run gemeten is: het model als dat er was, anders de leerdata-variant.</summary>
    private static string Beste(MeetRun run) => Heeft(run, Model) ? Model : Met;
}
