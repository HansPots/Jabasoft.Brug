using Jabasoft.Brug.App.Layout;
using Jabasoft.Brug.App.Modules.ImageFunn;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;

namespace Jabasoft.Brug.App.Modules.TabStudio;

/// <summary>
/// TabStudio &gt; Nieuwe tab: een YouTube-link of een eigen opname omzetten naar een gitaartab. De tabservice doet het
/// werk (ophalen, gitaar scheiden met Demucs, noten herkennen, tempo, tab opbouwen); dit scherm start de taak, toont
/// elke stap en daarna de tab. Afspelen en verbeteren gebeurt op Afspelen. Overgenomen uit de oude app (TabMaker).
/// </summary>
public sealed class NieuweTab : UserControl
{
    private static readonly string[] Extensies = [".mp3", ".wav", ".m4a", ".flac", ".ogg", ".mp4", ".mkv", ".mov", ".webm"];
    private static readonly TimeSpan PeilInterval = TimeSpan.FromSeconds(1.5);

    private readonly TextBox _bron = new() { Header = "YouTube-link of bestand", PlaceholderText = "https://www.youtube.com/watch?v=… of D:\\Muziek\\opname.wav" };
    private readonly ComboBox _stemming = Onderdelen.Keuze("Stemming van de opname", Stemmingen.Alle, "0");
    private readonly Button _kies;
    private readonly Button _start;
    private readonly ProgressBar _bezig = new() { IsIndeterminate = true, Foreground = Bouw.Kleur("AccentBrush"), Visibility = Visibility.Collapsed };
    private readonly TextBlock _status = Bouw.Melding("Geef een link of kies een bestand, en klik op Maak tab. Een nummer duurt een paar minuten.");
    private readonly TextBox _tab = new()
    {
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.NoWrap,
        FontFamily = new FontFamily("Consolas"),
        MinHeight = 120,
        PlaceholderText = "Hier komt de tab.",
    };
    private readonly Button _afspelen;
    private string? _jobId;

    public NieuweTab()
    {
        _kies = Bouw.Knop("Bestand kiezen", async (_, _) => await KiesAsync(), "AccentBrushLight");
        _start = Bouw.Knop("Maak tab", async (_, _) => await StartAsync());
        _afspelen = Bouw.Knop("Afspelen en verbeteren", (_, _) =>
        {
            if (_jobId is { } id)
            {
                Doorgeven.TekstNaar("tabstudio.afspelen", id);
            }
        });
        _afspelen.IsEnabled = false;
        ScrollViewer.SetHorizontalScrollBarVisibility(_tab, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(_tab, ScrollBarVisibility.Auto);

        ToolTipService.SetToolTip(_stemming, "Speelt de gitaar in de opname lager gestemd, kies dat hier: dan kloppen de frets in de tab met wat je in die stemming speelt.");
        var bron = Bouw.Paneel("Bron", new StackPanel { Spacing = 14, Children = { _bron, _stemming, Onderdelen.Knoppen(_kies, _start), _bezig, _status } });
        var tab = Bouw.Paneel("Tab", Blokkenraster.Vul((_tab, true), (Onderdelen.Knoppen(_afspelen), false)));

        // Bron boven, de tab eronder tot onderaan; hoogte schuifbaar en onthouden.
        Content = new Blokkenraster("tabstudio.nieuw",
            Blokkenraster.Rest(1, Blokkenraster.Passend(Blokkenraster.Rek(bron)), Blokkenraster.Deel(tab)));
    }

    private async Task KiesAsync()
    {
        var kiezer = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary };
        foreach (var extensie in Extensies)
        {
            kiezer.FileTypeFilter.Add(extensie);
        }

        if (App.Hoofdvenster is { } venster)
        {
            WinRT.Interop.InitializeWithWindow.Initialize(kiezer, WinRT.Interop.WindowNative.GetWindowHandle(venster));
        }

        if (await kiezer.PickSingleFileAsync() is { } bestand)
        {
            _bron.Text = bestand.Path;
        }
    }

    private async Task StartAsync()
    {
        var bron = _bron.Text.Trim().Trim('"');
        if (bron.Length == 0)
        {
            _status.Text = "Geef eerst een YouTube-link of een bestand op.";
            return;
        }

        if (!bron.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !File.Exists(bron))
        {
            _status.Text = $"Dit bestand bestaat niet: {bron}";
            return;
        }

        _start.IsEnabled = _kies.IsEnabled = _afspelen.IsEnabled = false;
        _bezig.Visibility = Visibility.Visible;
        _tab.Text = "";
        _jobId = null;
        _status.Text = "Taak starten…";
        var voortgang = new Progress<string>(t => _status.Text = t);

        try
        {
            if (await Tabservice.ZorgDatHijDraaitAsync(voortgang) is { } fout)
            {
                _status.Text = fout;
                return;
            }

            await Videokaartdeling.TabBegintAsync();
            var jobId = await Tabservice.StartTaakAsync(bron, int.Parse(Onderdelen.Gekozen(_stemming), System.Globalization.CultureInfo.InvariantCulture));
            App.AppLog.Schrijf("tabstudio", $"Nieuwe tab gestart: {Onderdelen.Kort(bron, 80)}");
            while (true)
            {
                var stand = await Tabservice.StatusAsync(jobId);
                if (stand.Klaar && stand.Resultaat is { } resultaat)
                {
                    _jobId = jobId;
                    _tab.Text = resultaat.TabTekst;
                    _status.Text = $"Klaar: {stand.Titel} - {resultaat.AantalNoten} noten herkend.";
                    _afspelen.IsEnabled = true;
                    App.AppLog.Schrijf("tabstudio", $"Tab klaar: {stand.Titel} ({resultaat.AantalNoten} noten)");
                    break;
                }

                if (stand.Mislukt)
                {
                    _status.Text = $"Mislukt: {stand.Foutmelding}";
                    App.AppLog.Schrijf("tabstudio", $"Tab mislukt: {stand.Foutmelding}");
                    break;
                }

                _status.Text = string.IsNullOrWhiteSpace(stand.Stap) ? "In de wachtrij…" : stand.Stap;
                await Task.Delay(PeilInterval);
            }
        }
        catch (Exception fout)
        {
            _status.Text = $"De tabservice gaf een fout: {fout.Message}";
        }
        finally
        {
            _start.IsEnabled = _kies.IsEnabled = true;
            _bezig.Visibility = Visibility.Collapsed;
        }
    }
}
