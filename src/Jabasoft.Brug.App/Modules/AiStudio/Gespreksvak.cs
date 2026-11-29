using Jabasoft.Brug.App.Modules.ImageFunn;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.System;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>Wat er gevraagd wordt: de tekst, de afbeeldingen (PNG in base64), een HTML-bijlage, en een knop om te stoppen.</summary>
public sealed record Vraagstuk(string Tekst, IReadOnlyList<string> Beelden, string? Html, CancellationToken Stop);

/// <summary>
/// Het gedeelde gespreksvak van AI Studio (Assistent › Project, Assistent › Afbeelding, Chat): bovenin de bewaarde
/// gesprekken, daaronder de beurten, onderin de vraagbalk met bijlagen. Wat er met een vraag gebeurt bepaalt het scherm
/// zelf (<see cref="Behandel"/>); het vak tekent, bewaart en haalt terug. Enter stelt de vraag, Shift+Enter is een
/// nieuwe regel; een afbeelding kan via de knop, plakken (Ctrl+V) of slepen.
/// </summary>
public sealed class Gespreksvak : UserControl
{
    private const int MaxBeelden = 4;

    private readonly string _soort;
    private readonly Func<string?> _project;
    private readonly ComboBox _gesprekken = new() { Header = "Gesprek", MinWidth = 420, MaxWidth = 640 };
    private readonly Button _nieuw;
    private readonly Button _verwijder;
    private readonly StackPanel _beurten = new() { Spacing = 12 };
    private readonly ScrollViewer _rol;
    private readonly TextBlock _leeg;
    private readonly TextBox _vraag = new()
    {
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        MinHeight = 64,
        MaxHeight = 220,
        PlaceholderText = "Stel een vraag. Enter verstuurt, Shift+Enter is een nieuwe regel.",
    };
    private readonly Button _stel;
    private readonly Button _stop;
    private readonly Button _beeldKnop;
    private readonly StackPanel _bijlagen = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly StackPanel _extra = new() { Orientation = Orientation.Horizontal, Spacing = 12 };
    private readonly TextBlock _stand = Bouw.Melding("");
    private readonly List<Beeldbijlage> _beelden = [];
    private string? _html;
    private int? _gesprekId;
    private bool _bezig;
    private bool _vullen;
    private CancellationTokenSource? _stopper;

    /// <summary>Voorkeur: staat het logpaneel aan ("ja"/"nee"), voor alle gesprekken samen.</summary>
    public const string VoorkeurLog = "AiStudio.LogAan";

    private readonly Microsoft.UI.Xaml.Controls.Primitives.ToggleButton _logKnop = new() { Content = "LOG" };

    public Gespreksvak(string soort, string uitleg, Func<string?> project)
    {
        _soort = soort;
        _project = project;
        _leeg = Bouw.Melding(uitleg);

        _nieuw = Bouw.Knop("Nieuw gesprek", (_, _) => Nieuw());
        _verwijder = Bouw.Knop("Verwijderen", async (_, _) => await VerwijderAsync(), "TextMutedBrush");
        _verwijder.IsEnabled = false;
        _nieuw.VerticalAlignment = _verwijder.VerticalAlignment = VerticalAlignment.Bottom;
        _gesprekken.SelectionChanged += async (_, _) => await GekozenAsync();

        _stel = Bouw.Knop("Vraag", async (_, _) => await StelAsync());
        _stop = Bouw.Knop("Stop", (_, _) => _stopper?.Cancel(), "TextMutedBrush");
        _stop.Visibility = Visibility.Collapsed;
        _beeldKnop = Bouw.Knop("Afbeelding…", async (_, _) =>
        {
            if (await Onderdelen.KiesBeeldAsync() is { } pad)
            {
                await VoegBeeldToeAsync(await Beeldbijlage.UitBestandAsync(pad));
            }
        }, "TextMutedBrush");

        _vraag.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key != VirtualKey.Enter)
            {
                return;
            }

            var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (!shift)
            {
                e.Handled = true;
                await StelAsync();
            }
        };
        _vraag.Paste += async (_, e) =>
        {
            var inhoud = Clipboard.GetContent();
            if (inhoud.Contains(StandardDataFormats.Bitmap))
            {
                e.Handled = true;
                var bron = await inhoud.GetBitmapAsync();
                using var stroom = await bron.OpenReadAsync();
                await VoegBeeldToeAsync(await Beeldbijlage.UitStroomAsync(stroom));
            }
        };

        AllowDrop = true;
        DragOver += (_, e) =>
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
            }
        };
        Drop += async (_, e) =>
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                return;
            }

            foreach (var bestand in (await e.DataView.GetStorageItemsAsync()).OfType<StorageFile>()
                         .Where(f => Beeldbijlage.Extensies.Contains(Path.GetExtension(f.Path), StringComparer.OrdinalIgnoreCase)))
            {
                await VoegBeeldToeAsync(await Beeldbijlage.UitBestandAsync(bestand.Path));
            }
        };

        // LOG: toon wat er naar en van het model gaat (het scherm zet het logpaneel ernaast). Staat bij Nieuw en
        // Verwijderen, niet bij de knoppen onderaan: die gaan uit zolang er een vraag loopt, en juist dan wil je kijken.
        _logKnop.IsChecked = Layout.Voorkeuren.Lees(VoorkeurLog, "nee") == "ja";
        _logKnop.VerticalAlignment = VerticalAlignment.Bottom;
        ToolTipService.SetToolTip(_logKnop, "Toon wat er naar het model gaat en wat er terugkomt, ook de tussenstappen.");
        _logKnop.Click += (_, _) => ZetLog(_logKnop.IsChecked == true);
        var kop = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _gesprekken, _nieuw, _verwijder, _logKnop } };

        _rol = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel { Spacing = 12, Children = { _leeg, _beurten } },
        };

        var balk = new Grid { ColumnSpacing = 12 };
        balk.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        balk.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var knoppen = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Bottom, Children = { _stel, _stop } };
        Grid.SetColumn(knoppen, 1);
        balk.Children.Add(_vraag);
        balk.Children.Add(knoppen);

        var onder = new StackPanel
        {
            Spacing = 8,
            Children = { new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _beeldKnop, _extra, _bijlagen } }, balk, _stand },
        };

        var raster = new Grid { RowSpacing = 16 };
        raster.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        raster.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        raster.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(_rol, 1);
        Grid.SetRow(onder, 2);
        raster.Children.Add(kop);
        raster.Children.Add(_rol);
        raster.Children.Add(onder);
        Content = raster;

        Loaded += (_, _) => _vraag.Focus(FocusState.Programmatic);
        _ = HerlaadAsync();
    }

    /// <summary>Wat er bij dit gesprek naar en van het model ging (zie <see cref="Modellog"/>).</summary>
    public Diensten.Modellog Log { get; } = new();

    /// <summary>Staat LOG aan.</summary>
    public bool LogAan => _logKnop.IsChecked == true;

    /// <summary>LOG is aan- of uitgezet (in dit vak, of via <see cref="ZetLog"/> vanaf een ander).</summary>
    public event EventHandler<bool>? LogGewisseld;

    /// <summary>LOG aan of uit, bewaard voor de volgende keer.</summary>
    public void ZetLog(bool aan)
    {
        _logKnop.IsChecked = aan;
        Layout.Voorkeuren.Bewaar(VoorkeurLog, aan ? "ja" : "nee");
        LogGewisseld?.Invoke(this, aan);
    }

    /// <summary>Wat er met een vraag moet gebeuren; het vak heeft de vraag dan al leeggemaakt en staat op bezig.</summary>
    public Func<Vraagstuk, Task>? Behandel { get; set; }

    /// <summary>Een bewaard gesprek is teruggehaald: de beurten waar het model van moet weten (vraag-antwoordparen).</summary>
    public event EventHandler<IReadOnlyList<Beurt>>? Hersteld;

    /// <summary>Er begint een nieuw, leeg gesprek.</summary>
    public event EventHandler? Gewist;

    /// <summary>Er is op Voorbeeld geklikt bij een antwoord met HTML: die HTML en de laatst bijgevoegde afbeeldingen.</summary>
    public event EventHandler<(string Html, IReadOnlyList<string> Beelden)>? VoorbeeldGevraagd;

    /// <summary>De afbeeldingen die bij de laatste vraag zaten (voor naast het voorbeeld).</summary>
    public IReadOnlyList<string> LaatsteBeelden { get; private set; } = [];

    /// <summary>Is er een gesprek met minstens één antwoord.</summary>
    public bool HeeftAntwoord => _beurten.Children.OfType<Beurtblok>().Any(b => b.Rol == "assistant");

    /// <summary>Een knop naast "Afbeelding…" (bijvoorbeeld "Gebruik in project").</summary>
    public void VoegKnopToe(UIElement knop) => _extra.Children.Add(knop);

    /// <summary>Zet een beurt op het scherm (nog niet bewaard); het blok kan daarna nog groeien (streamen).</summary>
    public Beurtblok Toon(string rol, string tekst)
    {
        _leeg.Visibility = Visibility.Collapsed;
        var blok = new Beurtblok(rol, tekst);
        blok.VoorbeeldGevraagd += (_, html) => VoorbeeldGevraagd?.Invoke(this, (html, LaatsteBeelden));
        _beurten.Children.Add(blok);
        NaarBeneden();
        return blok;
    }

    /// <summary>Een getoonde beurt weer weg (een half gestreamd antwoord dat toch mislukte).</summary>
    public void HaalWeg(Beurtblok blok)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => HaalWeg(blok));
            return;
        }

        _beurten.Children.Remove(blok);
    }

    /// <summary>Bewaart een beurt bij het huidige gesprek (het eerste keer wordt het gesprek gemaakt).</summary>
    public async Task BewaarAsync(Beurt beurt)
    {
        var nieuw = _gesprekId is null;
        _gesprekId = await Gesprekopslag.VoegToeAsync(_gesprekId, _soort, _project(), beurt);
        if (nieuw && _gesprekId is not null)
        {
            await HerlaadAsync();
        }
    }

    /// <summary>De statusregel onder de vraagbalk; mag van elke draad komen.</summary>
    public void Meld(string tekst)
    {
        if (DispatcherQueue.HasThreadAccess)
        {
            _stand.Text = tekst;
        }
        else
        {
            DispatcherQueue.TryEnqueue(() => _stand.Text = tekst);
        }
    }

    /// <summary>HTML uit een voorbeeld meesturen met de volgende vraag.</summary>
    public void VoegHtmlToe(string html)
    {
        _html = html;
        TekenBijlagen();
        _vraag.Focus(FocusState.Programmatic);
    }

    /// <summary>De lijst met bewaarde gesprekken opnieuw lezen (bijvoorbeeld na een ander project).</summary>
    public async Task HerlaadAsync()
    {
        var lijst = await Gesprekopslag.LijstAsync(_soort, _project());
        _vullen = true;
        _gesprekken.Items.Clear();
        _gesprekken.Items.Add(new ComboBoxItem { Content = "Nieuw gesprek", Tag = 0 });
        foreach (var gesprek in lijst)
        {
            _gesprekken.Items.Add(new ComboBoxItem
            {
                Content = $"{gesprek.Bijgewerkt.ToLocalTime():d MMM HH:mm}  ·  {Onderdelen.Kort(gesprek.Titel, 70)}",
                Tag = gesprek.Id,
            });
        }

        _gesprekken.SelectedItem = _gesprekken.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == (_gesprekId ?? 0))
                                   ?? _gesprekken.Items[0];
        _verwijder.IsEnabled = _gesprekId is not null;
        _vullen = false;
    }

    /// <summary>Een leeg gesprek, ook voor het model.</summary>
    public void Nieuw()
    {
        if (_bezig)
        {
            return;
        }

        _gesprekId = null;
        _beurten.Children.Clear();
        _leeg.Visibility = Visibility.Visible;
        _stand.Text = "";
        LaatsteBeelden = [];
        Gewist?.Invoke(this, EventArgs.Empty);
        _vullen = true;
        _gesprekken.SelectedIndex = 0;
        _vullen = false;
        _verwijder.IsEnabled = false;
        _vraag.Focus(FocusState.Programmatic);
    }

    private async Task GekozenAsync()
    {
        if (_vullen || _bezig || (_gesprekken.SelectedItem as ComboBoxItem)?.Tag is not int id)
        {
            return;
        }

        if (id == 0)
        {
            Nieuw();
            return;
        }

        if (id == _gesprekId)
        {
            return;
        }

        _beurten.Children.Clear();
        _leeg.Visibility = Visibility.Collapsed;
        _stand.Text = "Ophalen…";
        var beurten = await Gesprekopslag.BeurtenAsync(id);
        _gesprekId = id;
        _verwijder.IsEnabled = true;
        LaatsteBeelden = [];
        foreach (var beurt in beurten)
        {
            Toon(beurt.Rol, beurt.Tekst).Onderschrift(beurt.Model, beurt.Tokens);
        }

        _leeg.Visibility = beurten.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _stand.Text = $"{beurten.Count(b => b.Rol == "assistant")} antwoorden teruggehaald. Afbeeldingen en meegestuurde bestanden worden niet bewaard.";
        Hersteld?.Invoke(this, Paren(beurten));
    }

    /// <summary>Alleen vragen met een antwoord erna: een vraag die op een melding uitliep wist het model ook niet.</summary>
    private static List<Beurt> Paren(List<Beurt> beurten)
    {
        var paren = new List<Beurt>();
        for (var i = 0; i < beurten.Count; i++)
        {
            if (beurten[i].Rol == "user" && i + 1 < beurten.Count && beurten[i + 1].Rol == "assistant")
            {
                paren.Add(beurten[i]);
                paren.Add(beurten[i + 1]);
                i++;
            }
        }

        return paren;
    }

    private async Task VerwijderAsync()
    {
        if (_gesprekId is not { } id || _bezig)
        {
            return;
        }

        var titel = (_gesprekken.SelectedItem as ComboBoxItem)?.Content as string ?? "dit gesprek";
        if (!await Onderdelen.BevestigAsync(XamlRoot, "Gesprek verwijderen?", $"{titel}\n\nHet gesprek en al zijn beurten gaan definitief weg."))
        {
            return;
        }

        await Gesprekopslag.VerwijderAsync(id);
        Nieuw();
        await HerlaadAsync();
    }

    private async Task StelAsync()
    {
        var tekst = _vraag.Text.Trim();
        if (_bezig || Behandel is null || (tekst.Length == 0 && _beelden.Count == 0))
        {
            return;
        }

        if (tekst.Length == 0)
        {
            tekst = "Wat zie je op deze afbeelding?";
        }

        var beelden = _beelden.Select(b => b.Base64).ToList();
        var html = _html;
        if (beelden.Count > 0)
        {
            LaatsteBeelden = beelden;
        }

        _vraag.Text = "";
        _beelden.Clear();
        _html = null;
        TekenBijlagen();

        var behandel = Behandel!;
        await VoerUitAsync(stop => behandel(new Vraagstuk(tekst, beelden, html, stop)));
    }

    /// <summary>Iets dat even duurt (een vraag, een codevoorstel): het vak staat zolang op bezig, met de knop Stop.</summary>
    public async Task VoerUitAsync(Func<CancellationToken, Task> werk)
    {
        if (_bezig)
        {
            return;
        }

        _bezig = true;
        _stopper = new CancellationTokenSource();
        _stel.IsEnabled = _nieuw.IsEnabled = _verwijder.IsEnabled = _gesprekken.IsEnabled = false;
        foreach (var knop in _extra.Children.OfType<Control>())
        {
            knop.IsEnabled = false;
        }

        _stop.Visibility = Visibility.Visible;
        try
        {
            // Alles wat hierbinnen aan een model gevraagd wordt, ook tussenstappen, komt in het log van dit gesprek.
            using var _ = Diensten.Modellog.Volg(Log);
            await werk(_stopper.Token);
        }
        catch (OperationCanceledException)
        {
            Toon("melding", "Gestopt.");
        }
        catch (Exception fout)
        {
            // Een fout in de afhandeling hoort niet de app plat te leggen: als melding in het gesprek.
            App.AppLog.Schrijf("aistudio", $"Vraag afhandelen mislukt: {fout}");
            Toon("melding", $"Er ging iets mis: {fout.Message}");
        }
        finally
        {
            _bezig = false;
            _stopper.Dispose();
            _stopper = null;
            _stel.IsEnabled = _nieuw.IsEnabled = _gesprekken.IsEnabled = true;
            foreach (var knop in _extra.Children.OfType<Control>())
            {
                knop.IsEnabled = true;
            }

            _verwijder.IsEnabled = _gesprekId is not null;
            _stop.Visibility = Visibility.Collapsed;
            _vraag.Focus(FocusState.Programmatic);
        }
    }

    private async Task VoegBeeldToeAsync(Beeldbijlage? beeld)
    {
        if (beeld is null)
        {
            _stand.Text = "Die afbeelding kon niet gelezen worden (png, jpg, bmp, gif of webp).";
            return;
        }

        if (_beelden.Count >= MaxBeelden)
        {
            _stand.Text = $"Hoogstens {MaxBeelden} afbeeldingen per vraag.";
            return;
        }

        _beelden.Add(beeld);
        TekenBijlagen();
        await Task.CompletedTask;
    }

    private void TekenBijlagen()
    {
        _bijlagen.Children.Clear();
        foreach (var beeld in _beelden.ToList())
        {
            var weg = new Button { Content = "✕", Padding = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Top };
            weg.Click += (_, _) =>
            {
                _beelden.Remove(beeld);
                TekenBijlagen();
            };
            _bijlagen.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                Children = { new Image { Source = beeld.Miniatuur, Height = 48 }, weg },
            });
        }

        if (_html is not null)
        {
            var weg = new Button { Content = "✕", Padding = new Thickness(6, 0, 6, 0) };
            weg.Click += (_, _) =>
            {
                _html = null;
                TekenBijlagen();
            };
            _bijlagen.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                Children = { Bouw.Pil("HTML bijgevoegd", "AccentBrushLight"), weg },
            });
        }
    }

    private void NaarBeneden() => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
        () => _rol.ChangeView(null, _rol.ScrollableHeight, null, true));

    /// <summary>Scrolt mee terwijl een antwoord binnenkomt.</summary>
    internal void Volg() => NaarBeneden();
}

/// <summary>
/// Eén beurt in het gespreksvak: wie, de tekst (selecteerbaar), eronder model en tokens, en de knoppen Kopiëren en
/// (als er HTML in het antwoord staat) Voorbeeld.
/// </summary>
public sealed class Beurtblok : UserControl
{
    private readonly TextBlock _tekst;
    private readonly TextBlock _onder = Bouw.Melding("");
    private readonly Button _voorbeeld;

    public Beurtblok(string rol, string tekst)
    {
        Rol = rol;
        _tekst = new TextBlock
        {
            Text = tekst,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Style = Bouw.Stijl("WaardeStijl"),
        };
        _tekst.TextWrapping = TextWrapping.Wrap;
        _tekst.TextTrimming = TextTrimming.None;

        var kopieer = Bouw.Knop("Kopiëren", (_, _) =>
        {
            var pakket = new DataPackage();
            pakket.SetText(_tekst.Text);
            Clipboard.SetContent(pakket);
        }, "TextMutedBrush");
        _voorbeeld = Bouw.Knop("Voorbeeld", (_, _) =>
        {
            if (Voorbeeldpaneel.HaalHtml(_tekst.Text) is { } html)
            {
                VoorbeeldGevraagd?.Invoke(this, html);
            }
        });
        _onder.Visibility = Visibility.Collapsed;

        var (wie, kleur) = rol switch
        {
            "user" => ("JIJ", "AccentBrush"),
            "assistant" => ("AI", "AccentBrushLight"),
            _ => ("MELDING", "TextMutedBrush"),
        };
        var knoppen = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (rol == "assistant")
        {
            knoppen.Children.Add(kopieer);
            knoppen.Children.Add(_voorbeeld);
        }

        _voorbeeld.Visibility = Visibility.Collapsed;

        Content = new Border
        {
            BorderBrush = Bouw.Kleur(kleur),
            BorderThickness = new Thickness(4, 0, 0, 0),
            Padding = new Thickness(14, 6, 6, 6),
            Child = new StackPanel
            {
                Spacing = 6,
                Children = { Bouw.Pil(wie, kleur), _tekst, _onder, knoppen },
            },
        };
        Werk();
    }

    public string Rol { get; }

    public string Tekst => _tekst.Text;

    /// <summary>Er is op Voorbeeld geklikt: de HTML uit dit antwoord.</summary>
    public event EventHandler<string>? VoorbeeldGevraagd;

    /// <summary>De tekst vervangen (tijdens het streamen telkens de tekst tot nu toe); mag van elke draad komen.</summary>
    public void Zet(string tekst)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => Zet(tekst));
            return;
        }

        _tekst.Text = tekst;
        Werk();
        (FindParent<Gespreksvak>())?.Volg();
    }

    /// <summary>Model en tokens onder het antwoord, plus eventueel een extra regel (bronnen, rondes).</summary>
    public void Onderschrift(string? model, long? tokens, string? extra = null)
    {
        var delen = new List<string>();
        if (!string.IsNullOrWhiteSpace(model))
        {
            delen.Add(model);
        }

        if (tokens is > 0)
        {
            delen.Add($"{Bouw.Getal(tokens.Value)} tokens");
        }

        if (!string.IsNullOrWhiteSpace(extra))
        {
            delen.Add(extra);
        }

        _onder.Text = string.Join("  ·  ", delen);
        _onder.Visibility = delen.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Werk() => _voorbeeld.Visibility = Rol == "assistant" && Voorbeeldpaneel.HaalHtml(_tekst.Text) is not null
        ? Visibility.Visible
        : Visibility.Collapsed;

    private T? FindParent<T>() where T : class
    {
        var element = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(this);
        while (element is not null and not T)
        {
            element = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element);
        }

        return element as T;
    }
}
