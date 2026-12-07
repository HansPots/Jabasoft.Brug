using Jabasoft.Brug.App.Layout;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Media.Core;
using Windows.Storage;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>Het rechterpaneel van ImageFunn › Content: wat gekozen is bekijken, indelen, doorsturen en verwijderen.</summary>
public sealed partial class ContentScherm
{
    private readonly TextBlock _niets = Bouw.Melding("Klik op een beeld of video om het te bekijken. Met Ctrl of Shift kies je er meer, om ze samen in te delen of te verwijderen.");
    private readonly Image _voorbeeld = new() { Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform };
    private readonly Grid _beeldvlak = new() { Visibility = Visibility.Collapsed };
    private readonly MediaPlayerElement _speler = new() { AreTransportControlsEnabled = true, AutoPlay = true };
    private readonly Grid _infotabel = new() { ColumnSpacing = 14, RowSpacing = 6 };
    private readonly TextBlock _promptTekst = new() { Style = Bouw.Stijl("WaardeStijl"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    private readonly ComboBox _groepkeuze = new() { Header = "Groep", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _labellijst = new() { Spacing = 6 };
    private readonly AutoSuggestBox _nieuwLabel = new() { Header = "Label toevoegen", PlaceholderText = "typ een label en druk op Enter" };
    private readonly TextBlock _keuzeMelding = Bouw.Melding("");
    private readonly SelectorBarItem _tabBeeld = new() { Text = "Beeld", IsSelected = true };
    private readonly SelectorBarItem _tabInfo = new() { Text = "Info" };
    private readonly SelectorBarItem _tabIndeling = new() { Text = "Indelen" };
    private SelectorBar _tabs = null!;
    private SelectorBarItem? _enkeleTab;
    private bool _meerGekozen;
    private Grid _weergaven = null!;
    private FrameworkElement _beeldweergave = null!;
    private FrameworkElement _infoweergave = null!;
    private FrameworkElement _indelingweergave = null!;
    private StackPanel _meerdeel = null!;
    private Button _verwijderMeer = null!;
    private Button _naarVideoMeer = null!;
    private Button _naarVideo = null!;
    private Button _naarTekst = null!;
    private Button _naarFilm = null!;

    /// <summary>De sleutel van wat nu in het voorbeeld staat; zo herstart een video niet bij het wijzigen van een label.</summary>
    private string? _inVoorbeeld;

    /// <summary>
    /// Wat gekozen is, in drie tabbladen die elk zonder scrollen passen: Beeld (voorbeeld met zoom en de acties), Info
    /// (alles wat bekend is als tabel, met de prompt) en Indelen (groep en labels). Bij meer dan één gekozen item
    /// blijft alleen Indelen over, met samen verwijderen.
    /// </summary>
    private Grid MaakKeuzepaneel()
    {
        // Een beeld is in te zoomen (Ctrl+scrollwiel, slepen, dubbelklik = passend); het vlak staat alleen bij een beeld.
        _beeldvlak.Children.Add(new Zoomvlak(_voorbeeld, _voorbeeld));
        _voorbeeld.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => _beeldvlak.Visibility = _voorbeeld.Visibility);
        _infotabel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 84 });
        _infotabel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _groepkeuze.SelectionChanged += async (_, _) =>
        {
            if (!_vullen && _groepkeuze.SelectedItem is ComboBoxItem { Tag: int id })
            {
                var sleutels = _raster.Keuze.Select(i => i.Sleutel).ToList();
                await DeelInAsync(() => Inhoudsopslag.ZetGroepAsync(sleutels, id == ZonderGroep ? null : id));
            }
        };
        _nieuwLabel.TextChanged += (vak, e) =>
        {
            if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            {
                vak.ItemsSource = AlleLabels().Where(l => l.Contains(vak.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList();
            }
        };
        _nieuwLabel.QuerySubmitted += async (_, e) => await LabelErbijAsync(e.ChosenSuggestion as string ?? e.QueryText);
        var erbij = Bouw.Knop("Label erbij", async (_, _) => await LabelErbijAsync(_nieuwLabel.Text));

        _naarVideo = Bouw.Knop("Laat bewegen", (_, _) => Stuur("imagefunn.beeldnaarvideo"), "AccentBrushLight");
        _naarTekst = Bouw.Knop("Beschrijf", (_, _) => Stuur("imagefunn.beeldnaartekst"), "AccentBrushLight");
        _naarFilm = Bouw.Knop("Gebruik in film", (_, _) => Stuur("imagefunn.film"), "AccentBrushLight");

        // ---- Beeld: het voorbeeld vult de hoogte, de acties staan eronder.
        var acties = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                Onderdelen.Knoppen(_naarVideo, _naarTekst, _naarFilm),
                Onderdelen.Knoppen(
                    Bouw.Knop("Toon in map", (_, _) => Onderdelen.ToonInMap(_raster.Keuze.FirstOrDefault()?.Bestand)),
                    Bouw.Knop("Verwijderen", async (_, _) => await VerwijderAsync(), "TextMutedBrush")),
            },
        };
        _beeldweergave = Blokkenraster.Vul((new Grid { MinHeight = 220, Children = { _beeldvlak, _speler } }, true), (acties, false));

        // ---- Info: alles wat bekend is, daaronder de prompt.
        var kopieer = Bouw.Knop("Kopieer prompt", (_, _) =>
        {
            var pakket = new DataPackage();
            pakket.SetText(_promptTekst.Text);
            Clipboard.SetContent(pakket);
        }, "AccentBrushLight");
        _infoweergave = Blokkenraster.Rol(new StackPanel
        {
            Spacing = 14,
            Children = { _infotabel, Bouw.Scheiding(), Bouw.Tekst("PROMPT", "LabelStijl"), _promptTekst, kopieer },
        });

        // ---- Indelen: groep en labels; bij meer dan één gekozen item ook samen verwijderen.
        _verwijderMeer = Bouw.Knop("Verwijderen", async (_, _) => await VerwijderAsync(), "TextMutedBrush");
        _naarVideoMeer = Bouw.Knop("Laat bewegen", (_, _) =>
        {
            var paden = _raster.Keuze.Where(i => i.IsBeeld && !i.Verborgen).Select(i => i.Bestand).ToList();
            if (paden.Count > 0)
            {
                Doorgeven.NaarMeer("imagefunn.beeldnaarvideo", paden);
            }
        }, "AccentBrushLight");
        ToolTipService.SetToolTip(_naarVideoMeer, "Stuurt de gekozen beelden naar Beeld naar video: elk wordt een eigen video, met dezelfde tekst en instellingen. Video's en uitgezette items gaan niet mee.");
        _meerdeel = new StackPanel { Spacing = 12, Children = { _naarVideoMeer, _verwijderMeer, Bouw.Scheiding() } };
        _indelingweergave = Blokkenraster.Rol(new StackPanel
        {
            Spacing = 12,
            Children = { _meerdeel, _groepkeuze, Bouw.Tekst("LABELS", "LabelStijl"), _labellijst, _nieuwLabel, erbij },
        });

        _weergaven = new Grid { Children = { _beeldweergave, _infoweergave, _indelingweergave } };
        _tabs = new SelectorBar { Items = { _tabBeeld, _tabInfo, _tabIndeling } };
        _tabs.SelectionChanged += (_, _) =>
        {
            if (!_meerGekozen && _tabs.SelectedItem is SelectorBarItem gekozen)
            {
                _enkeleTab = gekozen;
            }

            ToonTab();
        };
        ToonTab();

        return Blokkenraster.Vul((_niets, false), (_tabs, false), (_weergaven, true), (_keuzeMelding, false));
    }

    private void ToonTab()
    {
        var gekozen = _tabs.SelectedItem;
        _beeldweergave.Visibility = gekozen == _tabBeeld ? Visibility.Visible : Visibility.Collapsed;
        _infoweergave.Visibility = gekozen == _tabInfo ? Visibility.Visible : Visibility.Collapsed;
        _indelingweergave.Visibility = gekozen == _tabIndeling ? Visibility.Visible : Visibility.Collapsed;
        if (gekozen != _tabBeeld)
        {
            // Een video speelt anders door achter een ander tabblad.
            _speler.MediaPlayer?.Pause();
        }
    }

    private void VulInfo(Inhoudsitem item)
    {
        _infotabel.Children.Clear();
        _infotabel.RowDefinitions.Clear();
        var regels = new List<(string Naam, string Waarde)>
        {
            ("Soort", item.Soortnaam),
            ("Gemaakt", $"{item.Gemaakt.LocalDateTime:dd-MM-yyyy HH:mm}"),
        };
        foreach (var eigenschap in item.Eigenschappen)
        {
            var scheiding = eigenschap.IndexOf(": ", StringComparison.Ordinal);
            regels.Add(scheiding > 0 ? (eigenschap[..scheiding], eigenschap[(scheiding + 2)..]) : ("", eigenschap));
        }

        regels.Add(("Bestand", item.Sleutel));
        foreach (var (naam, waarde) in regels)
        {
            _infotabel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var rij = _infotabel.RowDefinitions.Count - 1;
            var links = Bouw.Tekst(naam.ToUpper(Bouw.Nl), "LabelStijl");
            links.VerticalAlignment = VerticalAlignment.Top;
            var rechts = Bouw.Tekst(waarde, "WaardeStijl", true);
            rechts.IsTextSelectionEnabled = true;
            Grid.SetRow(links, rij);
            Grid.SetRow(rechts, rij);
            Grid.SetColumn(rechts, 1);
            _infotabel.Children.Add(links);
            _infotabel.Children.Add(rechts);
        }

        _promptTekst.Text = item.Prompt.Length > 0 ? item.Prompt : "(geen prompt bekend)";
    }

    private void ToonKeuze()
    {
        // Wordt tijdens het opbouwen van de pagina al aangeroepen.
        if (_tabs is null)
        {
            return;
        }

        var keuze = _raster.Keuze;
        _meerGekozen = keuze.Count > 1;
        _niets.Visibility = keuze.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _tabs.Visibility = _weergaven.Visibility = keuze.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _tabBeeld.Visibility = _tabInfo.Visibility = _meerGekozen ? Visibility.Collapsed : Visibility.Visible;
        _meerdeel.Visibility = _meerGekozen ? Visibility.Visible : Visibility.Collapsed;
        _verwijderMeer.Content = new TextBlock { Text = $"VERWIJDER {keuze.Count} ITEMS", CharacterSpacing = 100 };
        var bewegen = keuze.Count(i => i.IsBeeld && !i.Verborgen);
        _naarVideoMeer.Content = new TextBlock { Text = $"LAAT {bewegen} BEELDEN BEWEGEN", CharacterSpacing = 100 };
        _naarVideoMeer.IsEnabled = bewegen > 0;

        // Meer dan één: alleen Indelen; weer één: het tabblad van daarvoor.
        var doel = _meerGekozen ? _tabIndeling : _enkeleTab ?? _tabBeeld;
        if (keuze.Count > 0 && _tabs.SelectedItem != doel)
        {
            _tabs.SelectedItem = doel;
        }

        var een = keuze.Count == 1 ? keuze[0] : null;
        if (een?.Sleutel != _inVoorbeeld)
        {
            _keuzeMelding.Text = "";
            _ = ToonVoorbeeldAsync(een);
        }

        if (een is not null)
        {
            VulInfo(een);

            // Wat uit staat, gaat niet naar een ander scherm; beschrijven en laten bewegen kan alleen met een beeld.
            var mag = een.IsBeeld && !een.Verborgen;
            _naarVideo.IsEnabled = _naarTekst.IsEnabled = _naarFilm.IsEnabled = mag;
        }

        // ---- groep: dezelfde voor alles wat gekozen is, anders leeg.
        _vullen = true;
        _groepkeuze.Header = keuze.Count > 1 ? $"Groep voor {keuze.Count} gekozen items" : "Groep";
        _groepkeuze.PlaceholderText = "Verschillende groepen";
        _groepkeuze.Items.Clear();
        _groepkeuze.Items.Add(new ComboBoxItem { Content = "Zonder groep", Tag = ZonderGroep });
        foreach (var groep in _groepen)
        {
            _groepkeuze.Items.Add(new ComboBoxItem { Content = groep.Zichtbaar ? groep.Naam : $"{groep.Naam} (uit)", Tag = groep.Id });
        }

        var gedeeld = keuze.Select(i => i.Groep?.Id ?? ZonderGroep).Distinct().ToList();
        _groepkeuze.SelectedItem = gedeeld.Count == 1
            ? _groepkeuze.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == gedeeld[0])
            : null;
        _vullen = false;

        // ---- labels van alles wat gekozen is; klikken haalt een label weg.
        _labellijst.Children.Clear();
        foreach (var label in keuze.SelectMany(i => i.Labels).Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase))
        {
            var aantal = keuze.Count(i => i.Labels.Contains(label, StringComparer.CurrentCultureIgnoreCase));
            var weg = Bouw.Knop(keuze.Count > 1 ? $"✕  {label}  ({aantal})" : $"✕  {label}", async (_, _) =>
            {
                var sleutels = _raster.Keuze.Select(i => i.Sleutel).ToList();
                await DeelInAsync(() => Inhoudsopslag.HaalLabelWegAsync(sleutels, label));
            }, "AccentBrushLight");
            ToolTipService.SetToolTip(weg, "Dit label weghalen bij wat gekozen is");
            _labellijst.Children.Add(weg);
        }

        // Een werkmap is niet in te delen: een uitgezette groep zou de bestanden erin niet verbergen.
        _groepkeuze.IsEnabled = _nieuwLabel.IsEnabled = _databaseFout is null && !keuze.Any(i => i.IsWerkmap);
    }

    private async Task ToonVoorbeeldAsync(Inhoudsitem? item)
    {
        _inVoorbeeld = item?.Sleutel;
        LaatBestandLos();
        if (item is null)
        {
            return;
        }

        if (item.IsWerkmap)
        {
            _keuzeMelding.Text = "Een map zonder eindresultaat heeft geen voorbeeld. Wat erin zit zie je onder Info en met Toon in map.";
            return;
        }

        try
        {
            if (item.IsVideo)
            {
                var bestand = await StorageFile.GetFileFromPathAsync(item.Bestand);
                if (_inVoorbeeld != item.Sleutel)
                {
                    return;
                }

                _speler.Source = MediaSource.CreateFromStorageFile(bestand);
                _speler.Visibility = Visibility.Visible;
                if (_speler.MediaPlayer is { } speler)
                {
                    speler.IsLoopingEnabled = true;
                }
            }
            else if (await Onderdelen.LaadBeeldAsync(item.Bestand) is { } beeld && _inVoorbeeld == item.Sleutel)
            {
                _voorbeeld.Source = beeld;
                _voorbeeld.Visibility = Visibility.Visible;
            }
        }
        catch (Exception fout)
        {
            _keuzeMelding.Text = $"Kon niet geopend worden: {fout.Message}";
        }
    }

    /// <summary>Leegt het voorbeeld; de speler houdt het bestand anders open.</summary>
    private void LaatBestandLos()
    {
        _speler.MediaPlayer?.Pause();
        _speler.Source = null;
        _speler.Visibility = Visibility.Collapsed;
        _voorbeeld.Source = null;
        _voorbeeld.Visibility = Visibility.Collapsed;
    }

    private async Task LabelErbijAsync(string tekst)
    {
        var label = tekst.Trim();
        var sleutels = _raster.Keuze.Select(i => i.Sleutel).ToList();
        if (label.Length == 0 || sleutels.Count == 0 || _raster.Keuze.Any(i => i.IsWerkmap))
        {
            return;
        }

        if (label.Length > 100)
        {
            _keuzeMelding.Text = "Een label mag hooguit 100 tekens zijn.";
            return;
        }

        _nieuwLabel.Text = "";
        await DeelInAsync(() => Inhoudsopslag.VoegLabelToeAsync(sleutels, label));
    }

    private async Task DeelInAsync(Func<Task> wijziging)
    {
        try
        {
            await wijziging();
            _keuzeMelding.Text = "";
        }
        catch (Exception fout)
        {
            _keuzeMelding.Text = $"Bewaren mislukt: {fout.Message}";
        }

        await HerindeelAsync();
    }

    private void Stuur(string scherm)
    {
        if (_raster.Keuze is [{ Verborgen: false, IsBeeld: true } item])
        {
            Doorgeven.Naar(scherm, item.Bestand);
        }
    }

    /// <summary>
    /// Verwijdert alles wat gekozen is definitief, na één bevestiging: bij een eindresultaat de hele opdrachtmap (bij
    /// een film dus ook zijn scènes, sleutelbeelden en cast), bij een filmonderdeel alleen dat bestand. Lukt er een
    /// niet, dan gaat de rest door en staat erbij wat bleef staan.
    /// </summary>
    private async Task VerwijderAsync()
    {
        var keuze = _raster.Keuze;
        if (keuze.Count == 0)
        {
            return;
        }

        var (titel, tekst) = keuze.Count == 1 ? VraagVoorEen(keuze[0]) : VraagVoorMeer(keuze);
        if (!await Onderdelen.BevestigAsync(XamlRoot, titel, tekst))
        {
            return;
        }

        _verwijderMeer.IsEnabled = false;
        _inVoorbeeld = null;
        LaatBestandLos();
        await Task.Delay(300);

        var gelukt = 0;
        var mislukt = new List<string>();
        // Eerst wat een hele map meeneemt (eindresultaat of werkmap): de onderdelen daarin zijn dan al weg.
        foreach (var item in keuze.OrderByDescending(i => i.IsResultaat || i.IsWerkmap))
        {
            try
            {
                // Een map zonder eindresultaat kan van een opdracht zijn die nu nog loopt.
                if (item.IsWerkmap && await Beeldservice.LooptAsync(Path.GetFileName(item.Bestand)))
                {
                    throw new InvalidOperationException("deze opdracht loopt nog.");
                }

                var vergeet = await Task.Run(() => VerwijderBestand(item));
                gelukt++;
                App.AppLog.Schrijf("imagefunn", $"{item.Soortnaam} verwijderd ({item.Sleutel})");
                if (_databaseFout is null)
                {
                    await Inhoudsopslag.VergeetAsync(vergeet);
                }
            }
            catch (Exception fout)
            {
                mislukt.Add($"{item.Titel}: {fout.Message}");
                App.AppLog.Schrijf("imagefunn", $"Verwijderen mislukt ({item.Sleutel}): {fout.Message}");
            }
        }

        _verwijderMeer.IsEnabled = true;

        // Pas na het verversen: dat wist de melding zodra er iets anders in het voorbeeld komt.
        await VerversAsync();
        _keuzeMelding.Text = mislukt.Count == 0
            ? keuze.Count > 1 ? $"{gelukt} items verwijderd." : ""
            : $"{gelukt} van {keuze.Count} verwijderd. Niet gelukt:\n{string.Join("\n", mislukt.Take(5))}"
              + (mislukt.Count > 5 ? $"\n… en nog {mislukt.Count - 5} (zie het logboek)." : "");
    }

    /// <summary>
    /// Haalt de bestanden van een item weg en geeft terug wat de database mag vergeten: de sleutel, of de hele map
    /// (eindigt op een backslash). Wat al weg is, telt als verwijderd.
    /// </summary>
    private static string VerwijderBestand(Inhoudsitem item)
    {
        if (!item.IsResultaat && !item.IsWerkmap)
        {
            if (File.Exists(item.Bestand))
            {
                File.Delete(item.Bestand);
            }

            return item.Sleutel;
        }

        // Alleen een map direct onder de uitvoermap, nooit iets daarbuiten.
        var map = item.IsWerkmap ? Path.GetFullPath(item.Bestand) : Path.GetDirectoryName(Path.GetFullPath(item.Bestand))!;
        if (!string.Equals(Path.GetDirectoryName(map), Path.GetFullPath(Beeldservice.Uitvoermap).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("dit bestand staat niet in een opdrachtmap van ImageFunn.");
        }

        if (Directory.Exists(map))
        {
            Directory.Delete(map, recursive: true);
        }

        return Path.GetFileName(map) + "\\";
    }

    private const string WerkmapWaarschuwing =
        "Een filmverhaal kan bestanden uit zo'n map gebruiken (cast, sleutelbeelden, scènes, voorvertoningen); dat moet je dan opnieuw maken.";

    private static (string Titel, string Tekst) VraagVoorEen(Inhoudsitem item)
    {
        if (item.IsWerkmap)
        {
            return ("Werkmap verwijderen?",
                $"{item.Titel}\n\n{WerkmapWaarschuwing}\n\nDe hele map wordt definitief verwijderd, ook wat in een uitgezette groep zit; dit kan niet ongedaan gemaakt worden.");
        }

        var uitleg = item.Soort switch
        {
            Inhoudsoort.Film => "De film en alle bijbehorende scènes, sleutelbeelden en castbeelden",
            Inhoudsoort.Castbeeld or Inhoudsoort.Sleutelbeeld or Inhoudsoort.Scene => "Een film die dit gebruikt, moet het opnieuw maken. Het bestand",
            _ => "Het bestand",
        };
        var werkwoord = item.Soort == Inhoudsoort.Film ? "worden" : "wordt";
        return ($"{item.Soortnaam} verwijderen?",
            $"{item.Titel}\n\n{uitleg} {werkwoord} definitief verwijderd; dit kan niet ongedaan gemaakt worden.");
    }

    private static (string Titel, string Tekst) VraagVoorMeer(IReadOnlyList<Inhoudsitem> keuze)
    {
        var regels = keuze.GroupBy(i => i.Soort).OrderBy(g => g.Key).Select(g => $"{g.Count()} × {g.First().Soortnaam.ToLower(Bouw.Nl)}");
        var tekst = string.Join("\n", regels);
        if (keuze.Any(i => i.Soort == Inhoudsoort.Film))
        {
            tekst += "\n\nBij een film verdwijnen ook zijn scènes, sleutelbeelden en castbeelden, ook als je die niet gekozen hebt.";
        }

        if (keuze.Any(i => !i.IsResultaat && !i.IsWerkmap))
        {
            tekst += "\n\nEen film die een gekozen onderdeel gebruikt, moet het opnieuw maken.";
        }

        if (keuze.Any(i => i.IsWerkmap))
        {
            tekst += $"\n\nBij een werkmap verdwijnt de hele map, ook wat in een uitgezette groep zit. {WerkmapWaarschuwing}";
        }

        return ($"{keuze.Count} items verwijderen?",
            $"{tekst}\n\nDe bestanden worden definitief verwijderd; dit kan niet ongedaan gemaakt worden.");
    }
}
