using Jabasoft.Brug.App.Layout;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// ImageFunn &gt; Prompt, onderdeel Verbeteren: een omschrijving (in elke taal) door een taalmodel laten omschrijven
/// tot een Engelse prompt voor een beeld- of videomodel, met hetzelfde <see cref="Promptschrijver"/> als de knop
/// "Verbeter / vertaal" in de andere schermen, maar met een zelf gekozen taalmodel. Zo is naast elkaar te zien welk model
/// de beste prompts schrijft; het resultaat blijft bewerkbaar en gaat met een knop naar Tekst naar beeld.
/// </summary>
public sealed class VerbeterScherm : UserControl
{
    private static readonly (string Tag, string Naam)[] Soorten =
    [
        ("beeld", "Beeld (tekst naar beeld)"),
        ("scene", "Videoscène (tekst naar video)"),
        ("beweging", "Beweging bij een beeld (beeld naar video)"),
    ];

    private readonly TextBox _bron = new()
    {
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        MinHeight = 220,
        PlaceholderText = "Beschrijf wat je wilt, in je eigen woorden en in elke taal.",
    };

    private readonly ComboBox _soort = Onderdelen.Keuze("Waarvoor is de prompt?", Soorten, "beeld");
    private readonly ComboBox _beeldmodel = Onderdelen.Keuze("Beeldmodel (bepaalt de lengte en de schrijfwijze)", TekstNaarBeeld.Beeldmodellen, "realvis");
    private readonly ComboBox _model = Modelkeuze.Maak("ImageFunn.Verbeteren.Model");
    private readonly Button _verbeter;
    private readonly Button _stop;
    private readonly ProgressBar _bezig = new() { IsIndeterminate = true, Visibility = Visibility.Collapsed };
    private readonly TextBlock _status = Bouw.Melding("Klaar.");
    private readonly TextBox _resultaat = new()
    {
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        MinHeight = 220,
        PlaceholderText = "Hier komt de prompt.",
    };

    private readonly Button _kopieer;
    private readonly Button _naarBeeld;
    private readonly Promptvolger _prompt;

    public VerbeterScherm()
    {
        ScrollViewer.SetVerticalScrollBarVisibility(_bron, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(_resultaat, ScrollBarVisibility.Auto);
        _soort.SelectionChanged += (_, _) => PasAan();

        _verbeter = Bouw.Knop("Maak prompt", (_, _) => Verbeter(), "AccentBrushLight");
        ToolTipService.SetToolTip(_verbeter, "Gaat via de wachtrij; een prompt gaat voor bij de eerstvolgende modelwissel.");
        _prompt = new Promptvolger(this, PromptStand);
        _stop = Bouw.Knop("Stop", (_, _) => _prompt.Stop());
        _stop.IsEnabled = false;

        var links = new StackPanel
        {
            Spacing = 16,
            Children = { _bron, _soort, _beeldmodel, _model, Onderdelen.Knoppen(_verbeter, _stop), _bezig, _status },
        };

        _kopieer = Bouw.Knop("Kopieer", (_, _) => Kopieer());
        _naarBeeld = Bouw.Knop("Maak er een beeld van", (_, _) => Doorgeven.TekstNaar("imagefunn.tekstnaarbeeld", _resultaat.Text.Trim()));
        ToolTipService.SetToolTip(_naarBeeld, "Zet deze prompt in Tekst naar beeld.");
        _kopieer.IsEnabled = _naarBeeld.IsEnabled = false;
        _resultaat.TextChanged += (_, _) => PasAan();
        var rechts = new StackPanel { Spacing = 12, Children = { _resultaat, Onderdelen.Knoppen(_kopieer, _naarBeeld) } };

        Content = new Blokkenraster("imagefunn.verbeteren",
            Blokkenraster.Rest(1, Blokkenraster.Deel(Blokkenraster.Rek(Bouw.Paneel("Omschrijving", links)))),
            Blokkenraster.Rest(1, Blokkenraster.Deel(Blokkenraster.Rek(Bouw.Paneel("Prompt", rechts)))));

        PasAan();
    }

    /// <summary>Tekst van een ander scherm in het bronvak zetten.</summary>
    public void Ontvang(string tekst)
    {
        _bron.Text = tekst;
        _status.Text = "Tekst overgenomen.";
    }

    /// <summary>Het beeldmodel telt alleen bij een beeldprompt; "naar beeld" kan alleen daarvoor.</summary>
    private void PasAan()
    {
        var beeld = Onderdelen.Gekozen(_soort) == "beeld";
        _beeldmodel.Visibility = beeld ? Visibility.Visible : Visibility.Collapsed;
        _kopieer.IsEnabled = _resultaat.Text.Length > 0;
        _naarBeeld.IsEnabled = beeld && _resultaat.Text.Length > 0;
        _naarBeeld.Visibility = beeld ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Verbeter()
    {
        var tekst = _bron.Text.Trim();
        if (tekst.Length == 0)
        {
            _status.Text = "Schrijf eerst wat je wilt.";
            return;
        }

        var soort = Onderdelen.Gekozen(_soort) switch
        {
            "scene" => Promptsoort.Scene,
            "beweging" => Promptsoort.Beweging,
            _ => Promptsoort.Beeld,
        };
        var beeldmodel = soort == Promptsoort.Beeld ? Onderdelen.Gekozen(_beeldmodel) : null;
        var taalmodel = Modelkeuze.Gekozen(_model);

        _prompt.Vraag(tekst, soort, beeldmodel, taalmodel);
    }

    /// <summary>De stand van de prompt in de wachtrij; is hij klaar, dan komt hij in het vak Prompt.</summary>
    private void PromptStand(WachtrijTaak? taak)
    {
        var wacht = taak?.Status is WachtrijTaak.Wachtend or WachtrijTaak.Bezig;
        _verbeter.IsEnabled = _model.IsEnabled = !wacht;
        _stop.IsEnabled = wacht;
        _bezig.Visibility = taak?.Status == WachtrijTaak.Bezig ? Visibility.Visible : Visibility.Collapsed;
        if (taak is null || taak.Status == WachtrijTaak.Gestopt)
        {
            _status.Text = "Gestopt.";
        }
        else if (wacht)
        {
            _status.Text = Promptvolger.Wachttekst(taak);
        }
        else if (taak.Tekst is not { } prompt || taak.Status != WachtrijTaak.Klaar)
        {
            _status.Text = taak.Melding ?? "Mislukt.";
        }
        else
        {
            _resultaat.Text = prompt;
            var duur = taak is { GestartOp: { } start, KlaarOp: { } klaar } ? $" in {Bouw.Duur(klaar - start)}" : "";
            _status.Text = $"Klaar{duur} - {taak.Melding}.";
        }
    }

    private void Kopieer()
    {
        var pakket = new DataPackage();
        pakket.SetText(_resultaat.Text);
        Clipboard.SetContent(pakket);
        _status.Text = "Gekopieerd naar het klembord.";
    }
}
