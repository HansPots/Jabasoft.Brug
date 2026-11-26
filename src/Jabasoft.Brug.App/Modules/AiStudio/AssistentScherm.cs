using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>
/// AI Studio › Assistent, met twee tabbladen. Project: vragen over het gekozen project, met de passende bestanden als
/// context (zoekindex, extra rondes als het model meer nodig heeft, controle van de bronnen). Afbeelding: een gesprek
/// over een afbeelding of ontwerp, zonder projectcontext, met het codemodel; "Gebruik in project" neemt het laatste
/// antwoord mee naar het projectgesprek. Rechts verschijnt het voorbeeld als een antwoord HTML bevat.
/// </summary>
public sealed class AssistentScherm : UserControl
{
    private readonly Projectgesprek _project = new();
    private readonly Gespreksvak _projectVak;
    private readonly Gespreksvak _beeldVak;
    private readonly Vrijgesprek _beeldGesprek;
    private readonly Voorbeeldpaneel _voorbeeld = new();
    private readonly TextBlock _projectNaam = Bouw.Melding("");
    private readonly Grid _vakken = new();
    private Gespreksvak _actief;

    public AssistentScherm()
    {
        _projectVak = new Gespreksvak("project",
            "Stel een vraag over het project: hoe iets werkt, waar iets staat, wat er moet veranderen. De passende bestanden gaan als context mee.",
            () => HuidigProject.Pad);
        _actief = _projectVak;
        _projectVak.Behandel = VraagProjectAsync;
        _projectVak.Gewist += (_, _) => _project.Wis();
        _projectVak.Hersteld += (_, beurten) => _project.Herstel(beurten);

        _beeldVak = new Gespreksvak("afbeelding",
            "Plak, sleep of kies een afbeelding (een schermontwerp, een schets) en vraag wat je wilt: beschrijven, nabouwen in HTML, verbeteren.",
            () => HuidigProject.Pad);
        _beeldGesprek = new Vrijgesprek(_beeldVak, "codeModel", "Afbeelding-gesprek");
        var gebruik = Bouw.Knop("Gebruik in project", (_, _) => GebruikInProject(), "AccentBrushLight");
        ToolTipService.SetToolTip(gebruik, "Neem de laatste vraag en het laatste antwoord mee naar het tabblad Project.");
        _beeldVak.VoegKnopToe(gebruik);

        foreach (var vak in new[] { _projectVak, _beeldVak })
        {
            vak.VoorbeeldGevraagd += async (_, v) => await _voorbeeld.ToonAsync(v.Html, v.Beelden);
        }

        _voorbeeld.BijvoegenGevraagd += (_, html) => _actief.VoegHtmlToe(html);

        _vakken.Children.Add(_projectVak);
        _vakken.Children.Add(_beeldVak);
        _beeldVak.Visibility = Visibility.Collapsed;

        var tabProject = new SelectorBarItem { Text = "Project", IsSelected = true };
        var tabBeeld = new SelectorBarItem { Text = "Afbeelding" };
        var tabs = new SelectorBar { Items = { tabProject, tabBeeld } };
        tabs.SelectionChanged += (s, _) =>
        {
            var beeld = s.SelectedItem == tabBeeld;
            _actief = beeld ? _beeldVak : _projectVak;
            _projectVak.Visibility = beeld ? Visibility.Collapsed : Visibility.Visible;
            _beeldVak.Visibility = beeld ? Visibility.Visible : Visibility.Collapsed;
        };

        var raster = new Grid { ColumnSpacing = 24 };
        raster.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        raster.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var gesprek = Bouw.Paneel("Assistent", new Grid
        {
            RowSpacing = 12,
            RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = new GridLength(1, GridUnitType.Star) } },
            Children = { tabs, Rij(_projectNaam, 1), Rij(_vakken, 2) },
        });
        var voorbeeld = Bouw.Paneel("Voorbeeld", _voorbeeld);
        voorbeeld.Width = 640;
        voorbeeld.Visibility = Visibility.Collapsed;
        _voorbeeld.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => voorbeeld.Visibility = _voorbeeld.Visibility);
        Grid.SetColumn(voorbeeld, 1);
        raster.Children.Add(gesprek);
        raster.Children.Add(voorbeeld);

        Content = new Grid { Margin = new Thickness(32, 24, 32, 32), Children = { raster } };

        ToonProject();
        HuidigProject.Gewijzigd += (_, _) => DispatcherQueue.TryEnqueue(async () =>
        {
            ToonProject();
            _projectVak.Nieuw();
            await _projectVak.HerlaadAsync();
            await _beeldVak.HerlaadAsync();
        });
    }

    private static FrameworkElement Rij(FrameworkElement element, int rij)
    {
        Grid.SetRow(element, rij);
        return element;
    }

    private void ToonProject() => _projectNaam.Text = string.IsNullOrWhiteSpace(HuidigProject.Pad)
        ? "Nog geen project gekozen: doe dat op AI Studio › Project. Het tabblad Afbeelding werkt ook zonder."
        : $"Project: {Path.GetFileName(HuidigProject.Pad)}";

    private async Task VraagProjectAsync(Vraagstuk vraag)
    {
        var weergave = vraag.Tekst
                       + (vraag.Beelden.Count > 0 ? $"\n📎 {vraag.Beelden.Count} afbeelding(en) bijgevoegd" : "")
                       + (vraag.Html is not null ? "\n📎 HTML bijgevoegd" : "");
        _projectVak.Toon("user", weergave);

        var pad = HuidigProject.Pad;
        if (string.IsNullOrWhiteSpace(pad) || !File.Exists(pad))
        {
            _projectVak.Toon("melding", "Kies eerst een project op AI Studio › Project.");
            return;
        }

        var (antwoord, fout) = await _project.VraagAsync(pad, vraag.Tekst, vraag.Beelden, vraag.Html, _projectVak.Meld);
        if (antwoord is null)
        {
            var reden = fout ?? "Geen antwoord.";
            _projectVak.Toon("melding", reden);
            _projectVak.Meld("");
            await _projectVak.BewaarAsync(new Beurt("user", weergave));
            await _projectVak.BewaarAsync(new Beurt("melding", reden));
            return;
        }

        var bronnen = antwoord.Bronnen.Count == 0
            ? "geen bestanden als context"
            : "context: " + string.Join(", ", antwoord.Bronnen.Select(b => Path.GetFileName(b.Pad)));
        var extra = bronnen
                    + (antwoord.Rondes > 1 ? $"  ·  {antwoord.Rondes} rondes" : "")
                    + (antwoord.Gecontroleerd ? "  ·  gecontroleerd" : "");
        _projectVak.Toon("assistant", antwoord.Antwoord).Onderschrift(antwoord.Model, antwoord.Tokens, extra);
        _projectVak.Meld("");
        await _projectVak.BewaarAsync(new Beurt("user", weergave, antwoord.ModelVraag == weergave ? null : antwoord.ModelVraag));
        await _projectVak.BewaarAsync(new Beurt("assistant", antwoord.Antwoord, null, antwoord.Model, antwoord.Tokens));
    }

    private void GebruikInProject()
    {
        if (_beeldGesprek.Laatste is not { } laatste)
        {
            _beeldVak.Meld("Er is nog geen antwoord om mee te nemen.");
            return;
        }

        _project.NeemOver(laatste.Vraag, laatste.Antwoord);
        _projectVak.Toon("melding", "Antwoord uit het afbeeldingsgesprek overgenomen: de volgende vraag hier gaat daarvan uit.");
        _beeldVak.Meld("Overgenomen naar het tabblad Project.");
    }
}
