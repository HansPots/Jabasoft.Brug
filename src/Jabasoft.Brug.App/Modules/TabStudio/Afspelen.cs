using Jabasoft.Brug.App.Modules.ImageFunn;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Modules.TabStudio;

/// <summary>
/// TabStudio &gt; Afspelen: de bibliotheek van gemaakte tabs. Kies een nummer en de <see cref="TabSpeler"/> toont de
/// tab met het origineel of losse sporen, de video ernaast, en noten verbeteren door erop te klikken. Een eigen
/// opname die helemaal is nagekeken, telt mee als leerdata (knop Volledig nagekeken). Overgenomen uit de oude app.
/// </summary>
public sealed class Afspelen : UserControl, IOntvangtTekst, IVerversbaar
{
    private readonly ComboBox _lijst = new() { Header = "Tab", HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Ophalen…" };
    private readonly Button _ververs;
    private readonly Button _nagekeken;
    private readonly ComboBox _stemming = Onderdelen.Keuze("Stemming", Stemmingen.Alle, "0");
    private readonly TextBlock _status = Bouw.Melding("Ophalen…");
    private readonly TabSpeler _speler = new();
    private List<TaakSamenvatting> _taken = [];
    private string? _gewenst;
    private bool _vullen;

    public Afspelen()
    {
        _ververs = Bouw.Knop("Ververs", async (_, _) => await VerversAsync(), "AccentBrushLight");
        _nagekeken = Bouw.Knop("Volledig nagekeken", async (_, _) => await WisselNagekekenAsync());
        _nagekeken.Visibility = Visibility.Collapsed;
        _lijst.SelectionChanged += async (_, _) => await GekozenAsync();
        _stemming.MinWidth = 240;
        _stemming.Visibility = Visibility.Collapsed;
        _stemming.SelectionChanged += async (_, _) => await StemmingGekozenAsync();
        ToolTipService.SetToolTip(_stemming, "De stemming van de opname. Een andere keuze bouwt de tab opnieuw op uit dezelfde gehoorde noten; "
                                             + "verbeteringen die je eerder maakte, horen bij de oude stemming en vervallen dan.");
        _speler.Verbeterd += _ => _status.Text = "Verbetering opgeslagen.";

        var kop = new Grid { ColumnSpacing = 12 };
        kop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        kop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var knoppen = Onderdelen.Knoppen(_stemming, _nagekeken, _ververs);
        knoppen.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(knoppen, 1);
        kop.Children.Add(_lijst);
        kop.Children.Add(knoppen);

        var bibliotheek = Bouw.Paneel("Bibliotheek", new StackPanel { Spacing = 12, Children = { kop, _status } });

        var geheel = new Grid { Margin = new Thickness(32, 24, 32, 32), RowSpacing = 24 };
        geheel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        geheel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(_speler, 1);
        geheel.Children.Add(bibliotheek);
        geheel.Children.Add(_speler);
        Content = geheel;

        Loaded += async (_, _) =>
        {
            if (_taken.Count == 0)
            {
                await VerversAsync();
            }
        };
    }

    /// <summary>Van Nieuwe tab: deze taak tonen.</summary>
    public void Ontvang(string jobId)
    {
        _gewenst = jobId;
        _ = VerversAsync();
    }

    public Task VerversAsync() => VulAsync();

    private async Task VulAsync()
    {
        _ververs.IsEnabled = false;
        _status.Text = "Bibliotheek ophalen…";
        try
        {
            var huidig = _gewenst ?? (_lijst.SelectedItem as ComboBoxItem)?.Tag as string;
            _gewenst = null;
            _taken = await Tabservice.TakenAsync();

            _vullen = true;
            _lijst.Items.Clear();
            foreach (var taak in _taken)
            {
                var toevoeging = taak.Status switch
                {
                    "klaar" when taak.Nagekeken => "  · nagekeken",
                    "klaar" => "",
                    "mislukt" => "  · mislukt",
                    _ => "  · bezig",
                };
                _lijst.Items.Add(new ComboBoxItem { Content = $"{taak.Titel}  ({taak.GemaaktOp.ToLocalTime():d-M-yyyy}){toevoeging}", Tag = taak.JobId });
            }

            _vullen = false;
            _lijst.PlaceholderText = _taken.Count == 0 ? "Nog geen tabs: maak er een op Nieuwe tab." : "Kies een tab";
            _status.Text = $"{_taken.Count} tabs.";

            var kies = _lijst.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == huidig)
                       ?? _lijst.Items.OfType<ComboBoxItem>().FirstOrDefault(i => _taken.First(t => t.JobId == (string)i.Tag).Status == "klaar");
            if (kies is not null)
            {
                _lijst.SelectedItem = kies;
                await GekozenAsync();
            }
        }
        catch (Exception fout)
        {
            _status.Text = $"Bibliotheek niet opgehaald: {fout.Message}";
        }
        finally
        {
            _vullen = false;
            _ververs.IsEnabled = true;
        }
    }

    private TaakSamenvatting? Gekozen() =>
        (_lijst.SelectedItem as ComboBoxItem)?.Tag is string id ? _taken.FirstOrDefault(t => t.JobId == id) : null;

    private async Task GekozenAsync()
    {
        if (_vullen)
        {
            return;
        }

        var taak = Gekozen();
        ToonNagekeken(taak);
        ToonStemming(taak);
        if (taak is null || _speler.Bron?.Id == taak.JobId)
        {
            return;
        }

        if (taak.Status != "klaar")
        {
            await _speler.ToonAsync(null);
            _status.Text = taak.Status == "mislukt" ? await FoutVanAsync(taak.JobId) : "Deze tab wordt nog gemaakt.";
            return;
        }

        _status.Text = taak.Bron;
        await _speler.ToonAsync(new TaakTabbron(taak.JobId));
    }

    private static async Task<string> FoutVanAsync(string jobId)
    {
        try
        {
            return $"Mislukt: {(await Tabservice.StatusAsync(jobId)).Foutmelding}";
        }
        catch (Exception fout)
        {
            return $"Mislukt (de reden kon niet opgehaald worden: {fout.Message}).";
        }
    }

    private void ToonStemming(TaakSamenvatting? taak)
    {
        _vullen = true;
        _stemming.Visibility = taak is { Status: "klaar" } ? Visibility.Visible : Visibility.Collapsed;
        Onderdelen.Kies(_stemming, (taak?.Stemming ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture));
        _vullen = false;
    }

    /// <summary>Andere stemming gekozen: de service bouwt de tab opnieuw op, daarna de speler opnieuw laden.</summary>
    private async Task StemmingGekozenAsync()
    {
        if (_vullen || Gekozen() is not { Status: "klaar" } taak)
        {
            return;
        }

        var stemming = int.Parse(Onderdelen.Gekozen(_stemming), System.Globalization.CultureInfo.InvariantCulture);
        if (stemming == taak.Stemming)
        {
            return;
        }

        _stemming.IsEnabled = false;
        _status.Text = "Tab opnieuw opbouwen in de nieuwe stemming…";
        try
        {
            var stand = await Tabservice.ZetStemmingAsync(taak.JobId, stemming);
            taak.Stemming = stand.Stemming;
            await _speler.ToonAsync(new TaakTabbron(taak.JobId));
            _status.Text = $"Stemming: {Stemmingen.Alle.First(s => s.Tag == stemming.ToString(System.Globalization.CultureInfo.InvariantCulture)).Naam}.";
            App.AppLog.Schrijf("tabstudio", $"{taak.Titel}: stemming {stemming}");
        }
        catch (Exception fout)
        {
            _status.Text = $"Stemming wijzigen mislukt: {fout.Message}";
            ToonStemming(taak);
        }
        finally
        {
            _stemming.IsEnabled = true;
        }
    }

    /// <summary>De nakijkknop alleen bij een klare eigen opname; de tekst zegt wat een klik doet.</summary>
    private void ToonNagekeken(TaakSamenvatting? taak)
    {
        _nagekeken.Visibility = taak is { Eigen: true, Status: "klaar" } ? Visibility.Visible : Visibility.Collapsed;
        _nagekeken.Content = taak?.Nagekeken == true ? "Nagekeken ✓ - terugzetten" : "Volledig nagekeken";
        ToolTipService.SetToolTip(_nagekeken, taak?.Nagekeken == true
            ? "Deze opname telt mee als leerdata. Klik om hem er weer uit te halen."
            : "Alle noten zijn nagekeken en verbeterd: gebruik deze opname als leerdata.");
    }

    private async Task WisselNagekekenAsync()
    {
        if (Gekozen() is not { } taak)
        {
            return;
        }

        _nagekeken.IsEnabled = false;
        try
        {
            var stand = await Tabservice.ZetNagekekenAsync(taak.JobId, !taak.Nagekeken);
            taak.Nagekeken = stand.Nagekeken;
            ToonNagekeken(taak);
            _status.Text = taak.Nagekeken ? "Deze opname telt nu mee als leerdata." : "Deze opname telt niet meer mee als leerdata.";
            App.AppLog.Schrijf("tabstudio", $"{taak.Titel}: {(taak.Nagekeken ? "nagekeken, leerdata" : "niet meer nagekeken")}");
        }
        catch (Exception fout)
        {
            _status.Text = $"Niet gelukt: {fout.Message}";
        }
        finally
        {
            _nagekeken.IsEnabled = true;
        }
    }
}
