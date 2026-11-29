using Jabasoft.Brug.App.Modules.AiStudio.Analyse;
using Jabasoft.Brug.App.Modules.ImageFunn;
using Jabasoft.Brug.App.Layout;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>
/// AI Studio &gt; Zoeken: één zoekbalk die op trefwoord (rechtstreeks in de bestanden, zonder AI) én op betekenis (de
/// zoekindex in de broker) zoekt, en beide samenvoegt tot één lijst. Klik een treffer aan, dan staat de code ernaast.
/// De zoekindex wordt vanzelf bijgewerkt: bij het eerste openen en bij elk ander of opnieuw ingelezen project. Alleen
/// wat veranderde wordt opnieuw ge-embed. Overgenomen uit de oude AI Studio.
/// </summary>
public sealed class ZoekScherm : UserControl, IIndeling
{
    private const int MaxTrefwoordTreffers = 200;
    private const int StandaardAantal = 5;
    private const int SemantischeKandidaten = 50;

    private enum Zekerheid { Zeker, Waarschijnlijk, Onzeker }

    private sealed record Resultaat(string Pad, string Weergave, int Percentage, Zekerheid Zekerheid);

    private readonly TextBox _vraag = new() { Header = "Zoeken in het project", PlaceholderText = "Een woord, of een vraag als \"waar wordt de wachtrij geannuleerd?\"" };
    private readonly Button _zoek;
    private readonly TextBlock _stand = Bouw.Melding("");
    private readonly TextBlock _index = Bouw.Melding("");
    private readonly ListView _lijst = new() { SelectionMode = ListViewSelectionMode.Single };
    private readonly TextBlock _leeg = Bouw.Melding("");
    private readonly TextBlock _codeTitel = Bouw.Kop("Code");
    private readonly Codevak _code = new() { AlleenLezen = true };
    private readonly MeetlatPaneel _meetlat = new();
    private readonly SelectorBarItem _tabZoeken;
    private readonly SelectorBarItem _tabMeetlat;
    private readonly SelectorBar _tabs;
    private bool _bezig;
    private bool _geindexeerd;
    private bool _meetlatGeladen;
    private readonly Blokkenraster _zoeken;
    private readonly Blokkenraster _meetlatRaster;

    /// <summary>Rechtsklik op de verversknop: de blokken van het open tabblad terug op de basis.</summary>
    public void ZetIndelingTerug() => (_meetlatRaster.Visibility == Visibility.Visible ? _meetlatRaster : _zoeken).ZetIndelingTerug();

    public ZoekScherm()
    {
        _zoek = Bouw.Knop("Zoek", async (_, _) => await ZoekAsync());
        _vraag.KeyDown += async (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                await ZoekAsync();
            }
        };
        _lijst.SelectionChanged += (_, _) => ToonCode();

        var balk = new Grid { ColumnSpacing = 12 };
        balk.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        balk.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _zoek.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(_zoek, 1);
        balk.Children.Add(_vraag);
        balk.Children.Add(_zoek);

        var bijMeetvraag = Bouw.Knop("Bij meetvraag", (_, _) => NaarMeetlat(), "AccentBrushLight");
        ToolTipService.SetToolTip(bijMeetvraag, "Zet de zoekvraag en het gekozen resultaat in het formulier op het tabblad Meetlat: dit bestand hoort bij deze vraag.");
        _leeg.IsHitTestVisible = false;  // ligt over de lijst heen: mag geen klikken afvangen
        _zoeken = new Blokkenraster("aistudio.zoeken",
            Blokkenraster.Kolom(520,
                Blokkenraster.Passend(Bouw.Paneel("Zoeken", Blokkenraster.Rol(new StackPanel { Spacing = 10, Children = { balk, _stand, _index } }))),
                Blokkenraster.Deel(Bouw.Paneel("Resultaten", Blokkenraster.Vul((new Grid { Children = { _lijst, _leeg } }, true), (bijMeetvraag, false))))),
            Blokkenraster.Rest(1, Blokkenraster.Deel(Bouw.Paneel("Code", Blokkenraster.Vul((_codeTitel, false), (_code, true))))));
        _meetlatRaster = new Blokkenraster("aistudio.zoeken.meetlat", Blokkenraster.Rest(1, Blokkenraster.Deel(Blokkenraster.Rol(_meetlat))));
        _meetlatRaster.Visibility = Visibility.Collapsed;
        _tabZoeken = new SelectorBarItem { Text = "Zoeken", IsSelected = true };
        _tabMeetlat = new SelectorBarItem { Text = "Meetlat" };
        var tabs = new SelectorBar { Items = { _tabZoeken, _tabMeetlat } };
        tabs.SelectionChanged += async (s, _) =>
        {
            var meetlat = s.SelectedItem == _tabMeetlat;
            _zoeken.Visibility = meetlat ? Visibility.Collapsed : Visibility.Visible;
            _meetlatRaster.Visibility = meetlat ? Visibility.Visible : Visibility.Collapsed;
            if (meetlat && !_meetlatGeladen)
            {
                _meetlatGeladen = true;
                await _meetlat.LaadAsync();
            }
        };
        _tabs = tabs;

        // Tabbladen boven, daaronder het raster van het gekozen tabblad (kaders tot onderaan, alles schuifbaar).
        Blokkenraster.VolgRand(tabs);
        var pagina = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        Grid.SetRow(_zoeken, 1);
        Grid.SetRow(_meetlatRaster, 1);
        pagina.Children.Add(tabs);
        pagina.Children.Add(_zoeken);
        pagina.Children.Add(_meetlatRaster);
        Content = pagina;

        HuidigProject.Gewijzigd += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            Leeg();
            _ = IndexeerAsync();
        });
        Loaded += (_, _) =>
        {
            if (!_geindexeerd)
            {
                _ = IndexeerAsync();
            }
        };
    }

    private void Leeg()
    {
        _lijst.Items.Clear();
        _code.Wis();
        _codeTitel.Text = "Code";
        _leeg.Text = "";
        _stand.Text = "";
    }

    /// <summary>De index van het huidige project bijwerken, op de achtergrond; de uitslag staat onder de zoekbalk.</summary>
    private async Task IndexeerAsync()
    {
        var project = HuidigProject.Pad;
        if (string.IsNullOrWhiteSpace(project) || !File.Exists(project))
        {
            _index.Text = "Kies eerst een project op AI Studio › Project.";
            return;
        }

        _geindexeerd = true;
        _index.Text = "Zoekindex bijwerken…";
        var uitslag = await Zoekindex.BijwerkenAsync(project);
        if (!string.Equals(project, HuidigProject.Pad, StringComparison.OrdinalIgnoreCase))
        {
            return;  // intussen een ander project gekozen
        }

        if (!uitslag.Gelukt)
        {
            _index.Text = $"Zoekindex niet bijgewerkt: {uitslag.Fout} Zoeken op trefwoord werkt wel.";
            _geindexeerd = false;
            return;
        }

        _index.Text = $"Zoekindex bij: {uitslag.Opnieuw} opnieuw, {uitslag.Ongewijzigd} ongewijzigd"
                      + (uitslag.Verwijderd > 0 ? $", {uitslag.Verwijderd} verdwenen bestanden eruit" : "")
                      + (uitslag.Overgeslagen > 0 ? $", {uitslag.Overgeslagen} overgeslagen" : "") + ".";
        App.AppLog.Schrijf("aistudio", $"Zoekindex {Path.GetFileName(project)}: {uitslag.Opnieuw} opnieuw, {uitslag.Ongewijzigd} ongewijzigd, {uitslag.Verwijderd} eruit");
    }

    private async Task ZoekAsync()
    {
        if (_bezig)
        {
            return;
        }

        var vraag = _vraag.Text.Trim();
        var project = HuidigProject.Pad;
        Leeg();
        if (string.IsNullOrWhiteSpace(project))
        {
            _leeg.Text = "Kies eerst een project op AI Studio › Project.";
            return;
        }

        if (vraag.Length == 0)
        {
            return;
        }

        _bezig = true;
        _zoek.IsEnabled = false;
        _stand.Text = "Bezig met zoeken…";
        try
        {
            var wortel = Path.GetDirectoryName(project) ?? project;
            var trefwoordTaak = Task.Run(() => ZoekTrefwoord(project, wortel, vraag));
            var betekenisTaak = Zoekindex.ZoekAsync(project, vraag, SemantischeKandidaten);
            await Task.WhenAll(trefwoordTaak, betekenisTaak);
            var (treffers, fout) = betekenisTaak.Result;

            // Samenvoegen op volledig pad; staat een bestand in beide, dan wint de trefwoord-treffer (het staat er letterlijk).
            var kandidaten = new Dictionary<string, Resultaat>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in trefwoordTaak.Result)
            {
                kandidaten[r.Pad] = r;
            }

            foreach (var t in treffers)
            {
                kandidaten.TryAdd(t.Pad, new Resultaat(t.Pad, Relatief(wortel, t.Pad), (int)Math.Round(t.Score * 100, MidpointRounding.AwayFromZero),
                    t.HaaltGrens ? Zekerheid.Waarschijnlijk : Zekerheid.Onzeker));
            }

            // Meer dan vijf die de lat halen: die allemaal. Anders aanvullen tot vijf met de beste van de rest.
            var gerangschikt = kandidaten.Values.OrderByDescending(r => r.Percentage).ToList();
            var haalt = gerangschikt.Where(r => r.Zekerheid != Zekerheid.Onzeker).ToList();
            var gekozen = haalt.Count > StandaardAantal ? haalt : gerangschikt.Take(StandaardAantal).ToList();

            foreach (var r in gekozen)
            {
                _lijst.Items.Add(Regel(r));
            }

            _leeg.Text = gekozen.Count == 0 && fout is null ? "Geen resultaten." : "";
            _stand.Text = $"{gekozen.Count} resultaten" + (fout is null ? "" : $" (alleen op trefwoord: {fout})");
            App.AppLog.Schrijf("aistudio", $"Zoeken \"{Onderdelen.Kort(vraag, 40)}\": {gekozen.Count} resultaten");
        }
        finally
        {
            _bezig = false;
            _zoek.IsEnabled = true;
        }
    }

    /// <summary>Letterlijk in de bestanden, niet hoofdlettergevoelig: altijd 100% en zeker. Een bestand telt één keer.</summary>
    private static List<Resultaat> ZoekTrefwoord(string project, string wortel, string vraag)
    {
        var treffers = new List<Resultaat>();
        foreach (var bestand in Projectbestanden.Lees(project))
        {
            if (bestand.Inhoud.Contains(vraag, StringComparison.OrdinalIgnoreCase))
            {
                treffers.Add(new Resultaat(bestand.Pad, Relatief(wortel, bestand.Pad), 100, Zekerheid.Zeker));
                if (treffers.Count >= MaxTrefwoordTreffers)
                {
                    break;
                }
            }
        }

        return treffers;
    }

    /// <summary>Relatief aan de projectmap; valt het erbuiten (verouderde index), dan het volle pad.</summary>
    private static string Relatief(string wortel, string pad)
    {
        var relatief = Path.GetRelativePath(wortel, pad);
        return relatief.StartsWith("..", StringComparison.Ordinal) ? pad : relatief;
    }

    /// <summary>Een regel: pil met het percentage (zeker, waarschijnlijk of onzeker) en het pad.</summary>
    private static Grid Regel(Resultaat r)
    {
        var (kleur, uitleg) = r.Zekerheid switch
        {
            Zekerheid.Zeker => ("AccentBrush", "Staat er letterlijk in"),
            Zekerheid.Waarschijnlijk => ("AccentBrushLight", "Op betekenis, haalt de ondergrens"),
            _ => ("TextMutedBrush", "Op betekenis, onder de ondergrens: onzeker"),
        };
        var rij = new Grid { ColumnSpacing = 12, Tag = r.Pad, Padding = new Thickness(0, 4, 0, 4) };
        rij.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
        rij.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var pil = Bouw.Pil($"{r.Percentage}%", kleur);
        ToolTipService.SetToolTip(pil, uitleg);
        var pad = Bouw.Tekst(r.Weergave);
        pad.TextTrimming = TextTrimming.CharacterEllipsis;
        pad.VerticalAlignment = VerticalAlignment.Center;
        ToolTipService.SetToolTip(pad, r.Pad);
        Grid.SetColumn(pad, 1);
        rij.Children.Add(pil);
        rij.Children.Add(pad);
        return rij;
    }

    /// <summary>Het gekozen resultaat (relatief pad) en de zoekvraag naar het formulier op het tabblad Meetlat.</summary>
    private void NaarMeetlat()
    {
        if ((_lijst.SelectedItem as FrameworkElement)?.Tag is not string pad || string.IsNullOrWhiteSpace(HuidigProject.Pad))
        {
            _stand.Text = "Kies eerst een resultaat in de lijst.";
            return;
        }

        var wortel = Path.GetDirectoryName(HuidigProject.Pad) ?? HuidigProject.Pad;
        _meetlat.VoegToe(_vraag.Text.Trim(), Path.GetRelativePath(wortel, pad));
        _tabs.SelectedItem = _tabMeetlat;
    }

    private void ToonCode()
    {
        if ((_lijst.SelectedItem as FrameworkElement)?.Tag is string pad)
        {
            _code.LaadBestand(pad);
            _codeTitel.Text = Path.GetFileName(pad);
        }
    }
}
