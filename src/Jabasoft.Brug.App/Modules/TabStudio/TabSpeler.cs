using System.Globalization;
using System.Text.Json;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.Web.WebView2.Core;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace Jabasoft.Brug.App.Modules.TabStudio;

/// <summary>
/// De tabspeler van TabStudio: de tab in AlphaTab (echte notatie, bends, een cursor die meeloopt), de originele
/// video ernaast, en onderin afspelen, tijdsbalk en welke sporen meeklinken. Klik op een noot voor een andere
/// snaar/fret, een tweede noot erbij of de noot weg; dat gaat via de <see cref="ITabbron"/> naar de service.
///
/// Het geluid zijn zeven bestanden tegelijk (origineel + zes sporen uit Demucs), elk met een eigen MediaPlayer op
/// dezelfde positie; een spoor aan of uit is zijn volume 1 of 0. AlphaTab maakt zelf geen geluid: hij krijgt de tijd
/// van het origineel (tab.html, PlayerMode.EnabledExternalMedia). Overgenomen uit de oude TabStudio-app
/// (TabSpeler + AlphaTabViewer).
/// </summary>
public sealed class TabSpeler : UserControl
{
    private static readonly (string Sleutel, string Naam, bool Aan)[] Sporen =
    [
        ("origineel", "Origineel", true), ("guitar", "Gitaar", false), ("drums", "Drums", false), ("bass", "Bas", false),
        ("piano", "Piano", false), ("vocals", "Zang", false), ("other", "Overig", false),
    ];

    private readonly WebView2 _web = new();
    private readonly MediaPlayerElement _video = new() { AreTransportControlsEnabled = false, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform };
    private readonly TextBlock _videoStatus = Bouw.Melding("");
    private readonly Border _videoRand;
    private readonly ColumnDefinition _videoKolom = new() { Width = new GridLength(0) };
    private readonly Button _speel;
    private readonly Slider _positie = new() { Minimum = 0, Maximum = 1, StepFrequency = 0.1, VerticalAlignment = VerticalAlignment.Center, IsThumbToolTipEnabled = false };
    private readonly TextBlock _tijd = Bouw.Melding("0:00 / 0:00");
    private readonly Dictionary<string, CheckBox> _vinkjes = [];
    private readonly CheckBox _toonVideo = new() { Content = "Toon originele video" };
    private readonly TextBlock _status = Bouw.Melding("");
    private readonly Dictionary<string, MediaPlayer> _spelers = [];
    private readonly DispatcherQueueTimer _klok;

    private ITabbron? _bron;
    private TabResultaat? _tab;
    private bool _speelt;
    private bool _startNaLaden;
    private bool _zelfGezet;
    private TimeSpan _duur = TimeSpan.Zero;
    private string? _videoVan;

    // AlphaTab in de WebView2: pas na "loaded" mag er iets heen; tot dan wacht de laatste tab hier.
    private bool _webKlaar;
    private bool _webGestart;
    private string? _wachtendeTex;
    private double _wachtendeDuurMs;
    private string _wachtendeContext = "{}";

    static TabSpeler()
    {
        // De browsergegevens van WebView2 (cache) niet naast de exe maar bij de Brug.
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jabasoft", "Brug", "WebView2"));
    }

    public TabSpeler()
    {
        _klok = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _klok.Interval = TimeSpan.FromMilliseconds(100);
        _klok.Tick += (_, _) => WerkVoortgangBij();

        var papier = new Border
        {
            CornerRadius = new CornerRadius(10, 10, 10, 10),
            BorderBrush = Bouw.Kleur("BorderBrush"),
            BorderThickness = new Thickness(2),
            MinHeight = 560,
            Child = _web,
        };
        _videoRand = new Border
        {
            Margin = new Thickness(16, 0, 0, 0),
            CornerRadius = new CornerRadius(10, 10, 10, 10),
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Black),
            Visibility = Visibility.Collapsed,
            Child = new Grid { Children = { _video, _videoStatus } },
        };
        _videoStatus.HorizontalAlignment = HorizontalAlignment.Center;
        _videoStatus.VerticalAlignment = VerticalAlignment.Center;

        var boven = new Grid();
        boven.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        boven.ColumnDefinitions.Add(_videoKolom);
        Grid.SetColumn(_videoRand, 1);
        boven.Children.Add(papier);
        boven.Children.Add(_videoRand);

        _speel = Bouw.Knop("Afspelen", async (_, _) => await SpeelKlikAsync());
        _speel.MinWidth = 120;
        _positie.ValueChanged += PositieVeranderd;
        var balk = new Grid { ColumnSpacing = 16 };
        balk.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        balk.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        balk.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _tijd.VerticalAlignment = VerticalAlignment.Center;
        _tijd.MinWidth = 110;
        Grid.SetColumn(_positie, 1);
        Grid.SetColumn(_tijd, 2);
        balk.Children.Add(_speel);
        balk.Children.Add(_positie);
        balk.Children.Add(_tijd);

        var sporen = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        foreach (var (sleutel, naam, aan) in Sporen)
        {
            var vinkje = new CheckBox { Content = naam, IsChecked = aan, MinWidth = 0 };
            vinkje.Click += (_, _) => ZetVolumes();
            _vinkjes[sleutel] = vinkje;
            sporen.Children.Add(vinkje);
        }

        _toonVideo.Click += async (_, _) => await VideoVinkjeAsync();
        sporen.Children.Add(_toonVideo);

        var onder = new Border
        {
            Margin = new Thickness(0, 16, 0, 0),
            Padding = new Thickness(16, 12, 16, 12),
            CornerRadius = new CornerRadius(10, 10, 10, 10),
            Background = Bouw.Kleur("SurfaceBrush"),
            Child = new StackPanel { Spacing = 8, Children = { balk, sporen, _status } },
        };

        var geheel = new Grid();
        geheel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        geheel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(onder, 1);
        geheel.Children.Add(boven);
        geheel.Children.Add(onder);
        Content = geheel;

        Loaded += async (_, _) => await StartWebAsync();
        Unloaded += (_, _) => Stop();
    }

    /// <summary>De bron die nu getoond wordt, of null.</summary>
    public ITabbron? Bron => _bron;

    /// <summary>Wordt gemeld als een verbetering in de editor een nieuwe tab opleverde (bijvoorbeeld om een lijst bij te werken).</summary>
    public event Action<TabResultaat>? Verbeterd;

    /// <summary>Toont de tab van deze bron (null = niets). Staat het geluid meteen klaar, dan wordt het ook geladen.</summary>
    public async Task ToonAsync(ITabbron? bron)
    {
        Stop();
        _bron = bron;
        _tab = null;
        if (bron is null)
        {
            Meld(null);
            return;
        }

        Meld("Tab ophalen…");
        try
        {
            var (tab, duurS) = await bron.LaadAsync();
            if (!ReferenceEquals(bron, _bron))
            {
                return;
            }

            _tab = tab;
            if (duurS > 0)
            {
                ZetDuur(TimeSpan.FromSeconds(duurS));
            }

            LaadTex(tab);
            Meld(bron.GeluidMeteen ? null : "Klik op Afspelen om mee te luisteren: het geluid wordt dan eerst opgehaald en in sporen gescheiden (de eerste keer een paar minuten).");
            if (bron.GeluidMeteen)
            {
                LaadSpelers(await bron.GeluidAsync(Meld));
            }

            if (_toonVideo.IsChecked == true)
            {
                await LaadVideoAsync();
            }
        }
        catch (Exception fout)
        {
            if (ReferenceEquals(bron, _bron))
            {
                Meld($"Laden mislukt: {fout.Message}");
            }
        }
    }

    /// <summary>Stopt het afspelen en laat de spelers en de video los; de tab blijft staan.</summary>
    public void Stop()
    {
        _klok.Stop();
        _speelt = false;
        _startNaLaden = false;
        foreach (var speler in _spelers.Values)
        {
            speler.Pause();
            speler.Dispose();
        }

        _spelers.Clear();
        _video.MediaPlayer?.Pause();
        _video.Source = null;
        _videoVan = null;
        _duur = TimeSpan.Zero;
        ZetSlider(0);
        _speel.Content = "Afspelen";
        _speel.IsEnabled = true;
        Voer("window.tabStudio.pauzeer()");
    }

    // ---------------------------------------------------------------- AlphaTab

    private async Task StartWebAsync()
    {
        if (_webGestart)
        {
            return;
        }

        _webGestart = true;
        try
        {
            await _web.EnsureCoreWebView2Async();
            var kern = _web.CoreWebView2;
            kern.Settings.AreDevToolsEnabled = false;
            kern.Settings.IsStatusBarEnabled = false;
            kern.SetVirtualHostNameToFolderMapping("alphatab.local",
                Path.Combine(AppContext.BaseDirectory, "Modules", "TabStudio", "AlphaTab"), CoreWebView2HostResourceAccessKind.Allow);
            kern.WebMessageReceived += WebBericht;
            kern.Navigate("https://alphatab.local/tab.html");
        }
        catch (Exception fout)
        {
            // Geen WebView2-runtime of geen AlphaTab-bestanden: de rest van het scherm blijft werken.
            Meld($"De tabweergave kon niet starten: {fout.Message}");
            App.AppLog.Schrijf("tabstudio", $"TabSpeler: WebView2 niet gestart: {fout.Message}");
        }
    }

    private void LaadTex(TabResultaat tab)
    {
        _wachtendeTex = tab.AlphaTex;
        _wachtendeDuurMs = _duur.TotalMilliseconds;
        _wachtendeContext = JsonSerializer.Serialize(new
        {
            kolommen = tab.Kolommen.Select(k => new { tijd = k.Tijd, snaren = k.Snaren, mogelijk_akkoord = k.MogelijkAkkoord }),
            beat_kolommen = tab.BeatKolommen,
            extra_noten = tab.ExtraNoten.Select(n => new { tijd = n.Tijd, midi = n.Midi }),
        });

        if (_webKlaar)
        {
            StuurTex();
        }
    }

    private void StuurTex() =>
        Voer($"window.tabStudio.laadTex({JsonSerializer.Serialize(_wachtendeTex)}, {_wachtendeDuurMs.ToString(CultureInfo.InvariantCulture)}, {JsonSerializer.Serialize(_wachtendeContext)})");

    private void Voer(string script)
    {
        if (_webKlaar && _web.CoreWebView2 is { } kern)
        {
            _ = kern.ExecuteScriptAsync(script);
        }
    }

    private void WebBericht(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var b = doc.RootElement;
            switch (b.GetProperty("type").GetString())
            {
                case "loaded":
                    _webKlaar = true;
                    if (_wachtendeTex is not null)
                    {
                        StuurTex();
                    }

                    break;

                case "error":
                    App.AppLog.Schrijf("tabstudio", $"TabSpeler: {b.GetProperty("value").GetString()}");
                    break;

                case "correctie":
                    _ = VerbeterAsync(bron => bron.CorrigeerAsync(new Correctie(
                        b.GetProperty("tijd").GetDouble(), b.GetProperty("midi").GetInt32(),
                        b.GetProperty("voorgestelde_snaar").GetInt32(), b.GetProperty("voorgestelde_fret").GetInt32(),
                        b.GetProperty("gekozen_snaar").GetInt32(), b.GetProperty("gekozen_fret").GetInt32())));
                    break;

                case "extra_toevoegen":
                    _ = VerbeterAsync(bron => bron.NootErbijAsync(new NootErbij(
                        b.GetProperty("tijd").GetDouble(), b.GetProperty("melodie_midi").GetInt32(), b.GetProperty("midi").GetInt32(),
                        b.GetProperty("snaar").GetInt32(), b.GetProperty("fret").GetInt32())));
                    break;

                case "extra_verwijderen":
                    _ = VerbeterAsync(bron => bron.NootWegAsync(new NootWeg(b.GetProperty("tijd").GetDouble(), b.GetProperty("midi").GetInt32())));
                    break;
            }
        }
        catch (Exception fout) when (fout is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            App.AppLog.Schrijf("tabstudio", $"TabSpeler: onbekend bericht uit de tab ({fout.Message})");
        }
    }

    /// <summary>Een verbetering uit de editor doorgeven aan de bron en de bijgewerkte tab meteen tonen.</summary>
    private async Task VerbeterAsync(Func<ITabbron, Task<TabResultaat?>> actie)
    {
        if (_bron is not { } bron)
        {
            return;
        }

        Meld("Verbetering opslaan…");
        try
        {
            if (await actie(bron) is { } tab && ReferenceEquals(bron, _bron))
            {
                _tab = tab;
                LaadTex(tab);
                Meld("Verbetering opgeslagen.");
                Verbeterd?.Invoke(tab);
            }
        }
        catch (Exception fout)
        {
            Meld($"Verbeteren mislukt: {fout.Message}");
        }
    }

    // ---------------------------------------------------------------- geluid

    private void LaadSpelers(Dictionary<string, string> bestanden)
    {
        foreach (var (sleutel, _, _) in Sporen)
        {
            if (!bestanden.TryGetValue(sleutel, out var pad) || !File.Exists(pad))
            {
                continue;
            }

            var speler = new MediaPlayer { Volume = Aan(sleutel) ? 1 : 0, AutoPlay = false };
            speler.Source = MediaSource.CreateFromUri(new Uri(pad));
            _spelers[sleutel] = speler;
        }

        // De duur komt van het origineel zodra Windows het bestand geopend heeft (op een andere draad).
        if (_spelers.TryGetValue("origineel", out var origineel))
        {
            origineel.MediaOpened += (s, _) => DispatcherQueue.TryEnqueue(() =>
            {
                if (!_spelers.ContainsValue(s))
                {
                    return;
                }

                ZetDuur(s.PlaybackSession.NaturalDuration);

                // Opnieuw laden: AlphaTab heeft de duur nodig om de cursor over de hele tab te kunnen bewegen.
                if (_tab is not null)
                {
                    LaadTex(_tab);
                }

                if (_startNaLaden)
                {
                    _startNaLaden = false;
                    ZetSpeelStatus(true);
                }
            });
            origineel.MediaEnded += (s, _) => DispatcherQueue.TryEnqueue(() =>
            {
                if (_spelers.ContainsValue(s))
                {
                    ZetSpeelStatus(false);
                }
            });
        }
        else if (bestanden.Count > 0)
        {
            Meld("Het originele geluid van deze tab ontbreekt.");
        }
    }

    private bool Aan(string sleutel) => _vinkjes.TryGetValue(sleutel, out var vinkje) && vinkje.IsChecked == true;

    private void ZetVolumes()
    {
        foreach (var (sleutel, speler) in _spelers)
        {
            speler.Volume = Aan(sleutel) ? 1 : 0;
        }
    }

    private async Task SpeelKlikAsync()
    {
        // Nog geen geluid (leerdata, of na het verlaten van het scherm): eerst ophalen, daarna vanzelf starten.
        if (_spelers.Count == 0 && _bron is { } bron)
        {
            _speel.IsEnabled = false;
            try
            {
                var bestanden = await bron.GeluidAsync(stap => Meld($"Geluid voorbereiden: {stap}"));
                if (!ReferenceEquals(bron, _bron))
                {
                    return;
                }

                Meld(null);
                _startNaLaden = true;
                LaadSpelers(bestanden);
            }
            catch (Exception fout)
            {
                Meld($"Geluid ophalen mislukt: {fout.Message}");
            }
            finally
            {
                _speel.IsEnabled = true;
            }

            return;
        }

        ZetSpeelStatus(!_speelt);
    }

    private void ZetSpeelStatus(bool speeltNu)
    {
        _speelt = speeltNu && _spelers.Count > 0;
        _speel.Content = _speelt ? "Pauzeren" : "Afspelen";
        Voer(_speelt ? "window.tabStudio.speel()" : "window.tabStudio.pauzeer()");

        if (_speelt)
        {
            // Alle sporen op dezelfde plek beginnen: na een pauze kunnen ze een paar ms uit elkaar liggen.
            var plek = Positie();
            foreach (var speler in _spelers.Values)
            {
                speler.PlaybackSession.Position = plek;
                speler.Play();
            }
        }
        else
        {
            foreach (var speler in _spelers.Values)
            {
                speler.Pause();
            }
        }

        if (_videoVan is not null && _video.MediaPlayer is { } video)
        {
            if (_speelt)
            {
                video.PlaybackSession.Position = Positie();
                video.Play();
            }
            else
            {
                video.Pause();
            }
        }

        if (_speelt)
        {
            _klok.Start();
        }
        else
        {
            _klok.Stop();
        }
    }

    private TimeSpan Positie() =>
        _spelers.TryGetValue("origineel", out var origineel) ? origineel.PlaybackSession.Position : TimeSpan.FromSeconds(_positie.Value);

    private void WerkVoortgangBij()
    {
        if (!_spelers.TryGetValue("origineel", out var origineel))
        {
            return;
        }

        var plek = origineel.PlaybackSession.Position;
        ZetSlider(plek.TotalSeconds);
        _tijd.Text = $"{Opmaak(plek)} / {Opmaak(_duur)}";
        Voer($"window.tabStudio.zetPositie({plek.TotalMilliseconds.ToString(CultureInfo.InvariantCulture)})");

        // De video loopt op zijn eigen klok: bijtrekken als hij meer dan 0,15 s afwijkt van de muziek.
        if (_videoVan is not null && _speelt && _video.MediaPlayer is { } video
            && Math.Abs((video.PlaybackSession.Position - plek).TotalMilliseconds) > 150)
        {
            video.PlaybackSession.Position = plek;
        }
    }

    private void ZetDuur(TimeSpan duur)
    {
        _duur = duur;
        _positie.Maximum = Math.Max(1, duur.TotalSeconds);
        _tijd.Text = $"{Opmaak(Positie())} / {Opmaak(duur)}";
    }

    private void ZetSlider(double seconden)
    {
        _zelfGezet = true;
        _positie.Value = Math.Min(seconden, _positie.Maximum);
        _zelfGezet = false;
    }

    /// <summary>De gebruiker verschoof de tijdsbalk: alles naar die plek.</summary>
    private void PositieVeranderd(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_zelfGezet)
        {
            return;
        }

        var plek = TimeSpan.FromSeconds(e.NewValue);
        foreach (var speler in _spelers.Values)
        {
            speler.PlaybackSession.Position = plek;
        }

        if (_videoVan is not null && _video.MediaPlayer is { } video)
        {
            video.PlaybackSession.Position = plek;
        }

        _tijd.Text = $"{Opmaak(plek)} / {Opmaak(_duur)}";
        Voer($"window.tabStudio.zetPositie({plek.TotalMilliseconds.ToString(CultureInfo.InvariantCulture)})");
    }

    private static string Opmaak(TimeSpan tijd) => $"{(int)tijd.TotalMinutes}:{tijd.Seconds:00}";

    // ---------------------------------------------------------------- video

    private async Task VideoVinkjeAsync()
    {
        if (_toonVideo.IsChecked != true)
        {
            _video.MediaPlayer?.Pause();
            _videoRand.Visibility = Visibility.Collapsed;
            _videoKolom.Width = new GridLength(0);
            return;
        }

        _videoRand.Visibility = Visibility.Visible;
        _videoKolom.Width = new GridLength(1, GridUnitType.Star);
        await LaadVideoAsync();
    }

    private async Task LaadVideoAsync()
    {
        if (_bron is not { } bron)
        {
            return;
        }

        if (_videoVan == bron.Id && _video.MediaPlayer is { } bestaand)
        {
            bestaand.PlaybackSession.Position = Positie();
            if (_speelt)
            {
                bestaand.Play();
            }

            return;
        }

        _videoStatus.Text = "Video ophalen… (de eerste keer duurt dit even)";
        string? pad;
        try
        {
            pad = await bron.VideoPadAsync();
        }
        catch (Exception fout)
        {
            _videoStatus.Text = $"Video ophalen mislukt: {fout.Message}";
            return;
        }

        if (!ReferenceEquals(bron, _bron) || _toonVideo.IsChecked != true)
        {
            return;
        }

        if (pad is null || !File.Exists(pad))
        {
            _videoStatus.Text = "Er is geen video beschikbaar.";
            return;
        }

        _videoStatus.Text = "";
        _videoVan = bron.Id;
        _video.Source = MediaSource.CreateFromUri(new Uri(pad));
        if (_video.MediaPlayer is { } video)
        {
            video.IsMuted = true;
            video.PlaybackSession.Position = Positie();
            if (_speelt)
            {
                video.Play();
            }
        }
    }

    private void Meld(string? tekst)
    {
        _status.Text = tekst ?? "";
        _status.Visibility = string.IsNullOrEmpty(tekst) ? Visibility.Collapsed : Visibility.Visible;
    }
}
