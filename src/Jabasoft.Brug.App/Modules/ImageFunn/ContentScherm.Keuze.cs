using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Core;
using Windows.Storage;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>Het rechterpaneel van ImageFunn › Content: wat gekozen is bekijken, indelen, doorsturen en verwijderen.</summary>
public sealed partial class ContentScherm
{
    private readonly TextBlock _niets = Bouw.Melding("Klik op een beeld of video om het te bekijken. Met Ctrl of Shift kies je er meer, om ze samen in te delen of te verwijderen.");
    private readonly Image _voorbeeld = new() { Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform };
    private readonly Grid _beeldvlak = new() { Height = 460, Visibility = Visibility.Collapsed };
    private readonly MediaPlayerElement _speler = new() { AreTransportControlsEnabled = true, AutoPlay = true, MaxHeight = 460 };
    private readonly TextBlock _info = Bouw.Melding("");
    private readonly ComboBox _groepkeuze = new() { Header = "Groep", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _labellijst = new() { Spacing = 6 };
    private readonly AutoSuggestBox _nieuwLabel = new() { Header = "Label toevoegen", PlaceholderText = "typ een label en druk op Enter" };
    private readonly TextBlock _keuzeMelding = Bouw.Melding("");
    private StackPanel _keuzedeel = null!;
    private StackPanel _eendeel = null!;
    private StackPanel _meerdeel = null!;
    private Button _verwijderMeer = null!;
    private Button _naarVideo = null!;
    private Button _naarTekst = null!;
    private Button _naarFilm = null!;

    /// <summary>De sleutel van wat nu in het voorbeeld staat; zo herstart een video niet bij het wijzigen van een label.</summary>
    private string? _inVoorbeeld;

    private StackPanel MaakKeuzepaneel()
    {
        _info.IsTextSelectionEnabled = true;

        // Een beeld is in te zoomen (Ctrl+scrollwiel, slepen, dubbelklik = passend); het vlak staat alleen bij een beeld.
        _beeldvlak.Children.Add(new Zoomvlak(_voorbeeld, _voorbeeld));
        _voorbeeld.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => _beeldvlak.Visibility = _voorbeeld.Visibility);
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

        _eendeel = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new Grid { Children = { _beeldvlak, _speler } },
                _info,
                Onderdelen.Knoppen(_naarVideo, _naarTekst, _naarFilm),
                Onderdelen.Knoppen(
                    Bouw.Knop("Toon in map", (_, _) => Onderdelen.ToonInMap(_raster.Keuze.FirstOrDefault()?.Bestand)),
                    Bouw.Knop("Verwijderen", async (_, _) => await VerwijderAsync(), "TextMutedBrush")),
                Bouw.Scheiding(),
            },
        };
        // Bij meer dan één gekozen item: samen verwijderen (bij één staat de knop bij het voorbeeld).
        _verwijderMeer = Bouw.Knop("Verwijderen", async (_, _) => await VerwijderAsync(), "TextMutedBrush");
        _meerdeel = new StackPanel { Spacing = 12, Children = { _verwijderMeer, Bouw.Scheiding() } };

        _keuzedeel = new StackPanel { Spacing = 12, Children = { _eendeel, _meerdeel, _groepkeuze, _labellijst, _nieuwLabel, erbij } };

        return new StackPanel { Spacing = 12, Children = { _niets, _keuzedeel, _keuzeMelding } };
    }

    private void ToonKeuze()
    {
        // Wordt tijdens het opbouwen van de pagina al aangeroepen.
        if (_keuzedeel is null)
        {
            return;
        }

        var keuze = _raster.Keuze;
        _niets.Visibility = keuze.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _keuzedeel.Visibility = keuze.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _eendeel.Visibility = keuze.Count == 1 ? Visibility.Visible : Visibility.Collapsed;
        _meerdeel.Visibility = keuze.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _verwijderMeer.Content = new TextBlock { Text = $"VERWIJDER {keuze.Count} ITEMS", CharacterSpacing = 100 };

        var een = keuze.Count == 1 ? keuze[0] : null;
        if (een?.Sleutel != _inVoorbeeld)
        {
            _keuzeMelding.Text = "";
            _ = ToonVoorbeeldAsync(een);
        }

        if (een is not null)
        {
            var regels = new List<string> { $"{een.Soortnaam} · {een.Gemaakt.LocalDateTime:dd-MM-yyyy HH:mm}" };
            regels.AddRange(een.Eigenschappen);
            regels.Add($"Bestand: {een.Sleutel}");
            if (een.Prompt.Length > 0)
            {
                regels.Add($"\nPrompt: {een.Prompt}");
            }

            _info.Text = string.Join("\n", regels);

            // Wat uit staat, gaat niet naar een ander scherm; beschrijven en laten bewegen kan alleen met een beeld.
            var mag = !een.IsVideo && !een.Verborgen;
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

        _groepkeuze.IsEnabled = _nieuwLabel.IsEnabled = _databaseFout is null;
    }

    private async Task ToonVoorbeeldAsync(Inhoudsitem? item)
    {
        _inVoorbeeld = item?.Sleutel;
        LaatBestandLos();
        if (item is null)
        {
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
        if (label.Length == 0 || sleutels.Count == 0)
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
        if (_raster.Keuze is [{ Verborgen: false, IsVideo: false } item])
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
        // Eerst de eindresultaten: een film neemt zijn onderdelen mee, en die zijn dan al weg.
        foreach (var item in keuze.OrderByDescending(i => i.IsResultaat))
        {
            try
            {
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
        if (!item.IsResultaat)
        {
            if (File.Exists(item.Bestand))
            {
                File.Delete(item.Bestand);
            }

            return item.Sleutel;
        }

        // Alleen een map direct onder de uitvoermap, nooit iets daarbuiten.
        var map = Path.GetDirectoryName(Path.GetFullPath(item.Bestand))!;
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

    private static (string Titel, string Tekst) VraagVoorEen(Inhoudsitem item)
    {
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

        if (keuze.Any(i => !i.IsResultaat))
        {
            tekst += "\n\nEen film die een gekozen onderdeel gebruikt, moet het opnieuw maken.";
        }

        return ($"{keuze.Count} items verwijderen?",
            $"{tekst}\n\nDe bestanden worden definitief verwijderd; dit kan niet ongedaan gemaakt worden.");
    }
}
