using Jabasoft.Brug.App.Layout;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// Het wachtrijdeel van Tekst naar beeld: beeldmodellen aanvinken (elk aangevinkt model maakt een beeld van de
/// opdracht) en de opdrachten die klaarstaan. De wachtrij zelf is <see cref="Beeldwachtrij"/>; dit is alleen het
/// scherm ervoor. Alles wat je maakt gaat via de wachtrij, ook één beeld met één model.
/// </summary>
public sealed partial class TekstNaarBeeld
{
    private const string VoorkeurModellen = "ImageFunn.Beeldmodellen";

    private readonly List<CheckBox> _modelVinkjes = [];
    private readonly StackPanel _wachtrijLijst = new() { Spacing = 4 };
    private readonly TextBlock _wachtrijMelding = Bouw.Melding("");
    private readonly Dictionary<WachtrijTaak, TextBlock> _taakTeksten = [];

    private Button _wachtrijHervat = null!;
    private Button _wachtrijPauze = null!;
    private Button _wachtrijStop = null!;
    private Button _wachtrijWis = null!;

    /// <summary>Wordt bij elk getoond beeld één hoger: zo zie je of je tijdens het wachten zelf een ander beeld hebt gekozen.</summary>
    private int _toonTeller;

    private int _toonTellerBijToevoegen;
    private bool _bezig;

    // ---------------------------------------------------------------- modellen aanvinken

    private StackPanel MaakModelKeuze()
    {
        var bewaard = Voorkeuren.Lees(VoorkeurModellen)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet();
        if (!bewaard.Overlaps(Beeldmodellen.Select(m => m.Tag)))
        {
            bewaard = [Voorkeuren.Lees(Beeldservice.VoorkeurBeeldmodel, "realvis")];
        }

        var raster = Bouw.Kolommen(2, 4);
        for (var i = 0; i < Beeldmodellen.Length; i++)
        {
            var (tag, naam) = Beeldmodellen[i];
            var vinkje = new CheckBox
            {
                Tag = tag,
                IsChecked = bewaard.Contains(tag),
                MinWidth = 0,
                Content = new TextBlock { Text = naam, TextWrapping = TextWrapping.Wrap },
            };
            vinkje.Checked += (_, _) => ModelKeuzeGewijzigd();
            vinkje.Unchecked += (_, _) => ModelKeuzeGewijzigd();
            _modelVinkjes.Add(vinkje);
            Bouw.Zet(raster, vinkje, i / 2, i % 2);
        }

        return new StackPanel
        {
            Spacing = 4,
            Children =
            {
                Bouw.Tekst("Beeldmodellen - vink er een of meer aan; elk aangevinkt model maakt een beeld van deze opdracht", "LabelStijl", true),
                raster,
            },
        };
    }

    private void ModelKeuzeGewijzigd()
    {
        Voorkeuren.Bewaar(VoorkeurModellen, string.Join(",", GekozenModellen()));
        ZetTip();
    }

    /// <summary>De aangevinkte modellen, in de volgorde van de lijst.</summary>
    private List<string> GekozenModellen() =>
        _modelVinkjes.Where(v => v.IsChecked == true).Select(v => (string)v.Tag).ToList();

    /// <summary>Het eerste aangevinkte model: voor wat maar één model kan gebruiken (verbeteren van de prompt, bijsturen).</summary>
    private string EersteModel() => GekozenModellen().FirstOrDefault() ?? "realvis";

    // ---------------------------------------------------------------- opdracht in de wachtrij

    /// <summary>Zet de opdracht (omschrijving met stijltekst, negatief, formaat, seed) voor elk aangevinkt model in de wachtrij.</summary>
    private void ZetInWachtrij()
    {
        var tekst = _omschrijving.Text.Trim();
        if (tekst.Length == 0)
        {
            _status.Text = "Typ eerst een omschrijving van het beeld.";
            return;
        }

        var modellen = GekozenModellen();
        if (modellen.Count == 0)
        {
            _status.Text = "Vink minstens één beeldmodel aan.";
            return;
        }

        if (!LeesSeed(out var seed))
        {
            return;
        }

        // De omschrijving zoals je hem typte, met het vak Stijltekst erachter: niets vertaald. Een lege seed wordt één
        // vaste seed voor de hele opdracht, gedeeld door alle modellen, zodat ze eerlijk te vergelijken zijn.
        var prompt = Beeldstijl.Samen(tekst, _stijltekst.Text);
        var formaat = Onderdelen.Gekozen(_formaat).Split('x');
        var gebruikteSeed = seed ?? Random.Shared.Next(0, int.MaxValue);

        _toonTellerBijToevoegen = _toonTeller;
        Beeldwachtrij.VoegToe(prompt, _negatief.Text.Trim(), int.Parse(formaat[0], Bouw.Nl), int.Parse(formaat[1], Bouw.Nl), gebruikteSeed, modellen);
        _status.Text = modellen.Count == 1
            ? $"In de wachtrij gezet - seed {gebruikteSeed}."
            : $"In de wachtrij gezet voor {modellen.Count} modellen - seed {gebruikteSeed}.";
    }

    // ---------------------------------------------------------------- het wachtrijpaneel

    private FrameworkElement MaakWachtrijPaneel()
    {
        _wachtrijHervat = Bouw.Knop("Hervat", (_, _) => Beeldwachtrij.Hervat());
        ToolTipService.SetToolTip(_wachtrijHervat, "Laat de wachtrij (verder) lopen.");
        _wachtrijPauze = Bouw.Knop("Pauzeer", (_, _) => Beeldwachtrij.Pauzeer(), "AccentBrushLight");
        ToolTipService.SetToolTip(_wachtrijPauze, "Het beeld dat nu gemaakt wordt, wordt nog afgemaakt; daarna begint er geen nieuw.");
        _wachtrijStop = Bouw.Knop("Stop huidige", async (_, _) => await Beeldwachtrij.StopHuidigeAsync(), "TextMutedBrush");
        ToolTipService.SetToolTip(_wachtrijStop, "Stopt het beeld dat nu gemaakt wordt en pauzeert de wachtrij.");
        _wachtrijWis = Bouw.Knop("Wis afgehandeld", (_, _) => Beeldwachtrij.WisAfgehandeld(), "TextMutedBrush");
        ToolTipService.SetToolTip(_wachtrijWis, "Haalt wat klaar, mislukt of gestopt is uit de lijst. De beelden blijven in de galerij.");

        var inhoud = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                _wachtrijMelding,
                Onderdelen.Knoppen(_wachtrijHervat, _wachtrijPauze, _wachtrijStop, _wachtrijWis),
                _wachtrijLijst,
            },
        };

        Loaded += (_, _) =>
        {
            Beeldwachtrij.Veranderd += HerbouwWachtrij;
            Beeldwachtrij.Getik += VernieuwWachtrijTekst;
            Beeldwachtrij.TaakKlaar += WachtrijTaakKlaar;
            HerbouwWachtrij();
        };
        Unloaded += (_, _) =>
        {
            Beeldwachtrij.Veranderd -= HerbouwWachtrij;
            Beeldwachtrij.Getik -= VernieuwWachtrijTekst;
            Beeldwachtrij.TaakKlaar -= WachtrijTaakKlaar;
        };
        HerbouwWachtrij();
        return Bouw.Paneel("Wachtrij", inhoud, "per model");
    }

    /// <summary>Tekent de wachtrij opnieuw: een regel per opdracht, daaronder de modellen met hun stand.</summary>
    private void HerbouwWachtrij()
    {
        _wachtrijLijst.Children.Clear();
        _taakTeksten.Clear();

        foreach (var opdracht in Beeldwachtrij.Opdrachten.ToList())
        {
            _wachtrijLijst.Children.Add(Bouw.Scheiding());
            var (omschrijving, _) = Beeldstijl.Splits(opdracht.Prompt);
            _wachtrijLijst.Children.Add(Bouw.Tekst(Onderdelen.Kort(omschrijving.Length > 0 ? omschrijving : opdracht.Prompt, 110), "WaardeStijl", true));
            _wachtrijLijst.Children.Add(Bouw.Tekst($"{opdracht.Breedte} × {opdracht.Hoogte} · seed {opdracht.Seed}", "LabelStijl"));

            foreach (var taak in opdracht.Taken)
            {
                _wachtrijLijst.Children.Add(MaakTaakRegel(opdracht, taak));
            }

            var knoppen = new List<UIElement>();
            if (opdracht.Taken.Any(t => t.Status is WachtrijTaak.Mislukt or WachtrijTaak.Gestopt))
            {
                knoppen.Add(Bouw.Knop("Opnieuw", (_, _) => Beeldwachtrij.Opnieuw(opdracht), "AccentBrushLight"));
            }

            if (opdracht.Taken.Any(t => t.Status == WachtrijTaak.Wachtend))
            {
                knoppen.Add(Bouw.Knop("Weghalen", (_, _) => Beeldwachtrij.Verwijder(opdracht), "TextMutedBrush"));
            }

            if (knoppen.Count > 0)
            {
                var rij = Onderdelen.Knoppen([.. knoppen]);
                rij.Margin = new Thickness(0, 4, 0, 0);
                _wachtrijLijst.Children.Add(rij);
            }
        }

        _wachtrijHervat.Visibility = (!Beeldwachtrij.Loopt || Beeldwachtrij.Gepauzeerd) && Beeldwachtrij.Wachtend > 0 ? Visibility.Visible : Visibility.Collapsed;
        _wachtrijPauze.Visibility = Beeldwachtrij.Loopt && !Beeldwachtrij.Gepauzeerd ? Visibility.Visible : Visibility.Collapsed;
        _wachtrijStop.Visibility = Beeldwachtrij.Huidige is not null ? Visibility.Visible : Visibility.Collapsed;
        _wachtrijWis.Visibility = Beeldwachtrij.HeeftAfgehandeld ? Visibility.Visible : Visibility.Collapsed;
        VernieuwWachtrijTekst();
    }

    private Grid MaakTaakRegel(WachtrijOpdracht opdracht, WachtrijTaak taak)
    {
        var kleur = taak.Status switch
        {
            WachtrijTaak.Klaar => "HealthOk",
            WachtrijTaak.Bezig => "HealthBusy",
            WachtrijTaak.Mislukt => "HealthError",
            _ => "TextMutedBrush",
        };

        var stand = Bouw.Tekst(TaakTekst(taak), "LabelStijl", true);
        _taakTeksten[taak] = stand;
        if (taak.Status == WachtrijTaak.Klaar && taak.Bestand is not null)
        {
            ToolTipService.SetToolTip(stand, "Klik om dit beeld groot te tonen.");
            stand.Tapped += async (_, _) => await ToonAsync(taak.Bestand, opdracht.Prompt);
        }

        var regel = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, 2, 0, 2) };
        regel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        regel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        regel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        regel.Children.Add(Bouw.Bolletje(kleur, 10));
        var model = Bouw.Tekst(ModelNaam(taak.Model));
        Grid.SetColumn(model, 1);
        regel.Children.Add(model);
        Grid.SetColumn(stand, 2);
        regel.Children.Add(stand);
        return regel;
    }

    private static string TaakTekst(WachtrijTaak taak) => taak.Status switch
    {
        WachtrijTaak.Wachtend => "wacht",
        WachtrijTaak.Bezig => taak.Voortgang > 0 ? $"{taak.Melding} · {taak.Voortgang:P0}" : taak.Melding ?? "bezig",
        WachtrijTaak.Klaar => $"klaar · {taak.Melding}",
        WachtrijTaak.Gestopt => "gestopt",
        _ => taak.Melding ?? "mislukt",
    };

    /// <summary>Alleen de tekst van de lopende taak en de melding bovenaan: zonder de lijst opnieuw op te bouwen.</summary>
    private void VernieuwWachtrijTekst()
    {
        foreach (var (taak, tekst) in _taakTeksten)
        {
            tekst.Text = TaakTekst(taak);
        }

        var wachtend = Beeldwachtrij.Wachtend;
        _wachtrijMelding.Text = (Beeldwachtrij.Huidige, Beeldwachtrij.Gepauzeerd, wachtend) switch
        {
            (not null, true, _) => $"Pauzeert na het huidige beeld. {wachtend} wachten nog.",
            (not null, false, _) => $"Bezig. {wachtend} wachten nog.",
            (null, true, > 0) => $"Gepauzeerd. {wachtend} wachten; druk op Hervat.",
            (null, false, > 0) => $"{wachtend} wachten; druk op Hervat om te beginnen.",
            _ => Beeldwachtrij.Opdrachten.Count == 0
                ? "Niets in de wachtrij. Vink modellen aan en kies Zet in wachtrij; hij begint vanzelf."
                : "De wachtrij is leeg.",
        };
    }

    /// <summary>Een beeld uit de wachtrij is klaar: de galerij ververst, en het laatste beeld komt groot in beeld als je intussen niets anders koos.</summary>
    private async void WachtrijTaakKlaar(WachtrijOpdracht opdracht, WachtrijTaak taak, bool wachtrijLeeg)
    {
        try
        {
            await VerversAsync();
            if (wachtrijLeeg && !_bezig && _toonTeller == _toonTellerBijToevoegen && taak.Bestand is not null)
            {
                await ToonAsync(taak.Bestand, opdracht.Prompt);
            }
        }
        catch (Exception fout)
        {
            App.AppLog.Schrijf("imagefunn", $"Wachtrij: resultaat tonen mislukt ({fout.Message})");
        }
    }
}
