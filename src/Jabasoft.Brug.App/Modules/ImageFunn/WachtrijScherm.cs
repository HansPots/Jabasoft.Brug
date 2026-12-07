using Jabasoft.Brug.App.Layout;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// ImageFunn › Wachtrij: het overzicht van alles wat klaarstaat, loopt of klaar is, als tabel: een rij per opdracht met
/// een miniatuur (het resultaat, of het beeld waar het om gaat), de soort (beeld, video, film of beschrijving), de
/// omschrijving met model en instellingen, de stand met voortgang, de tijd en de acties. Wat nog wacht is omhoog en
/// omlaag te zetten, aan te passen en te dupliceren; een beschrijving toont zijn tekst. De wachtrij zelf is
/// <see cref="Beeldwachtrij"/> en loopt door ook als dit scherm dicht is.
///
/// De tabel tekent zich meteen; de miniaturen komen er daarna in.
/// </summary>
public sealed class WachtrijScherm : UserControl
{
    private static readonly GridLength[] Breedtes =
    [
        new(92), new(112), new(1, GridUnitType.Star), new(230), new(150), GridLength.Auto,
    ];

    private static readonly Dictionary<string, BitmapImage> Miniaturen = [];

    /// <summary>De delen van een rij die tijdens het maken van tekst veranderen.</summary>
    private sealed record Rij(TextBlock Stand, ProgressBar Balk, TextBlock Tijd, WachtrijOpdracht Opdracht);

    private readonly StackPanel _tabel = new() { Spacing = 0 };
    private readonly TextBlock _melding = Bouw.Melding("");
    private readonly Dictionary<WachtrijTaak, Rij> _rijen = [];
    private readonly CheckBox _groeperen = new() { Content = "Per model groeperen (scheelt wisselen van model)", IsChecked = Beeldwachtrij.Groeperen };
    private readonly Button _hervat;
    private readonly Button _pauze;
    private readonly Button _stop;
    private readonly Button _wis;

    public WachtrijScherm()
    {
        _hervat = Bouw.Knop("Hervat", (_, _) => Beeldwachtrij.Hervat());
        ToolTipService.SetToolTip(_hervat, "Laat de wachtrij (verder) lopen.");
        _pauze = Bouw.Knop("Pauzeer", (_, _) => Beeldwachtrij.Pauzeer(), "AccentBrushLight");
        ToolTipService.SetToolTip(_pauze, "Wat nu gemaakt wordt, wordt nog afgemaakt; daarna begint er niets nieuws.");
        _stop = Bouw.Knop("Stop huidige", async (_, _) => await Beeldwachtrij.StopHuidigeAsync(), "TextMutedBrush");
        ToolTipService.SetToolTip(_stop, "Stopt wat nu gemaakt wordt en pauzeert de wachtrij.");
        _wis = Bouw.Knop("Wis afgehandeld", (_, _) => Beeldwachtrij.WisAfgehandeld(), "TextMutedBrush");
        ToolTipService.SetToolTip(_wis, "Haalt wat klaar, mislukt of gestopt is uit de lijst. De resultaten zelf blijven bestaan.");
        ToolTipService.SetToolTip(_groeperen, "Aan: wat voor het model dat nu geladen is wacht, gaat voor (de wachtrij wisselt zo weinig mogelijk van model). Uit: strikt op volgorde van de lijst. In beide gevallen gaat een prompt voor zodra er van model gewisseld wordt.");
        _groeperen.Checked += (_, _) => Beeldwachtrij.Groeperen = true;
        _groeperen.Unchecked += (_, _) => Beeldwachtrij.Groeperen = false;

        var inhoud = new StackPanel
        {
            Spacing = 12,
            Children = { _melding, Onderdelen.Knoppen(_hervat, _pauze, _stop, _wis), _groeperen, _tabel },
        };

        // Een compleet kader; de inhoud scrolt erbinnen.
        Content = new Blokkenraster("imagefunn.wachtrij",
            Blokkenraster.Rest(1, Blokkenraster.Deel(Bouw.Paneel("Wachtrij", Blokkenraster.Rol(inhoud), "overzicht"))));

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

    // ---------------------------------------------------------------- de tabel

    private static Grid Kolomgrid()
    {
        var grid = new Grid { ColumnSpacing = 14 };
        foreach (var breedte in Breedtes)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = breedte });
        }

        grid.ColumnDefinitions[2].MinWidth = 200;
        return grid;
    }

    private void Herbouw()
    {
        _tabel.Children.Clear();
        _rijen.Clear();

        if (Beeldwachtrij.Opdrachten.Count > 0)
        {
            var kop = Kolomgrid();
            kop.Margin = new Thickness(0, 0, 0, 6);
            string[] titels = ["", "Soort", "Omschrijving", "Stand", "Tijd", "Acties"];
            for (var i = 0; i < titels.Length; i++)
            {
                var titel = Bouw.Tekst(titels[i].ToUpper(Bouw.Nl), "LabelStijl");
                Grid.SetColumn(titel, i);
                kop.Children.Add(titel);
            }

            _tabel.Children.Add(kop);
        }

        var plek = 0;
        foreach (var opdracht in Beeldwachtrij.Opdrachten.ToList())
        {
            foreach (var taak in opdracht.Taken)
            {
                _tabel.Children.Add(Bouw.Scheiding());
                _tabel.Children.Add(MaakRij(opdracht, taak, taak.Status == WachtrijTaak.Wachtend ? ++plek : 0));
            }
        }

        var loopt = Beeldwachtrij.Loopt;
        _hervat.Visibility = (!loopt || Beeldwachtrij.Gepauzeerd) && Beeldwachtrij.Wachtend > 0 ? Visibility.Visible : Visibility.Collapsed;
        _pauze.Visibility = loopt && !Beeldwachtrij.Gepauzeerd ? Visibility.Visible : Visibility.Collapsed;
        _stop.Visibility = Beeldwachtrij.Huidige is not null ? Visibility.Visible : Visibility.Collapsed;
        _wis.Visibility = Beeldwachtrij.HeeftAfgehandeld ? Visibility.Visible : Visibility.Collapsed;
        VernieuwTekst();
    }

    private UIElement MaakRij(WachtrijOpdracht opdracht, WachtrijTaak taak, int plek)
    {
        var rij = Kolomgrid();
        rij.Padding = new Thickness(0, 6, 0, 6);

        // Miniatuur.
        var bronBeeld = opdracht.Soort switch
        {
            WachtrijOpdracht.Beeld => taak.Bestand,
            WachtrijOpdracht.Tekst or WachtrijOpdracht.Video => opdracht.Bron,
            _ => null,
        };
        var beeld = new Image { Stretch = Stretch.Uniform };
        var vlak = new Border
        {
            Width = 92,
            Height = 64,
            CornerRadius = new CornerRadius(6, 6, 6, 6),
            Background = Bouw.Kleur("BackgroundBrush"),
            BorderBrush = Bouw.Kleur("BorderBrush"),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new Grid
            {
                Children =
                {
                    new TextBlock
                    {
                        Text = opdracht.Soort == WachtrijOpdracht.Video ? "▶" : opdracht.Soort == WachtrijOpdracht.Film ? "🎬" : opdracht.Soort == WachtrijOpdracht.Tekst ? "T" : opdracht.Soort == WachtrijOpdracht.Schrijven ? "P" : "…",
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Foreground = Bouw.Kleur("TextMutedBrush"),
                    },
                    beeld,
                },
            },
        };
        if (bronBeeld is not null)
        {
            _ = LaadMiniatuurAsync(beeld, bronBeeld);
        }

        Zet(rij, vlak, 0);

        // Soort en plek in de rij.
        var soort = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Top };
        soort.Children.Add(Bouw.Pil(SoortNaam(opdracht.Soort), opdracht.Soort switch
        {
            WachtrijOpdracht.Video => "AccentBrushLight",
            WachtrijOpdracht.Film => "TextMutedBrush",
            WachtrijOpdracht.Tekst or WachtrijOpdracht.Schrijven => "AccentBrushDark",
            _ => "AccentBrush",
        }));
        if (plek > 0)
        {
            soort.Children.Add(Bouw.Tekst($"nr {plek} in de rij", "LabelStijl"));
        }

        Zet(rij, soort, 1);

        // Omschrijving, met eronder model en instellingen (en bij een beschrijving wat het model zag).
        var omschrijving = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Top };
        var tekst = opdracht.Soort switch
        {
            WachtrijOpdracht.Beeld => Beeldstijl.Splits(opdracht.Prompt).Omschrijving is { Length: > 0 } o ? o : opdracht.Prompt,
            WachtrijOpdracht.Tekst => string.IsNullOrWhiteSpace(opdracht.Wens) ? opdracht.Prompt : $"{opdracht.Prompt} - {opdracht.Wens}",
            _ => opdracht.Prompt,
        };
        var kop = Bouw.Tekst(Onderdelen.Kort(tekst, 240), "WaardeStijl", true);
        ToolTipService.SetToolTip(kop, opdracht.Prompt);
        omschrijving.Children.Add(kop);
        omschrijving.Children.Add(Bouw.Tekst(Details(opdracht, taak), "LabelStijl", true));
        if (opdracht.Soort is WachtrijOpdracht.Tekst or WachtrijOpdracht.Schrijven && taak.Tekst is { Length: > 0 } gelezen)
        {
            omschrijving.Children.Add(Bouw.Tekst(Onderdelen.Kort(gelezen.ReplaceLineEndings(" "), 320), "LabelStijl", true));
        }

        Zet(rij, omschrijving, 2);

        // Stand met voortgangsbalk.
        var standtekst = Bouw.Tekst(TaakTekst(taak), "LabelStijl", true);
        var balk = Onderdelen.Voortgang();
        balk.Visibility = taak.Status == WachtrijTaak.Bezig ? Visibility.Visible : Visibility.Collapsed;
        balk.Value = taak.Voortgang;
        var stand = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Top };
        stand.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { Bouw.Bolletje(StatusKleur(taak.Status), 10), Bouw.Tekst(taak.Status.ToUpper(Bouw.Nl), "LabelStijl") },
        });
        stand.Children.Add(standtekst);
        stand.Children.Add(balk);
        Zet(rij, stand, 3);

        // Tijd.
        var tijd = Bouw.Tekst(TijdTekst(opdracht, taak), "LabelStijl", true);
        tijd.VerticalAlignment = VerticalAlignment.Top;
        Zet(rij, tijd, 4);

        // Acties.
        Zet(rij, MaakActies(opdracht, taak), 5);

        _rijen[taak] = new Rij(standtekst, balk, tijd, opdracht);
        return rij;
    }

    private static void Zet(Grid rij, FrameworkElement deel, int kolom)
    {
        Grid.SetColumn(deel, kolom);
        rij.Children.Add(deel);
    }

    private StackPanel MaakActies(WachtrijOpdracht opdracht, WachtrijTaak taak)
    {
        var acties = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Top };
        switch (taak.Status)
        {
            case WachtrijTaak.Wachtend:
                acties.Children.Add(IconKnop("", "Eerder in de rij", (_, _) => Beeldwachtrij.Verplaats(opdracht, -1)));
                acties.Children.Add(IconKnop("", "Later in de rij", (_, _) => Beeldwachtrij.Verplaats(opdracht, 1)));
                if (opdracht.Soort != WachtrijOpdracht.Film)
                {
                    acties.Children.Add(IconKnop("", "Aanpassen", async (_, _) => await BewerkAsync(opdracht), "AccentBrushLight"));
                }

                break;
            case WachtrijTaak.Klaar:
                if (opdracht.Soort is WachtrijOpdracht.Tekst or WachtrijOpdracht.Schrijven)
                {
                    acties.Children.Add(IconKnop("", "Lees de tekst van het model", async (_, _) => await ToonTekstAsync(taak)));
                }
                else if (opdracht.Soort == WachtrijOpdracht.Beeld)
                {
                    acties.Children.Add(IconKnop("", "Open in Tekst naar beeld", (_, _) => Doorgeven.Naar("imagefunn.tekstnaarbeeld", taak.Bestand!)));
                }
                else
                {
                    acties.Children.Add(IconKnop("", "Toon in de map", (_, _) => Onderdelen.ToonInMap(taak.Bestand)));
                }

                break;
            case WachtrijTaak.Mislukt or WachtrijTaak.Gestopt:
                acties.Children.Add(IconKnop("", "Opnieuw proberen", (_, _) => Beeldwachtrij.Opnieuw(opdracht), "AccentBrushLight"));
                break;
        }

        if (taak.Status != WachtrijTaak.Bezig)
        {
            acties.Children.Add(IconKnop("", "Dupliceren (met een nieuwe seed)", (_, _) => Beeldwachtrij.Dupliceer(opdracht)));
            acties.Children.Add(IconKnop("", "Uit de lijst halen", (_, _) => Beeldwachtrij.Verwijder(opdracht), "TextMutedBrush"));
        }

        return acties;
    }

    private static Button IconKnop(string glyph, string tip, RoutedEventHandler klik, string kleur = "AccentBrush")
    {
        var knop = new Button
        {
            Style = Bouw.Stijl("MenuKnopStijl"),
            Width = 34,
            Height = 30,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(10, 10, 10, 0),
            Background = Bouw.Kleur(kleur),
            Content = new FontIcon { Glyph = glyph, FontSize = 14 },
        };
        ToolTipService.SetToolTip(knop, tip);
        knop.Click += klik;
        return knop;
    }

    private async Task LaadMiniatuurAsync(Image beeld, string pad)
    {
        if (!Miniaturen.TryGetValue(pad, out var miniatuur))
        {
            if (await Onderdelen.LaadBeeldAsync(pad, 184) is not { } geladen)
            {
                return;
            }

            Miniaturen[pad] = miniatuur = geladen;
        }

        beeld.Source = miniatuur;
    }

    // ---------------------------------------------------------------- tekst per rij

    private static string SoortNaam(string soort) => soort switch
    {
        WachtrijOpdracht.Video => "Video",
        WachtrijOpdracht.Film => "Film",
        WachtrijOpdracht.Tekst => "Beschrijving",
        WachtrijOpdracht.Schrijven => "Prompt",
        _ => "Beeld",
    };

    private static string StatusKleur(string status) => status switch
    {
        WachtrijTaak.Klaar => "HealthOkBrush",
        WachtrijTaak.Bezig => "HealthBusyBrush",
        WachtrijTaak.Mislukt => "HealthErrorBrush",
        _ => "TextMutedBrush",
    };

    /// <summary>Onder de omschrijving: het model en wat bij die soort hoort.</summary>
    private static string Details(WachtrijOpdracht o, WachtrijTaak taak) => o.Soort switch
    {
        WachtrijOpdracht.Video =>
            $"{(string.IsNullOrEmpty(o.Bron) ? "Tekst naar video" : "Beeld naar video")} · Wan 2.2 A14B · {o.Breedte} × {o.Hoogte} · {o.Seconden} s · {o.Kwaliteit} · seed {o.Seed}",
        WachtrijOpdracht.Film => $"Film maken · {o.Scenes} scènes · {o.Breedte} × {o.Hoogte} · {o.Kwaliteit}",
        WachtrijOpdracht.Tekst => $"Beeld naar tekst · {BeeldNaarTekst.DoelNaam(o.Doel)}",
        WachtrijOpdracht.Schrijven => $"{PromptNaam(o)} · {o.Taalmodel ?? "standaardmodel"}",
        _ => $"{ModelNaam(taak.Model)} · {o.Breedte} × {o.Hoogte} · seed {o.Seed}",
    };

    private static string PromptNaam(WachtrijOpdracht o) => o.Schrijfsoort switch
    {
        Promptsoort.Scene => "Prompt voor een videoscène",
        Promptsoort.Beweging => "Prompt voor beweging",
        _ => o.Beeldmodel is { } model ? $"Prompt voor {ModelNaam(model)}" : "Prompt voor een beeld",
    };

    private static string ModelNaam(string tag) =>
        TekstNaarBeeld.Beeldmodellen.FirstOrDefault(m => m.Tag == tag).Naam?.Split(" - ")[0] ?? (tag.Length > 0 ? tag : "standaardmodel");

    private static string TaakTekst(WachtrijTaak taak) => taak.Status switch
    {
        WachtrijTaak.Wachtend => "wacht op zijn beurt",
        WachtrijTaak.Bezig => taak.Voortgang > 0 ? $"{taak.Melding} · {taak.Voortgang:P0}" : taak.Melding ?? "bezig",
        WachtrijTaak.Klaar => taak.Melding ?? "klaar",
        WachtrijTaak.Gestopt => "gestopt",
        _ => taak.Melding ?? "mislukt",
    };

    /// <summary>Aangemaakt, en erna hoe lang het duurde (of al duurt).</summary>
    private static string TijdTekst(WachtrijOpdracht opdracht, WachtrijTaak taak)
    {
        var regels = $"{opdracht.GemaaktOp.LocalDateTime:dd-MM HH:mm}";
        if (taak.GestartOp is { } start)
        {
            var duur = (taak.KlaarOp ?? DateTimeOffset.Now) - start;
            regels += $"\n{(taak.Status == WachtrijTaak.Bezig ? "al " : "")}{Bouw.Duur(duur)}";
        }

        return regels;
    }

    /// <summary>Alleen de stand, voortgang en tijd van de lopende taak en de melding bovenaan: zonder de tabel opnieuw op te bouwen.</summary>
    private void VernieuwTekst()
    {
        foreach (var (taak, rij) in _rijen)
        {
            rij.Stand.Text = TaakTekst(taak);
            rij.Balk.Value = taak.Voortgang;
            rij.Tijd.Text = TijdTekst(rij.Opdracht, taak);
        }

        var wachtend = Beeldwachtrij.Wachtend;
        _melding.Text = (Beeldwachtrij.Huidige, Beeldwachtrij.Gepauzeerd, wachtend) switch
        {
            (not null, true, _) => $"Pauzeert na het huidige. {wachtend} wachten nog.",
            (not null, false, _) => $"Bezig. {wachtend} wachten nog.",
            (null, true, > 0) => $"Gepauzeerd. {wachtend} wachten; druk op Hervat.",
            (null, false, > 0) => $"{wachtend} wachten; druk op Hervat om te beginnen.",
            _ => Beeldwachtrij.Opdrachten.Count == 0
                ? "Niets in de wachtrij. Zet een opdracht in de wachtrij bij Tekst naar beeld, Beeld naar video, Tekst naar video, Film maken of Beeld naar tekst; hij begint vanzelf."
                : "De wachtrij is leeg.",
        };
    }

    // ---------------------------------------------------------------- aanpassen en lezen

    /// <summary>Past een opdracht aan die nog wacht: omschrijving, negatief, seed en model (beeld), kwaliteit (video) of vraag (beschrijving).</summary>
    private async Task BewerkAsync(WachtrijOpdracht opdracht)
    {
        if (opdracht.Taken.Any(t => t.Status != WachtrijTaak.Wachtend))
        {
            return;
        }

        var taak = opdracht.Taken[0];
        var paneel = new StackPanel { Spacing = 12, MinWidth = 520 };
        TextBox? prompt = null, negatief = null, seed = null, wens = null;
        ComboBox? model = null, kwaliteit = null, doel = null;

        if (opdracht.Soort == WachtrijOpdracht.Tekst)
        {
            doel = Onderdelen.Keuze("Wat wil je weten?", BeeldNaarTekst.Doelen, opdracht.Doel);
            wens = new TextBox { Header = "Extra wens (mag leeg)", Text = opdracht.Wens };
            paneel.Children.Add(doel);
            paneel.Children.Add(wens);
        }
        else if (opdracht.Soort == WachtrijOpdracht.Schrijven)
        {
            prompt = new TextBox { Header = "Omschrijving (hier maakt het taalmodel een prompt van)", Text = opdracht.Prompt, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 150 };
            paneel.Children.Add(prompt);
        }
        else
        {
            prompt = new TextBox { Header = "Omschrijving (zoals hij naar het model gaat)", Text = opdracht.Prompt, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 150 };
            negatief = new TextBox { Header = "Negatief", Text = opdracht.Negatief, TextWrapping = TextWrapping.Wrap };
            seed = new TextBox { Header = "Seed", Text = opdracht.Seed.ToString(Bouw.Nl) };
            paneel.Children.Add(prompt);
            paneel.Children.Add(negatief);
            paneel.Children.Add(seed);
            if (opdracht.Soort == WachtrijOpdracht.Beeld)
            {
                model = Onderdelen.Keuze("Beeldmodel", TekstNaarBeeld.Beeldmodellen, taak.Model);
                paneel.Children.Add(model);
            }
            else
            {
                kwaliteit = Onderdelen.Keuze("Kwaliteit", Onderdelen.Kwaliteiten, opdracht.Kwaliteit);
                paneel.Children.Add(kwaliteit);
            }
        }

        var dialoog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Opdracht aanpassen",
            Content = new ScrollViewer { Content = paneel, MaxHeight = 560 },
            PrimaryButtonText = "Bewaar",
            CloseButtonText = "Annuleren",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialoog.ShowAsync() != ContentDialogResult.Primary || taak.Status != WachtrijTaak.Wachtend)
        {
            return;
        }

        if (doel is not null && wens is not null)
        {
            opdracht.Doel = Onderdelen.Gekozen(doel);
            opdracht.Wens = wens.Text.Trim();
        }

        if (prompt is not null && prompt.Text.Trim().Length > 0)
        {
            opdracht.Prompt = prompt.Text.Trim();
        }

        if (negatief is not null)
        {
            opdracht.Negatief = negatief.Text.Trim();
        }

        if (seed is not null && int.TryParse(seed.Text.Trim(), out var nieuweSeed) && nieuweSeed >= 0)
        {
            opdracht.Seed = nieuweSeed;
        }

        if (model is not null)
        {
            taak.Model = Onderdelen.Gekozen(model);
        }

        if (kwaliteit is not null)
        {
            opdracht.Kwaliteit = Onderdelen.Gekozen(kwaliteit);
        }

        Beeldwachtrij.Aangepast();
    }

    /// <summary>De tekst van een beschrijving of prompt, om te lezen, te kopiëren of om er een beeld van te laten maken.</summary>
    private async Task ToonTekstAsync(WachtrijTaak taak)
    {
        var tekst = taak.Tekst ?? "";
        var opdracht = Beeldwachtrij.Opdrachten.FirstOrDefault(o => o.Taken.Contains(taak));
        var geschreven = opdracht?.Soort == WachtrijOpdracht.Schrijven;
        var voorBeeld = geschreven ? opdracht!.Schrijfsoort == Promptsoort.Beeld : opdracht?.Doel == "prompt";
        var dialoog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = opdracht is null ? "Beschrijving" : geschreven ? PromptNaam(opdracht) : BeeldNaarTekst.DoelNaam(opdracht.Doel),
            Content = new TextBox
            {
                Text = tekst,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                IsReadOnly = true,
                MinWidth = 560,
                Height = 380,
            },
            PrimaryButtonText = "Kopieer",
            SecondaryButtonText = voorBeeld ? "Maak er een beeld van" : "",
            CloseButtonText = "Sluiten",
        };
        var keuze = await dialoog.ShowAsync();
        if (keuze == ContentDialogResult.Primary)
        {
            var pakket = new DataPackage();
            pakket.SetText(tekst);
            Clipboard.SetContent(pakket);
        }
        else if (keuze == ContentDialogResult.Secondary)
        {
            Doorgeven.TekstNaar("imagefunn.tekstnaarbeeld", tekst.Trim());
        }
    }
}
