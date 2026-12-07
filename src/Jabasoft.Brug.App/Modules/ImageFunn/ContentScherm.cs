using Jabasoft.Brug.App.Layout;
using Jabasoft.Brug.App.Paginas;
using Microsoft.Data.SqlClient;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// ImageFunn › Content: alle gemaakte beelden, video's en films plus de filmonderdelen en de werkmappen, in groepen en met labels.
/// Links de groepen (aan = zichtbaar in de andere ImageFunn-schermen), in het midden het raster met filters, rechts
/// wat gekozen is: bekijken, indelen, doorsturen of verwijderen. Wat uit staat (groep uit) is hier ook niet te zien.
/// </summary>
public sealed partial class ContentScherm : UserControl, IVerversbaar
{
    private const int AlleGroepen = -1;
    private const int ZonderGroep = 0;
    private const string VoorkeurSoort = "ImageFunn.Content.Soort";
    private const string VoorkeurSorteer = "ImageFunn.Content.Sorteer";
    private const string VoorkeurDatum = "ImageFunn.Content.Datum";

    // Midden: filters en raster.
    private readonly ComboBox _soort;
    private readonly ComboBox _label = new() { Header = "Label", MinWidth = 200 };
    private readonly ComboBox _model = new() { Header = "Model", MinWidth = 200 };
    private readonly ComboBox _datum;
    private readonly ComboBox _sorteer;
    private readonly TextBox _zoek = new() { Header = "Zoeken", PlaceholderText = "in prompt, titel of label", Width = 320 };
    private readonly TextBlock _status = Bouw.Melding("Ophalen…");
    private readonly Inhoudsraster _raster = new();

    // Links: groepen.
    private readonly StackPanel _groeplijst = new() { Spacing = 8 };
    private readonly TextBox _groepnaam = new() { Header = "Naam van de groep", MaxLength = 100 };
    private readonly Button _groepNieuw;
    private readonly Button _groepHernoem;
    private readonly Button _groepWeg;
    private readonly TextBlock _groepMelding = Bouw.Melding("");

    private List<Inhoudsitem> _alle = [];
    private IReadOnlyList<Inhoudsgroep> _groepen = [];
    private int _groepFilter = AlleGroepen;
    private string? _databaseFout;
    private bool _gelezen;
    private bool _vullen;

    public ContentScherm()
    {
        _soort = Onderdelen.Keuze(
            "Soort",
            new[] { ("", "Alles") }.Concat(Enum.GetValues<Inhoudsoort>().Select(s => (s.ToString(), Inhoudsitem.Naam(s)))),
            Voorkeuren.Lees(VoorkeurSoort, ""));
        _soort.MinWidth = 200;
        _soort.SelectionChanged += (_, _) =>
        {
            Voorkeuren.Bewaar(VoorkeurSoort, Onderdelen.Gekozen(_soort));
            Filter();
        };
        _label.SelectionChanged += (_, _) =>
        {
            if (!_vullen)
            {
                Filter();
            }
        };
        _model.SelectionChanged += (_, _) =>
        {
            if (!_vullen)
            {
                Filter();
            }
        };
        _datum = Onderdelen.Keuze(
            "Gemaakt",
            [("", "Altijd"), ("1", "Vandaag"), ("7", "Laatste 7 dagen"), ("30", "Laatste 30 dagen")],
            Voorkeuren.Lees(VoorkeurDatum, ""));
        _datum.MinWidth = 160;
        _datum.SelectionChanged += (_, _) =>
        {
            Voorkeuren.Bewaar(VoorkeurDatum, Onderdelen.Gekozen(_datum));
            Filter();
        };
        _sorteer = Onderdelen.Keuze(
            "Sorteren",
            [("nieuw", "Nieuwste eerst"), ("oud", "Oudste eerst"), ("model", "Model (A-Z)"), ("modelNieuw", "Model, daarbinnen nieuwste")],
            Voorkeuren.Lees(VoorkeurSorteer, "nieuw"));
        _sorteer.MinWidth = 200;
        _sorteer.SelectionChanged += (_, _) =>
        {
            Voorkeuren.Bewaar(VoorkeurSorteer, Onderdelen.Gekozen(_sorteer));
            Filter();
        };
        _zoek.TextChanged += (_, _) => Filter();
        _raster.KeuzeGewijzigd += ToonKeuze;

        // ---- groepen
        _groepNieuw = Bouw.Knop("Nieuwe groep", async (_, _) => await NieuweGroepAsync());
        _groepHernoem = Bouw.Knop("Hernoem", async (_, _) => await HernoemGroepAsync(), "AccentBrushLight");
        _groepWeg = Bouw.Knop("Verwijder groep", async (_, _) => await VerwijderGroepAsync(), "TextMutedBrush");
        var groepen = new StackPanel
        {
            Spacing = 14,
            Children =
            {
                Bouw.Melding("Aan = zichtbaar in de andere ImageFunn-schermen. Klik op een groep om alleen die te zien."),
                _groeplijst, Bouw.Scheiding(), _groepnaam, _groepNieuw, Onderdelen.Knoppen(_groepHernoem, _groepWeg), _groepMelding,
            },
        };

        var filters = Onderdelen.Knoppen(_soort, _model, _label, _datum, _sorteer, _zoek);
        var midden = Blokkenraster.Vul((filters, false), (_status, false), (_raster, true));
        midden.RowSpacing = 10;

        Content = new Blokkenraster("imagefunn.content",
            Blokkenraster.Kolom(340, Blokkenraster.Deel(Blokkenraster.Rek(Bouw.Paneel("Groepen", groepen)))),
            Blokkenraster.Rest(1, Blokkenraster.Deel(Bouw.Paneel("Content", midden))),
            Blokkenraster.Kolom(480, Blokkenraster.Deel(Bouw.Paneel("Gekozen", MaakKeuzepaneel()))));

        BouwGroepen();
        ToonKeuze();
        Loaded += async (_, _) => await VerversAsync();
        Unloaded += (_, _) => _speler.MediaPlayer?.Pause();
    }

    /// <summary>Leest de uitvoermap en de indeling opnieuw (ook via de verversknop in de actiebalk).</summary>
    public async Task VerversAsync()
    {
        try
        {
            var gevonden = await Task.Run(Inhoudsbibliotheek.Zoek);

            // Wat er al was, blijft hetzelfde object: dan blijven miniatuur, keuze en plek in het raster.
            var bekend = _alle.ToDictionary(i => i.Sleutel, StringComparer.OrdinalIgnoreCase);
            // Een werkmap die gegroeid is, krijgt een andere titel en dus wel een nieuw object.
            _alle = [.. gevonden.Select(i => bekend.GetValueOrDefault(i.Sleutel) is { } oud && oud.Titel == i.Titel ? oud : i)
                .OrderByDescending(i => i.Gemaakt)];
            _gelezen = true;
            await HerindeelAsync();
        }
        catch (Exception fout)
        {
            _status.Text = $"De inhoud kon niet geladen worden: {fout.Message}";
        }
    }

    /// <summary>Haalt groepen en labels opnieuw op en tekent alles bij.</summary>
    private async Task HerindeelAsync()
    {
        try
        {
            var indeling = await Inhoudsopslag.LeesAsync();
            _groepen = indeling.Groepen;
            var perId = _groepen.ToDictionary(g => g.Id);
            foreach (var item in _alle)
            {
                var groep = indeling.Groep.TryGetValue(item.Sleutel, out var id) ? perId.GetValueOrDefault(id) : null;
                item.ZetIndeling(groep, indeling.Labels.GetValueOrDefault(item.Sleutel) ?? []);
            }

            _databaseFout = null;
        }
        catch (Exception fout)
        {
            _databaseFout = fout.Message;
        }

        if (_groepFilter > 0 && _groepen.All(g => g.Id != _groepFilter))
        {
            _groepFilter = AlleGroepen;
        }

        BouwGroepen();
        VulLabelfilter();
        VulModelfilter();
        Filter();
        ToonKeuze();
    }

    private void Filter()
    {
        if (!_gelezen)
        {
            return;
        }

        var soort = Onderdelen.Gekozen(_soort);
        var label = Onderdelen.Gekozen(_label);
        var model = Onderdelen.Gekozen(_model);
        var zoek = _zoek.Text.Trim();
        var sinds = int.TryParse(Onderdelen.Gekozen(_datum), out var dagen)
            ? (dagen == 1 ? DateTimeOffset.Now.Date : DateTimeOffset.Now.Date.AddDays(-(dagen - 1)))
            : (DateTime?)null;
        bool Bevat(string tekst) => tekst.Contains(zoek, StringComparison.CurrentCultureIgnoreCase);

        // Wat uit staat (groep uit) is hier niet te zien; alleen de groep weer aanzetten brengt het terug.
        var lijst = _alle.Where(i =>
                !i.Verborgen
                && (soort.Length == 0 || i.Soort.ToString() == soort)
                && _groepFilter switch
                {
                    AlleGroepen => true,
                    ZonderGroep => i.Groep is null,
                    _ => i.Groep?.Id == _groepFilter,
                }
                && (model.Length == 0 || (model == GeenModel ? i.Model.Length == 0 : string.Equals(i.Model, model, StringComparison.OrdinalIgnoreCase)))
                && (sinds is null || i.Gemaakt.LocalDateTime >= sinds)
                && (label.Length == 0 || i.Labels.Contains(label, StringComparer.CurrentCultureIgnoreCase))
                && (zoek.Length == 0 || Bevat(i.Titel) || Bevat(i.Prompt) || i.Labels.Any(Bevat)))
            .ToList();
        lijst = Sorteer(lijst, Onderdelen.Gekozen(_sorteer));

        var uit = _alle.Count(i => i.Verborgen);
        _status.Text = _databaseFout is not null
            ? $"Groepen en labels zijn niet beschikbaar (database): {_databaseFout}"
            : _alle.Count == 0
                ? "Nog niets gemaakt."
                : $"{lijst.Count} van {_alle.Count - uit} getoond{(uit > 0 ? $" · {uit} verborgen (groep uit)" : "")}. Ctrl of Shift + klik kiest er meer.";
        _raster.Zet(lijst);
    }

    private const string GeenModel = "-";

    private static List<Inhoudsitem> Sorteer(List<Inhoudsitem> lijst, string volgorde) => volgorde switch
    {
        "oud" => [.. lijst.OrderBy(i => i.Gemaakt)],
        "model" => [.. lijst.OrderBy(i => i.Model.Length == 0).ThenBy(i => i.Model, StringComparer.CurrentCultureIgnoreCase).ThenByDescending(i => i.Gemaakt)],
        "modelNieuw" => [.. lijst.OrderByDescending(i => i.Gemaakt).GroupBy(i => i.Model, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Max(i => i.Gemaakt)).SelectMany(g => g)],
        _ => [.. lijst.OrderByDescending(i => i.Gemaakt)],
    };

    private void VulModelfilter()
    {
        var gekozen = Onderdelen.Gekozen(_model);
        _vullen = true;
        _model.Items.Clear();
        _model.Items.Add(new ComboBoxItem { Content = "Alle modellen", Tag = "" });
        foreach (var groep in _alle.Where(i => i.Model.Length > 0).GroupBy(i => i.Model, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            _model.Items.Add(new ComboBoxItem { Content = $"{groep.Key} ({groep.Count()})", Tag = groep.Key });
        }

        if (_alle.Any(i => i.Model.Length == 0))
        {
            _model.Items.Add(new ComboBoxItem { Content = $"Onbekend ({_alle.Count(i => i.Model.Length == 0)})", Tag = GeenModel });
        }

        Onderdelen.Kies(_model, gekozen);
        if (_model.SelectedIndex < 0)
        {
            _model.SelectedIndex = 0;
        }

        _vullen = false;
    }

    private void VulLabelfilter()
    {
        var gekozen = Onderdelen.Gekozen(_label);
        _vullen = true;
        _label.Items.Clear();
        _label.Items.Add(new ComboBoxItem { Content = "Alle labels", Tag = "" });
        foreach (var label in AlleLabels())
        {
            _label.Items.Add(new ComboBoxItem { Content = label, Tag = label });
        }

        Onderdelen.Kies(_label, gekozen);
        if (_label.SelectedIndex < 0)
        {
            _label.SelectedIndex = 0;
        }

        _vullen = false;
    }

    private IEnumerable<string> AlleLabels() =>
        _alle.SelectMany(i => i.Labels).Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase);

    // ---------------------------------------------------------------- groepen

    private void BouwGroepen()
    {
        _groeplijst.Children.Clear();
        _groeplijst.Children.Add(Groepregel(AlleGroepen, "Alles", _alle.Count, null));
        _groeplijst.Children.Add(Groepregel(ZonderGroep, "Zonder groep", _alle.Count(i => i.Groep is null), null));
        foreach (var groep in _groepen)
        {
            _groeplijst.Children.Add(Groepregel(groep.Id, groep.Naam, _alle.Count(i => i.Groep?.Id == groep.Id), groep));
        }

        var database = _databaseFout is null;
        _groepNieuw.IsEnabled = database;
        _groepHernoem.IsEnabled = _groepWeg.IsEnabled = database && _groepFilter > 0;
    }

    private Grid Groepregel(int id, string naam, int aantal, Inhoudsgroep? groep)
    {
        var knop = Bouw.Knop($"{naam}  ({aantal})", (_, _) =>
        {
            _groepFilter = id;
            _groepnaam.Text = groep?.Naam ?? "";
            _groepMelding.Text = "";
            BouwGroepen();
            Filter();
        }, id == _groepFilter ? "AccentBrush" : "AccentBrushLight");
        knop.HorizontalAlignment = HorizontalAlignment.Stretch;
        knop.HorizontalContentAlignment = HorizontalAlignment.Left;

        var regel = new Grid { ColumnSpacing = 12 };
        regel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        regel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        regel.Children.Add(knop);

        if (groep is not null)
        {
            // Eerst de stand zetten, dan pas luisteren.
            var schakelaar = new ToggleSwitch { IsOn = groep.Zichtbaar, OnContent = "Aan", OffContent = "Uit", MinWidth = 0 };
            schakelaar.Toggled += async (_, _) => await WijzigAsync(() => Inhoudsopslag.ZetZichtbaarAsync(groep.Id, schakelaar.IsOn));
            ToolTipService.SetToolTip(schakelaar, "Uit: de inhoud van deze groep is niet te zien in de andere ImageFunn-schermen.");
            Grid.SetColumn(schakelaar, 1);
            regel.Children.Add(schakelaar);
        }

        return regel;
    }

    private async Task NieuweGroepAsync()
    {
        if (Groepnaam() is { } naam)
        {
            await WijzigAsync(() => Inhoudsopslag.MaakGroepAsync(naam));
        }
    }

    private async Task HernoemGroepAsync()
    {
        var id = _groepFilter;
        if (id > 0 && Groepnaam() is { } naam)
        {
            await WijzigAsync(() => Inhoudsopslag.HernoemGroepAsync(id, naam));
        }
    }

    private async Task VerwijderGroepAsync()
    {
        if (_groepen.FirstOrDefault(g => g.Id == _groepFilter) is not { } groep
            || !await Onderdelen.BevestigAsync(XamlRoot, $"Groep \"{groep.Naam}\" verwijderen?",
                "De beelden en video's zelf blijven bestaan; ze komen zonder groep"
                + (groep.Zichtbaar ? "." : " en zijn daarmee weer zichtbaar in de andere schermen.")))
        {
            return;
        }

        _groepnaam.Text = "";
        await WijzigAsync(() => Inhoudsopslag.VerwijderGroepAsync(groep.Id));
    }

    private string? Groepnaam()
    {
        var naam = _groepnaam.Text.Trim();
        _groepMelding.Text = naam.Length == 0 ? "Typ eerst een naam." : "";
        return naam.Length == 0 ? null : naam;
    }

    /// <summary>Voert een wijziging in de database uit en tekent daarna alles bij; een fout komt onder de groepen.</summary>
    private async Task WijzigAsync(Func<Task> wijziging)
    {
        try
        {
            await wijziging();
            _groepMelding.Text = "";
        }
        catch (SqlException fout) when (fout.Number is 2601 or 2627)
        {
            _groepMelding.Text = "Die naam bestaat al.";
        }
        catch (Exception fout)
        {
            _groepMelding.Text = $"Bewaren mislukt: {fout.Message}";
        }

        await HerindeelAsync();
    }
}
