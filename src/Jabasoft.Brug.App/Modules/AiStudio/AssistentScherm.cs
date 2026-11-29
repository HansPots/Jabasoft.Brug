using Jabasoft.Brug.App.Layout;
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
    private readonly Logpaneel _log = new();

    public AssistentScherm()
    {
        _projectVak = new Gespreksvak("project",
            "Stel een vraag over het project: hoe iets werkt, waar iets staat, wat er moet veranderen. De passende bestanden gaan als context mee.",
            () => HuidigProject.Pad);
        _actief = _projectVak;
        _projectVak.Behandel = VraagProjectAsync;
        _projectVak.Gewist += (_, _) => _project.Wis();
        _projectVak.Hersteld += (_, beurten) => _project.Herstel(beurten);
        var voorstel = Bouw.Knop("Codevoorstel", async (_, _) => await _projectVak.VoerUitAsync(MaakVoorstelAsync), "AccentBrushLight");
        ToolTipService.SetToolTip(voorstel, "Laat het codemodel de besproken wijziging uitschrijven, proefbouwen en zo nodig herstellen. Toepassen doe je daarna op AI Studio › Codevoorstel.");
        _projectVak.VoegKnopToe(voorstel);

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
            _log.Toon(_actief.Log);
            _projectVak.Visibility = beeld ? Visibility.Collapsed : Visibility.Visible;
            _beeldVak.Visibility = beeld ? Visibility.Visible : Visibility.Collapsed;
        };

        var gesprek = Bouw.Paneel("Assistent", new Grid
        {
            RowSpacing = 12,
            RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = new GridLength(1, GridUnitType.Star) } },
            Children = { tabs, Rij(_projectNaam, 1), Rij(_vakken, 2) },
        });
        var voorbeeld = Bouw.Paneel("Voorbeeld", _voorbeeld);
        voorbeeld.Visibility = Visibility.Collapsed;
        _voorbeeld.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => voorbeeld.Visibility = _voorbeeld.Visibility);

        // Log: wat er naar en van het model ging bij het open gesprek, als kolom zolang LOG aan staat.
        var log = Bouw.Paneel("Log", _log, "naar en van het model");
        log.Visibility = _projectVak.LogAan ? Visibility.Visible : Visibility.Collapsed;
        _log.Toon(_actief.Log);
        foreach (var vak in new[] { _projectVak, _beeldVak })
        {
            vak.LogGewisseld += (bron, aan) =>
            {
                log.Visibility = aan ? Visibility.Visible : Visibility.Collapsed;
                foreach (var ander in new[] { _projectVak, _beeldVak }.Where(a => a != bron && a.LogAan != aan))
                {
                    ander.ZetLog(aan);
                }
            };
        }

        // Gesprek links, Voorbeeld en Log rechts (alleen als ze iets tonen); breedtes schuifbaar en onthouden.
        Content = new Blokkenraster("aistudio.assistent",
            Blokkenraster.Rest(1, Blokkenraster.Deel(gesprek)),
            Blokkenraster.Kolom(640, Blokkenraster.Deel(voorbeeld)),
            Blokkenraster.Kolom(520, Blokkenraster.Deel(log)));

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

    /// <summary>
    /// De knop Codevoorstel: welke bestanden het antwoord besloeg, bij meer dan één (of een nieuw bestand) eerst
    /// kiezen, dan de voorstellen maken en proefbouwen, en naar het scherm Codevoorstel sturen.
    /// </summary>
    private async Task MaakVoorstelAsync(CancellationToken stop)
    {
        var pad = HuidigProject.Pad;
        if (string.IsNullOrWhiteSpace(pad) || !File.Exists(pad))
        {
            _projectVak.Toon("melding", "Kies eerst een project op AI Studio › Project.");
            return;
        }

        var doelwitten = _project.BepaalDoelwitten(pad);
        if (doelwitten.Count == 0)
        {
            _projectVak.Toon("melding", "Over welk bestand gaat dit? Noem de bestandsnaam in een vraag, dan stel ik daar een codevoorstel voor op.");
            return;
        }

        // Een nieuw bestand aanmaken is altijd een bewuste keuze: dan altijd de lijst, ook bij één kandidaat.
        var gekozen = doelwitten.Count == 1 && !doelwitten[0].IsNieuw ? doelwitten : await KiesBestandenAsync(doelwitten);
        if (gekozen.Count == 0)
        {
            return;
        }

        var klok = System.Diagnostics.Stopwatch.StartNew();
        var (uitslag, tokens, fout) = await _project.MaakVoorstelAsync(pad, gekozen, _projectVak.Meld, stop);
        _projectVak.Meld("");
        if (uitslag is null)
        {
            var reden = $"Geen codevoorstel: {fout}";
            _projectVak.Toon("melding", reden);
            await _projectVak.BewaarAsync(new Beurt("melding", reden));
            return;
        }

        var tekst = $"Codevoorstel klaar: {string.Join(", ", uitslag.Voorstellen.Select(v => v.RelatiefPad))}. {Analyse.Bouwstatus.Tekst(uitslag)}"
                    + (fout is null ? "" : $"\nNiet gelukt: {fout}")
                    + $"\n{Bouw.Getal(tokens)} tokens in {klok.Elapsed.TotalSeconds:0} s. Bekijk en pas toe op AI Studio › Codevoorstel.";
        _projectVak.Toon("melding", tekst);
        await _projectVak.BewaarAsync(new Beurt("melding", tekst));
        App.AppLog.Schrijf("aistudio", $"Codevoorstel: {uitslag.Voorstellen.Count} bestand(en), {uitslag.Type}, {tokens} tokens in {klok.Elapsed.TotalSeconds:0} s");
        Voorstelpost.Stuur(new Voorstelpakket(uitslag, _project, pad));
    }

    /// <summary>Een lijst met vinkjes: bestaande bestanden staan aan, nieuwe bestanden uit (aanmaken kies je zelf).</summary>
    private async Task<List<Bron>> KiesBestandenAsync(IReadOnlyList<Bron> doelwitten)
    {
        var vinkjes = doelwitten.Select(d => new CheckBox
        {
            Content = d.IsNieuw ? $"{d.Pad}  (nieuw bestand)" : d.Pad,
            IsChecked = !d.IsNieuw,
            Tag = d,
        }).ToList();
        var lijst = new StackPanel { Spacing = 4 };
        lijst.Children.Add(Bouw.Melding("Voor welke bestanden wil je een voorstel? Elk bestand is een eigen vraag aan het codemodel."));
        foreach (var vinkje in vinkjes)
        {
            lijst.Children.Add(vinkje);
        }

        var dialoog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Codevoorstel",
            Content = new ScrollViewer { Content = lijst, MaxHeight = 480 },
            PrimaryButtonText = "Maak voorstel",
            CloseButtonText = "Annuleren",
            DefaultButton = ContentDialogButton.Primary,
        };
        return await dialoog.ShowAsync() == ContentDialogResult.Primary
            ? [.. vinkjes.Where(v => v.IsChecked == true).Select(v => (Bron)v.Tag)]
            : [];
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
