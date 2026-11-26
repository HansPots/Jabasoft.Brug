using Jabasoft.Brug.App.Modules.ImageFunn;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>
/// Het tabblad Meetlat op AI Studio › Zoeken: de meetvragen van het gekozen project (links de lijst, rechts de vraag
/// en de bestanden die erbij horen), de knop Meet, en de eerdere metingen met per vraag waar de juiste bestanden
/// terechtkwamen. Een meetvraag maak je hier, of vanaf het tabblad Zoeken met "Bij meetvraag". Een vraag telt pas
/// echt mee als je hem hebt nagekeken.
/// </summary>
public sealed class MeetlatPaneel : UserControl
{
    private readonly TextBlock _stand = Bouw.Melding("Ophalen…");
    private readonly TextBlock _meetstand = Bouw.Melding("");
    private readonly ListView _vragenlijst = new() { SelectionMode = ListViewSelectionMode.Single, Height = 460 };
    private readonly TextBox _vraag = new() { Header = "Vraag", TextWrapping = TextWrapping.Wrap, AcceptsReturn = false, PlaceholderText = "Zoals je hem aan de Assistent zou stellen, zonder bestandsnamen" };
    private readonly TextBox _bestanden = new()
    {
        Header = "Bestanden die erbij horen (relatief aan de projectmap, één per regel)",
        AcceptsReturn = true,
        TextWrapping = TextWrapping.NoWrap,
        Height = 160,
        FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas"),
    };
    private readonly CheckBox _nagekeken = new() { Content = "Nagekeken: deze vraag en bestanden kloppen" };
    private readonly TextBlock _formMelding = Bouw.Melding("");
    private readonly Button _meet;
    private readonly Button _stop;
    private readonly Button _startset;
    private readonly Button _bewaar;
    private readonly Button _verwijder;
    private readonly ListView _rondelijst = new() { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 300 };
    private readonly StackPanel _details = new() { Spacing = 10 };
    private List<Meetvraag> _vragen = [];
    private List<Meetronde> _rondes = [];
    private Meetvraag? _huidig;
    private CancellationTokenSource? _stopper;
    private string? _project;

    public MeetlatPaneel()
    {
        _meet = Bouw.Knop("Meet", async (_, _) => await MeetAsync());
        _stop = Bouw.Knop("Stop", (_, _) => _stopper?.Cancel(), "TextMutedBrush");
        _stop.Visibility = Visibility.Collapsed;
        _startset = Bouw.Knop("Startset laden", async (_, _) => await LaadStartsetAsync(), "AccentBrushLight");
        ToolTipService.SetToolTip(_startset, "Vijftien meetvragen voor Jabasoft.Brug, opgesteld door Claude. Ze komen binnen als 'nakijken'.");
        _startset.Visibility = Visibility.Collapsed;
        _bewaar = Bouw.Knop("Bewaar", async (_, _) => await BewaarAsync());
        var nieuw = Bouw.Knop("Nieuwe vraag", (_, _) => Kies(null), "AccentBrushLight");
        _verwijder = Bouw.Knop("Verwijderen", async (_, _) => await VerwijderAsync(), "TextMutedBrush");
        _vragenlijst.SelectionChanged += (_, _) =>
        {
            if ((_vragenlijst.SelectedItem as FrameworkElement)?.Tag is Meetvraag vraag)
            {
                Kies(vraag);
            }
        };
        _rondelijst.SelectionChanged += (_, _) => ToonRonde((_rondelijst.SelectedItem as FrameworkElement)?.Tag as Meetronde);

        var raster = new Grid { ColumnSpacing = 24 };
        raster.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        raster.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var vragen = Bouw.Paneel("Meetvragen", _vragenlijst);
        var form = Bouw.Paneel("Meetvraag", new StackPanel
        {
            Spacing = 12,
            Children = { _vraag, _bestanden, _nagekeken, Onderdelen.Knoppen(_bewaar, nieuw, _verwijder), _formMelding },
        });
        Grid.SetColumn(form, 1);
        raster.Children.Add(vragen);
        raster.Children.Add(form);

        Content = new StackPanel
        {
            Spacing = 24,
            Children =
            {
                Bouw.Paneel("Meetlat", new StackPanel
                {
                    Spacing = 10,
                    Children =
                    {
                        Bouw.Melding("Meet hoe goed het zoeken de juiste bestanden vindt. Elke vraag gaat door precies hetzelfde zoeken als de Assistent. "
                                     + "Eerste ronde: welk deel van de juiste bestanden meteen meegaat. Context: welk deel in de hele context staat (hoogstens zes). "
                                     + "Top 10: welk deel het embeddingmodel zelf bij de beste tien zet. MRR: 1 gedeeld door de plek van het eerste juiste bestand (1 is bovenaan)."),
                        Onderdelen.Knoppen(_meet, _stop, _startset),
                        _stand,
                        _meetstand,
                    },
                }),
                raster,
                Bouw.Paneel("Metingen", new StackPanel { Spacing = 12, Children = { _rondelijst, _details } }),
            },
        };

        Kies(null);
        HuidigProject.Gewijzigd += (_, _) => DispatcherQueue.TryEnqueue(async () => await LaadAsync());
    }

    /// <summary>De meetvragen en metingen van het huidige project (opnieuw) inlezen.</summary>
    public async Task LaadAsync()
    {
        _project = HuidigProject.Pad;
        _vragenlijst.Items.Clear();
        _rondelijst.Items.Clear();
        _details.Children.Clear();
        if (string.IsNullOrWhiteSpace(_project) || !File.Exists(_project))
        {
            _stand.Text = "Kies eerst een project op AI Studio › Project.";
            _vragen = [];
            Werk();
            return;
        }

        _stand.Text = "Ophalen…";
        var project = _project;
        var vragenTaak = Meetlat.VragenAsync(project);
        var rondesTaak = Meetlat.RondesAsync(project);
        await Task.WhenAll(vragenTaak, rondesTaak);
        if (!string.Equals(project, HuidigProject.Pad, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _vragen = vragenTaak.Result;
        _rondes = rondesTaak.Result;
        TekenVragen();
        TekenRondes();
        Werk();
    }

    /// <summary>Vanaf het tabblad Zoeken: de zoekvraag (als het formulier nog leeg is) en een bestand erbij.</summary>
    public void VoegToe(string vraag, string relatiefPad)
    {
        if (_vraag.Text.Trim().Length == 0)
        {
            _vraag.Text = vraag;
        }

        var regels = _bestanden.Text.Split('\r', '\n').Select(r => r.Trim()).Where(r => r.Length > 0).ToList();
        if (!regels.Contains(relatiefPad, StringComparer.OrdinalIgnoreCase))
        {
            regels.Add(relatiefPad);
        }

        _bestanden.Text = string.Join("\r", regels);
        _formMelding.Text = $"{relatiefPad} toegevoegd. Bewaar de meetvraag als hij klopt.";
    }

    private void TekenVragen()
    {
        _vragenlijst.Items.Clear();
        foreach (var vraag in _vragen)
        {
            var rij = new Grid { ColumnSpacing = 12, Tag = vraag, Padding = new Thickness(0, 4, 0, 4) };
            rij.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            rij.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var tekst = Bouw.Tekst(vraag.Vraag);
            tekst.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(tekst, $"{vraag.Vraag}\n\n{string.Join("\n", vraag.Bestanden)}");
            Grid.SetColumn(tekst, 1);
            rij.Children.Add(vraag.Nagekeken ? Bouw.Pil("nagekeken", "AccentBrush") : Bouw.Pil("nakijken", "TextMutedBrush"));
            rij.Children.Add(tekst);
            _vragenlijst.Items.Add(rij);
        }

        _stand.Text = _vragen.Count == 0
            ? "Nog geen meetvragen voor dit project."
            : $"{_vragen.Count} meetvragen, {_vragen.Count(v => v.Nagekeken)} nagekeken.";
        _startset.Visibility = _vragen.Count == 0 && MeetlatStartset.HoortBij(_project) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Kies(Meetvraag? vraag)
    {
        _huidig = vraag;
        _vraag.Text = vraag?.Vraag ?? "";
        _bestanden.Text = vraag is null ? "" : string.Join("\r", vraag.Bestanden);
        _nagekeken.IsChecked = vraag?.Nagekeken ?? false;
        _formMelding.Text = "";
        if (vraag is null)
        {
            _vragenlijst.SelectedItem = null;
        }

        Werk();
    }

    private void Werk()
    {
        var project = !string.IsNullOrWhiteSpace(_project) && File.Exists(_project);
        var bezig = _stopper is not null;
        _meet.IsEnabled = project && !bezig && _vragen.Count > 0;
        _bewaar.IsEnabled = project && !bezig;
        _verwijder.IsEnabled = !bezig && _huidig is not null;
        _stop.Visibility = bezig ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task BewaarAsync()
    {
        if (_project is null)
        {
            return;
        }

        var vraag = _vraag.Text.Trim();
        var wortel = Path.GetDirectoryName(_project) ?? _project;
        var bestanden = _bestanden.Text.Split('\r', '\n').Select(r => r.Trim().Trim('"')).Where(r => r.Length > 0)
            .Select(r => Path.IsPathRooted(r) ? Path.GetRelativePath(wortel, r) : r)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (vraag.Length == 0 || bestanden.Count == 0)
        {
            _formMelding.Text = "Een meetvraag heeft een vraag en minstens één bestand nodig.";
            return;
        }

        var ontbreekt = bestanden.Where(b => !File.Exists(Path.Combine(wortel, b))).ToList();
        if (ontbreekt.Count > 0)
        {
            _formMelding.Text = $"Niet gevonden in het project: {string.Join(", ", ontbreekt)}";
            return;
        }

        var id = await Meetlat.BewaarAsync(_project, new Meetvraag(_huidig?.Id ?? 0, vraag, bestanden, _nagekeken.IsChecked == true));
        if (id is null)
        {
            _formMelding.Text = "Bewaren lukte niet (zie het logboek).";
            return;
        }

        _vragen = await Meetlat.VragenAsync(_project);
        TekenVragen();
        var bewaard = _vragen.FirstOrDefault(v => v.Id == id);
        _vragenlijst.SelectedIndex = bewaard is null ? -1 : _vragen.IndexOf(bewaard);
        _formMelding.Text = "Bewaard.";
        Werk();
    }

    private async Task VerwijderAsync()
    {
        if (_huidig is not { } vraag || !await Onderdelen.BevestigAsync(XamlRoot, "Meetvraag verwijderen?", vraag.Vraag))
        {
            return;
        }

        await Meetlat.VerwijderAsync(vraag.Id);
        _vragen.Remove(vraag);
        TekenVragen();
        Kies(null);
    }

    private async Task LaadStartsetAsync()
    {
        if (_project is null || _vragen.Count > 0)
        {
            return;
        }

        var wortel = Path.GetDirectoryName(_project) ?? _project;
        var overgeslagen = 0;
        foreach (var (vraag, bestanden) in MeetlatStartset.Vragen)
        {
            if (bestanden.Any(b => !File.Exists(Path.Combine(wortel, b))))
            {
                overgeslagen++;
                continue;
            }

            await Meetlat.BewaarAsync(_project, new Meetvraag(0, vraag, bestanden, false));
        }

        await LaadAsync();
        if (overgeslagen > 0)
        {
            _stand.Text += $" {overgeslagen} vraag/vragen overgeslagen: een bestand bestaat niet meer.";
        }
    }

    private async Task MeetAsync()
    {
        if (_project is null || _stopper is not null)
        {
            return;
        }

        _stopper = new CancellationTokenSource();
        Werk();
        try
        {
            var (ronde, fout) = await Meetlat.MeetAsync(_project, tekst => DispatcherQueue.TryEnqueue(() => _meetstand.Text = tekst), _stopper.Token);
            if (ronde is null)
            {
                _meetstand.Text = fout ?? "Meten lukte niet.";
                return;
            }

            _meetstand.Text = $"Gemeten met {ronde.Embeddingmodel}: eerste ronde {ronde.EersteRonde:P0}, context {ronde.Context:P0}, "
                              + $"top 10 {ronde.Top10:P0}, MRR {ronde.Mrr:0.00}"
                              + (ronde.Nagekeken < ronde.Vragen ? $" ({ronde.Vragen - ronde.Nagekeken} van de {ronde.Vragen} vragen nog niet nagekeken)." : ".");
            _rondes = await Meetlat.RondesAsync(_project);
            TekenRondes();
            _rondelijst.SelectedIndex = 0;
        }
        catch (OperationCanceledException)
        {
            _meetstand.Text = "Gestopt; deze meting is niet bewaard.";
        }
        finally
        {
            _stopper.Dispose();
            _stopper = null;
            Werk();
        }
    }

    private void TekenRondes()
    {
        _rondelijst.Items.Clear();
        _details.Children.Clear();
        if (_rondes.Count == 0)
        {
            _details.Children.Add(Bouw.Melding("Nog niet gemeten."));
            return;
        }

        foreach (var (ronde, index) in _rondes.Select((r, i) => (r, i)))
        {
            var vorige = index + 1 < _rondes.Count ? _rondes[index + 1] : null;
            var verschil = vorige is null ? "" : $"   ({Verschil(ronde.Context - vorige.Context)} context t.o.v. de vorige)";
            var regel = Bouw.Tekst($"{ronde.Datum.ToLocalTime():d MMM HH:mm}   {ronde.Embeddingmodel}   eerste ronde {ronde.EersteRonde:P0} · context {ronde.Context:P0} · "
                                   + $"top 10 {ronde.Top10:P0} · MRR {ronde.Mrr:0.00}   {ronde.Vragen} vragen ({ronde.Nagekeken} nagekeken){verschil}");
            _rondelijst.Items.Add(new Border { Tag = ronde, Padding = new Thickness(0, 4, 0, 4), Child = regel });
        }
    }

    private static string Verschil(double waarde) => waarde switch
    {
        > 0.0005 => $"+{waarde * 100:0} punten",
        < -0.0005 => $"{waarde * 100:0} punten",
        _ => "gelijk",
    };

    /// <summary>Per vraag van een meting: de scores, en welke juiste bestanden ontbraken en op welke plek ze stonden.</summary>
    private void ToonRonde(Meetronde? ronde)
    {
        _details.Children.Clear();
        if (ronde is null)
        {
            return;
        }

        foreach (var uitslag in ronde.Details.OrderBy(u => u.ScoreContext).ThenBy(u => u.Rr))
        {
            var kleur = uitslag.ScoreContext >= 1 ? "AccentBrush" : uitslag.ScoreContext > 0 ? "AccentBrushLight" : "TextMutedBrush";
            var bestanden = uitslag.Verwacht.Select((b, i) =>
            {
                var rang = i < uitslag.Rangen.Count ? uitslag.Rangen[i] : 0;
                var inContext = uitslag.Context.Contains(b, StringComparer.OrdinalIgnoreCase);
                return $"{(inContext ? "✓" : "✗")} {b}  ({(rang > 0 ? $"plek {rang} in de top 10" : "niet in de top 10")})";
            });
            _details.Children.Add(new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 12,
                        Children = { Bouw.Pil($"{uitslag.ScoreContext:P0}", kleur), Bouw.Tekst(uitslag.Vraag, omloop: true) },
                    },
                    Bouw.Melding(string.Join("\n", bestanden)
                                 + $"\nEerste ronde: {Lijst(uitslag.EersteRonde)}\nContext: {Lijst(uitslag.Context)}"),
                },
            });
        }
    }

    private static string Lijst(IReadOnlyList<string> paden) => paden.Count == 0 ? "niets" : string.Join(", ", paden.Select(Path.GetFileName));
}
