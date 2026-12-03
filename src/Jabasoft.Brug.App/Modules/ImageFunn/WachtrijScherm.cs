using Jabasoft.Brug.App.Layout;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// ImageFunn › Wachtrij: alles wat klaarstaat om gemaakt te worden, met per opdracht de modellen en hun stand. De
/// wachtrij zelf is <see cref="Beeldwachtrij"/> (beelden, video's en films) en loopt door ook als dit scherm dicht is; dit is alleen het venster
/// erop: Hervat, Pauzeer, Stop huidige, Wis afgehandeld, en per opdracht Opnieuw en Weghalen. Een klaar beeld klik je
/// open in Tekst naar beeld, een klare video of film in de map.
/// </summary>
public sealed class WachtrijScherm : UserControl
{
    private readonly StackPanel _lijst = new() { Spacing = 4 };
    private readonly TextBlock _melding = Bouw.Melding("");
    private readonly Dictionary<WachtrijTaak, TextBlock> _taakTeksten = [];
    private readonly Button _hervat;
    private readonly Button _pauze;
    private readonly Button _stop;
    private readonly Button _wis;

    public WachtrijScherm()
    {
        _hervat = Bouw.Knop("Hervat", (_, _) => Beeldwachtrij.Hervat());
        ToolTipService.SetToolTip(_hervat, "Laat de wachtrij (verder) lopen.");
        _pauze = Bouw.Knop("Pauzeer", (_, _) => Beeldwachtrij.Pauzeer(), "AccentBrushLight");
        ToolTipService.SetToolTip(_pauze, "Het beeld dat nu gemaakt wordt, wordt nog afgemaakt; daarna begint er geen nieuw.");
        _stop = Bouw.Knop("Stop huidige", async (_, _) => await Beeldwachtrij.StopHuidigeAsync(), "TextMutedBrush");
        ToolTipService.SetToolTip(_stop, "Stopt het beeld dat nu gemaakt wordt en pauzeert de wachtrij.");
        _wis = Bouw.Knop("Wis afgehandeld", (_, _) => Beeldwachtrij.WisAfgehandeld(), "TextMutedBrush");
        ToolTipService.SetToolTip(_wis, "Haalt wat klaar, mislukt of gestopt is uit de lijst. De beelden blijven in de galerij.");

        var inhoud = new StackPanel
        {
            Spacing = 12,
            Children = { _melding, Onderdelen.Knoppen(_hervat, _pauze, _stop, _wis), _lijst },
        };

        // Een compleet kader; de inhoud scrolt erbinnen.
        Content = new Blokkenraster("imagefunn.wachtrij",
            Blokkenraster.Rest(1, Blokkenraster.Deel(Bouw.Paneel("Wachtrij", Blokkenraster.Rol(inhoud), "per model"))));

        Loaded += (_, _) =>
        {
            Beeldwachtrij.Veranderd += Herbouw;
            Beeldwachtrij.Getik += VernieuwTekst;
            Herbouw();
        };
        Unloaded += (_, _) =>
        {
            Beeldwachtrij.Veranderd -= Herbouw;
            Beeldwachtrij.Getik -= VernieuwTekst;
        };
        Herbouw();
    }

    /// <summary>Tekent de wachtrij opnieuw: een regel per opdracht, daaronder de modellen met hun stand.</summary>
    private void Herbouw()
    {
        _lijst.Children.Clear();
        _taakTeksten.Clear();

        foreach (var opdracht in Beeldwachtrij.Opdrachten.ToList())
        {
            _lijst.Children.Add(Bouw.Scheiding());
            var omschrijving = opdracht.Soort == WachtrijOpdracht.Beeld ? Beeldstijl.Splits(opdracht.Prompt).Omschrijving : opdracht.Prompt;
            _lijst.Children.Add(Bouw.Tekst(Onderdelen.Kort(omschrijving.Length > 0 ? omschrijving : opdracht.Prompt, 160), "WaardeStijl", true));
            _lijst.Children.Add(Bouw.Tekst(Info(opdracht), "LabelStijl", true));

            foreach (var taak in opdracht.Taken)
            {
                _lijst.Children.Add(MaakTaakRegel(opdracht, taak));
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
                _lijst.Children.Add(rij);
            }
        }

        _hervat.Visibility = (!Beeldwachtrij.Loopt || Beeldwachtrij.Gepauzeerd) && Beeldwachtrij.Wachtend > 0 ? Visibility.Visible : Visibility.Collapsed;
        _pauze.Visibility = Beeldwachtrij.Loopt && !Beeldwachtrij.Gepauzeerd ? Visibility.Visible : Visibility.Collapsed;
        _stop.Visibility = Beeldwachtrij.Huidige is not null ? Visibility.Visible : Visibility.Collapsed;
        _wis.Visibility = Beeldwachtrij.HeeftAfgehandeld ? Visibility.Visible : Visibility.Collapsed;
        VernieuwTekst();
    }

    /// <summary>De regel onder de omschrijving: soort, formaat en wat bij die soort hoort.</summary>
    private static string Info(WachtrijOpdracht opdracht) => opdracht.Soort switch
    {
        WachtrijOpdracht.Video =>
            $"{(string.IsNullOrEmpty(opdracht.Bron) ? "Tekst naar video" : "Beeld naar video")} · {opdracht.Breedte} × {opdracht.Hoogte} · {opdracht.Seconden} s · {opdracht.Kwaliteit} · seed {opdracht.Seed}",
        WachtrijOpdracht.Film => $"Film · {opdracht.Scenes} scènes · {opdracht.Breedte} × {opdracht.Hoogte} · {opdracht.Kwaliteit}",
        _ => $"Beeld · {opdracht.Breedte} × {opdracht.Hoogte} · seed {opdracht.Seed}",
    };

    private static string TaakNaam(WachtrijOpdracht opdracht, WachtrijTaak taak) => opdracht.Soort switch
    {
        WachtrijOpdracht.Video => "Wan 2.2 A14B",
        WachtrijOpdracht.Film => "Film maken",
        _ => ModelNaam(taak.Model),
    };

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
            if (opdracht.Soort == WachtrijOpdracht.Beeld)
            {
                ToolTipService.SetToolTip(stand, "Klik om dit beeld te openen in Tekst naar beeld.");
                stand.Tapped += (_, _) => Doorgeven.Naar("imagefunn.tekstnaarbeeld", taak.Bestand);
            }
            else
            {
                ToolTipService.SetToolTip(stand, "Klik om het bestand in de map te tonen.");
                stand.Tapped += (_, _) => Onderdelen.ToonInMap(taak.Bestand);
            }
        }

        var regel = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, 2, 0, 2) };
        regel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        regel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        regel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        regel.Children.Add(Bouw.Bolletje(kleur, 10));
        var model = Bouw.Tekst(TaakNaam(opdracht, taak));
        Grid.SetColumn(model, 1);
        regel.Children.Add(model);
        Grid.SetColumn(stand, 2);
        regel.Children.Add(stand);
        return regel;
    }

    private static string ModelNaam(string tag) =>
        TekstNaarBeeld.Beeldmodellen.FirstOrDefault(m => m.Tag == tag).Naam?.Split(" - ")[0] ?? (tag.Length > 0 ? tag : "standaardmodel");

    private static string TaakTekst(WachtrijTaak taak) => taak.Status switch
    {
        WachtrijTaak.Wachtend => "wacht",
        WachtrijTaak.Bezig => taak.Voortgang > 0 ? $"{taak.Melding} · {taak.Voortgang:P0}" : taak.Melding ?? "bezig",
        WachtrijTaak.Klaar => $"klaar · {taak.Melding}",
        WachtrijTaak.Gestopt => "gestopt",
        _ => taak.Melding ?? "mislukt",
    };

    /// <summary>Alleen de tekst van de lopende taak en de melding bovenaan: zonder de lijst opnieuw op te bouwen.</summary>
    private void VernieuwTekst()
    {
        foreach (var (taak, tekst) in _taakTeksten)
        {
            tekst.Text = TaakTekst(taak);
        }

        var wachtend = Beeldwachtrij.Wachtend;
        _melding.Text = (Beeldwachtrij.Huidige, Beeldwachtrij.Gepauzeerd, wachtend) switch
        {
            (not null, true, _) => $"Pauzeert na het huidige beeld. {wachtend} wachten nog.",
            (not null, false, _) => $"Bezig. {wachtend} wachten nog.",
            (null, true, > 0) => $"Gepauzeerd. {wachtend} wachten; druk op Hervat.",
            (null, false, > 0) => $"{wachtend} wachten; druk op Hervat om te beginnen.",
            _ => Beeldwachtrij.Opdrachten.Count == 0
                ? "Niets in de wachtrij. Zet een opdracht in de wachtrij bij Tekst naar beeld, Beeld naar video, Tekst naar video of Film maken; hij begint vanzelf."
                : "De wachtrij is leeg.",
        };
    }
}
