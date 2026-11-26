using Jabasoft.Brug.App.Modules.AiStudio.Analyse;
using Jabasoft.Brug.App.Modules.ImageFunn;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>Een codevoorstel op weg van de Assistent naar het scherm Codevoorstel.</summary>
public sealed record Voorstelpakket(Bouwbaarheid Uitslag, Projectgesprek Gesprek, string ProjectPad);

/// <summary>Stuurt een klaar codevoorstel naar AI Studio › Codevoorstel (het venster opent dat scherm, zie MainWindow).</summary>
public static class Voorstelpost
{
    public static event EventHandler<Voorstelpakket>? Klaar;

    public static void Stuur(Voorstelpakket pakket) => Klaar?.Invoke(null, pakket);
}

/// <summary>
/// AI Studio › Codevoorstel: de voorgestelde bestanden links, rechts per bestand het verschil (de rechterkant kun je
/// nog bewerken) met de bouwfouten erin gemarkeerd. Toepassen schrijft pas naar schijf als er een weg terug is: git, of
/// anders een reservekopie naast het bestand; heeft het bestand al wijzigingen die nog niet gecommit zijn, dan vraagt
/// het eerst. Na het schrijven volgt een controlebouw; bouwt het niet, dan gaat alles terug naar wat er stond en kan
/// het codemodel het herstellen. Overgenomen uit het Voorstelpaneel van de oude AI Studio.
/// </summary>
public sealed class CodevoorstelScherm : UserControl
{
    private sealed class Weergave(Codevoorstelbestand bestand)
    {
        public Codevoorstelbestand Bestand { get; set; } = bestand;

        /// <summary>De inhoud zoals hij nu in het vak staat (het voorstel, eventueel met de hand bijgewerkt).</summary>
        public string Inhoud { get; set; } = bestand.NieuweInhoud;

        public bool Toegepast { get; set; }
    }

    private readonly List<Weergave> _bestanden = [];
    private readonly ListView _lijst = new() { SelectionMode = ListViewSelectionMode.Single, Height = 560 };
    private readonly Codevak _code = new() { Height = 560 };
    private readonly TextBlock _codeTitel = Bouw.Kop("Verschil");
    private readonly ListView _foutlijst = new() { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 220 };
    private readonly TextBlock _bouwstatus = Bouw.Melding("");
    private readonly TextBlock _melding = Bouw.Melding("");
    private readonly TextBlock _leeg = Bouw.Melding("Nog geen voorstel. Vraag er een aan op AI Studio › Assistent, tabblad Project, met de knop Codevoorstel.");
    private readonly Button _toepassen;
    private readonly Button _alles;
    private readonly Button _herstel;
    private readonly Button _verwerp;
    private IReadOnlyList<Bouwfout> _fouten = [];
    private string? _laatsteFouten;
    private Projectgesprek? _gesprek;
    private string _projectPad = "";
    private Weergave? _huidig;
    private bool _bezig;

    public CodevoorstelScherm()
    {
        _toepassen = Bouw.Knop("Toepassen", async (_, _) => await ToepassenAsync(_huidig is { } h ? [h] : []));
        _alles = Bouw.Knop("Alles toepassen", async (_, _) => await ToepassenAsync([.. _bestanden.Where(b => !b.Toegepast)]));
        _herstel = Bouw.Knop("Herstellen", async (_, _) => await HerstelAsync(), "AccentBrushLight");
        ToolTipService.SetToolTip(_herstel, "Laat het codemodel de bouwfouten oplossen in de bestanden die nog niet zijn toegepast.");
        _verwerp = Bouw.Knop("Verwerpen", async (_, _) => await VerwerpAsync(), "TextMutedBrush");
        _herstel.Visibility = Visibility.Collapsed;

        _lijst.SelectionChanged += (_, _) => Kies();
        _foutlijst.SelectionChanged += (_, _) =>
        {
            if ((_foutlijst.SelectedItem as FrameworkElement)?.Tag is Bouwfout { Regel: > 0 } fout)
            {
                if (_bestanden.FirstOrDefault(b => Proefbouw.Over(fout, b.Bestand.VolledigPad)) is { } doel && doel != _huidig)
                {
                    _lijst.SelectedIndex = _bestanden.IndexOf(doel);
                }

                _code.GaNaarRegel(fout.Regel);
            }
        };
        _code.TekstGewijzigd += (_, _) =>
        {
            if (_huidig is { Toegepast: false } h)
            {
                h.Inhoud = _code.Tekst;
            }
        };

        var raster = new Grid { ColumnSpacing = 24 };
        raster.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(420) });
        raster.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var bestanden = Bouw.Paneel("Bestanden", new Grid { Children = { _lijst, _leeg } });
        var verschil = Bouw.Paneel("Verschil", new StackPanel
        {
            Spacing = 8,
            Children = { _codeTitel, Bouw.Melding("Links wat er nu staat, rechts het voorstel. De rechterkant kun je nog aanpassen voor je toepast."), _code, _foutlijst },
        });
        Grid.SetColumn(verschil, 1);
        raster.Children.Add(bestanden);
        raster.Children.Add(verschil);

        Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel
            {
                Margin = new Thickness(32, 24, 32, 32),
                Spacing = 24,
                Children =
                {
                    Bouw.Paneel("Codevoorstel", new StackPanel
                    {
                        Spacing = 10,
                        Children = { Onderdelen.Knoppen(_toepassen, _alles, _herstel, _verwerp), _bouwstatus, _melding },
                    }),
                    raster,
                },
            },
        };
        Werk();
    }

    /// <summary>Een nieuw voorstel uit de Assistent: vervangt wat er stond (wat al toegepast is, blijft op schijf).</summary>
    public void Ontvang(Voorstelpakket pakket)
    {
        if (_bezig)
        {
            return;
        }

        _gesprek = pakket.Gesprek;
        _projectPad = pakket.ProjectPad;
        _bestanden.Clear();
        _bestanden.AddRange(pakket.Uitslag.Voorstellen.Select(v => new Weergave(v)));
        _melding.Text = "";
        ZetBouwstatus(pakket.Uitslag);
        VulLijst(0);
    }

    private void VulLijst(int keuze)
    {
        _lijst.Items.Clear();
        foreach (var weergave in _bestanden)
        {
            _lijst.Items.Add(Regel(weergave));
        }

        _leeg.Visibility = _bestanden.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _lijst.SelectedIndex = _bestanden.Count == 0 ? -1 : Math.Clamp(keuze, 0, _bestanden.Count - 1);
        if (_bestanden.Count == 0)
        {
            _huidig = null;
            _code.Wis();
            _codeTitel.Text = "Verschil";
        }

        Werk();
    }

    /// <summary>Een regel: pil met de stand (nieuw, gewijzigd, toegepast, aantal fouten) en het pad.</summary>
    private Grid Regel(Weergave weergave)
    {
        var aantalFouten = _fouten.Count(f => Proefbouw.Over(f, weergave.Bestand.VolledigPad));
        var (tekst, kleur) = weergave.Toegepast ? ("toegepast", "AccentBrushDark")
            : aantalFouten > 0 ? ($"{aantalFouten} fout(en)", "TextMutedBrush")
            : weergave.Bestand.IsNieuw ? ("nieuw", "AccentBrushLight")
            : ("gewijzigd", "AccentBrush");
        var rij = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 4, 0, 4) };
        rij.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
        rij.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var pad = Bouw.Tekst(weergave.Bestand.RelatiefPad);
        pad.VerticalAlignment = VerticalAlignment.Center;
        ToolTipService.SetToolTip(pad, weergave.Bestand.VolledigPad);
        Grid.SetColumn(pad, 1);
        rij.Children.Add(Bouw.Pil(tekst, kleur));
        rij.Children.Add(pad);
        return rij;
    }

    private void Kies()
    {
        if (_lijst.SelectedIndex < 0 || _lijst.SelectedIndex >= _bestanden.Count)
        {
            return;
        }

        _huidig = _bestanden[_lijst.SelectedIndex];
        var b = _huidig.Bestand;
        _codeTitel.Text = b.RelatiefPad + (b.IsNieuw ? " (nieuw bestand)" : "") + (_huidig.Toegepast ? " (toegepast)" : "");
        _code.AlleenLezen = _huidig.Toegepast;
        _code.ToonDiff(b.OudeInhoud, _huidig.Inhoud, b.VolledigPad);
        _code.ZetFouten([.. _fouten.Where(f => Proefbouw.Over(f, b.VolledigPad)).Select(f => (f.Regel, f.Kolom, $"{f.Code}: {f.Melding}"))]);
        Werk();
    }

    private void ZetBouwstatus(Bouwbaarheid? uitslag)
    {
        _bouwstatus.Text = uitslag is null ? "" : Bouwstatus.Tekst(uitslag);
        ZetFouten(uitslag is { Type: BouwUitslagType.Mislukt } ? uitslag.Fouten : null);
    }

    /// <summary>De bouwfouten die nog openstaan (null = geen): in de lijst onder het verschil en als markering in het vak.</summary>
    private void ZetFouten(string? uitvoer)
    {
        _laatsteFouten = uitvoer;
        _fouten = uitvoer is null ? [] : Proefbouw.Fouten(uitvoer);
        _foutlijst.Items.Clear();
        foreach (var fout in _fouten)
        {
            var regel = Bouw.Tekst(fout.Pad.Length == 0 ? fout.Melding : $"{Path.GetFileName(fout.Pad)} ({fout.Regel},{fout.Kolom}): {fout.Code} {fout.Melding}", omloop: true);
            _foutlijst.Items.Add(new Border { Tag = fout, Padding = new Thickness(0, 2, 0, 2), Child = regel });
        }

        _foutlijst.Visibility = _fouten.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Werk()
    {
        var open = _bestanden.Any(b => !b.Toegepast);
        _toepassen.IsEnabled = !_bezig && _huidig is { Toegepast: false };
        _alles.IsEnabled = !_bezig && open;
        _verwerp.IsEnabled = !_bezig && _bestanden.Count > 0;
        _herstel.Visibility = _laatsteFouten is not null && open && _gesprek is not null ? Visibility.Visible : Visibility.Collapsed;
        _herstel.IsEnabled = !_bezig;
        _lijst.IsEnabled = !_bezig;
    }

    private void Bezig(bool bezig, string melding = "")
    {
        _bezig = bezig;
        if (melding.Length > 0)
        {
            _melding.Text = melding;
        }

        Werk();
    }

    private static string Normaliseer(string tekst) => tekst.Replace("\r\n", "\n").TrimEnd();

    /// <summary>
    /// Schrijft de bestanden en bouwt ter controle. Eerst het vangnet: git, of een reservekopie; heeft een bestand al
    /// niet-gecommitte wijzigingen of lukt de kopie niet, dan eerst vragen. Bouwt het daarna niet, dan gaat alles terug.
    /// </summary>
    private async Task ToepassenAsync(List<Weergave> kandidaten)
    {
        if (_bezig || kandidaten.Count == 0)
        {
            return;
        }

        var teDoen = kandidaten.Where(w => Normaliseer(w.Inhoud) != Normaliseer(w.Bestand.OudeInhoud)).ToList();
        if (teDoen.Count == 0)
        {
            _melding.Text = "Het voorstel is gelijk aan wat er nu staat: er valt niets toe te passen.";
            return;
        }

        if (teDoen.FirstOrDefault(w => w.Bestand.IsNieuw && File.Exists(w.Bestand.VolledigPad)) is { } bestaat)
        {
            _melding.Text = $"{bestaat.Bestand.RelatiefPad} bestaat inmiddels: toepassen zou het overschrijven. Kijk het zelf na.";
            return;
        }

        var waarschuwingen = new List<string>();
        var kopieen = new List<string>();
        foreach (var weergave in teDoen.Where(w => !w.Bestand.IsNieuw))
        {
            var vangnet = Schrijfvangnet.VoorToepassen(weergave.Bestand.VolledigPad);
            if (vangnet.IsGitRepo && vangnet.GitWaarschuwing is not null)
            {
                waarschuwingen.Add($"{weergave.Bestand.RelatiefPad} heeft al wijzigingen die nog niet gecommit zijn ({vangnet.GitWaarschuwing}).");
            }
            else if (!vangnet.IsGitRepo && vangnet.BackupPad is null)
            {
                waarschuwingen.Add($"{weergave.Bestand.RelatiefPad}: er kon geen reservekopie gemaakt worden.");
            }
            else if (vangnet.BackupPad is not null)
            {
                kopieen.Add(Path.GetFileName(vangnet.BackupPad));
            }
        }

        if (waarschuwingen.Count > 0 && !await Onderdelen.BevestigAsync(XamlRoot, "Toch toepassen?",
                string.Join("\n", waarschuwingen) + "\n\nToepassen overschrijft dit zonder aparte weg terug.", "Toch toepassen"))
        {
            return;
        }

        var namen = string.Join(", ", teDoen.Select(w => w.Bestand.RelatiefPad));
        App.AppLog.Schrijf("aistudio", $"Codevoorstel: toepassen ({namen})");
        var geschreven = new List<Weergave>();
        foreach (var weergave in teDoen)
        {
            try
            {
                if (weergave.Bestand.IsNieuw && Path.GetDirectoryName(weergave.Bestand.VolledigPad) is { Length: > 0 } map)
                {
                    Directory.CreateDirectory(map);
                }

                await File.WriteAllTextAsync(weergave.Bestand.VolledigPad, weergave.Inhoud);
                geschreven.Add(weergave);
            }
            catch (Exception fout) when (fout is IOException or UnauthorizedAccessException)
            {
                TerugDraaien(geschreven);
                _melding.Text = $"{weergave.Bestand.RelatiefPad} kon niet geschreven worden ({fout.Message}). Alles is teruggezet.";
                App.AppLog.Schrijf("aistudio", $"Codevoorstel: schrijven mislukt - {fout.Message}, teruggezet");
                return;
            }
        }

        Bezig(true, "Toegepast, bezig met bouwen ter controle…");
        BouwUitslag uitslag;
        try
        {
            uitslag = await Bouwcontrole.BouwAsync(_projectPad);
        }
        finally
        {
            Bezig(false);
        }

        App.AppLog.Schrijf("aistudio", $"Codevoorstel: controlebouw {uitslag.Type}" + (uitslag.Type == BouwUitslagType.Mislukt ? ", teruggezet" : ""));
        if (uitslag.Type == BouwUitslagType.Mislukt)
        {
            TerugDraaien(geschreven);
            _melding.Text = "Bouwen mislukte na toepassen: alles is teruggezet naar wat er stond. Met Herstellen lost het codemodel de fouten op.";
            ZetFouten(uitslag.Uitvoer);
            VulLijst(_lijst.SelectedIndex);
            return;
        }

        foreach (var weergave in geschreven)
        {
            weergave.Toegepast = true;
        }

        _melding.Text = (uitslag.Type switch
        {
            BouwUitslagType.Geslaagd => $"Toegepast: {namen}. Bouwen geslaagd.",
            BouwUitslagType.Timeout => $"Toegepast: {namen}. De controlebouw duurde te lang, kijk het zelf even na.",
            _ => $"Toegepast: {namen}. Er was geen project om ter controle te bouwen.",
        }) + (kopieen.Count > 0 ? $" Reservekopie: {string.Join(", ", kopieen)}." : "");
        ZetFouten(null);
        var volgende = _bestanden.FindIndex(b => !b.Toegepast);
        VulLijst(volgende >= 0 ? volgende : _lijst.SelectedIndex);
    }

    private static void TerugDraaien(IEnumerable<Weergave> geschreven)
    {
        foreach (var weergave in geschreven)
        {
            try
            {
                if (weergave.Bestand.IsNieuw)
                {
                    File.Delete(weergave.Bestand.VolledigPad);
                }
                else
                {
                    File.WriteAllText(weergave.Bestand.VolledigPad, weergave.Bestand.OudeInhoud);
                }
            }
            catch (Exception fout) when (fout is IOException or UnauthorizedAccessException)
            {
                App.AppLog.Schrijf("aistudio", $"Codevoorstel {weergave.Bestand.RelatiefPad}: terugzetten mislukt - {fout.Message}");
            }
        }
    }

    /// <summary>Het codemodel lost de bouwfouten op in wat nog niet is toegepast, en proefbouwt opnieuw.</summary>
    private async Task HerstelAsync()
    {
        if (_bezig || _gesprek is null || _laatsteFouten is null)
        {
            return;
        }

        var open = _bestanden.Where(b => !b.Toegepast).ToList();
        if (open.Count == 0)
        {
            return;
        }

        Bezig(true, "Bezig met herstellen door het codemodel…");
        try
        {
            var (uitslag, tokens) = await _gesprek.MaakBouwbaarAsync(_projectPad,
                [.. open.Select(b => b.Bestand with { NieuweInhoud = b.Inhoud })], _laatsteFouten,
                tekst => DispatcherQueue.TryEnqueue(() => _melding.Text = tekst));
            foreach (var hersteld in uitslag.Voorstellen)
            {
                if (open.FirstOrDefault(b => string.Equals(b.Bestand.VolledigPad, hersteld.VolledigPad, StringComparison.OrdinalIgnoreCase)) is { } weergave)
                {
                    weergave.Inhoud = hersteld.NieuweInhoud;
                }
            }

            ZetBouwstatus(uitslag);
            _melding.Text = $"Herstel klaar ({tokens} tokens).";
        }
        finally
        {
            Bezig(false);
        }

        VulLijst(_lijst.SelectedIndex);
    }

    private async Task VerwerpAsync()
    {
        if (_bezig || _bestanden.Count == 0)
        {
            return;
        }

        if (_bestanden.Any(b => !b.Toegepast)
            && !await Onderdelen.BevestigAsync(XamlRoot, "Voorstel verwerpen?", "Wat nog niet is toegepast, gaat weg. Toegepaste bestanden blijven zoals ze zijn.", "Verwerpen"))
        {
            return;
        }

        _bestanden.Clear();
        _gesprek = null;
        _bouwstatus.Text = _melding.Text = "";
        ZetFouten(null);
        VulLijst(0);
    }
}
