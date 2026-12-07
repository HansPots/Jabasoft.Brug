using System.Text;
using Jabasoft.Brug.App.Layout;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// ImageFunn &gt; Prompt, onderdeel Vertalen: Nederlandse tekst of een ondertitelbestand (.srt) naar het Engels.
/// Voor het eerst alleen Nederlands naar Engels, met het chatmodel dat in Instellingen staat.
///
/// Bij een .srt blijven nummers en tijdcodes buiten het model: de regels gaan in blokken naar het model,
/// met de laatste vertaalde regels als context, en de vertaling komt onder dezelfde tijdcodes terug
/// (zie <see cref="Vertaler"/> en <see cref="Ondertitels"/>). Gewone tekst gaat per alinea's.
/// </summary>
public sealed class VertaalScherm : UserControl
{
    private const string WoordenlijstSleutel = "ImageFunn.Vertalen.Woordenlijst";
    private const string VerdeelSleutel = "ImageFunn.Vertalen.Verdeel";

    private readonly TextBox _bron = new()
    {
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        MinHeight = 360,
        PlaceholderText = "Plak hier Nederlandse tekst of ondertitels (srt), of open een bestand.",
    };

    private readonly TextBox _woordenlijst = new()
    {
        Header = "Namen en vaste termen (mag leeg)",
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        MinHeight = 70,
        PlaceholderText = "Een per regel, bijvoorbeeld:\nJan de Vries = John de Vries\nhet Binnenhof = the Binnenhof",
    };

    private readonly ComboBox _model = Modelkeuze.Maak("ImageFunn.Vertalen.Model");
    private readonly CheckBox _verdeel = new() { Content = "Lange regels verdelen over twee regels (42 tekens)" };
    private readonly Button _open;
    private readonly Button _vertaal;
    private readonly Button _stop;
    private readonly ProgressBar _voortgang = Onderdelen.Voortgang();
    private readonly TextBlock _status = Bouw.Melding("Klaar.");
    private readonly TextBox _resultaat = new()
    {
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        MinHeight = 420,
        PlaceholderText = "Hier komt de Engelse vertaling.",
    };

    private readonly Button _kopieer;
    private readonly Button _bewaar;
    private CancellationTokenSource? _loopt;
    private string _bestandsnaam = "vertaling";

    /// <summary>Of de uitkomst ondertitels zijn: dan bewaren we als .srt.</summary>
    private bool _isOndertitel;

    public VertaalScherm()
    {
        _woordenlijst.Text = Voorkeuren.Lees(WoordenlijstSleutel);
        _woordenlijst.LostFocus += (_, _) => Voorkeuren.Bewaar(WoordenlijstSleutel, _woordenlijst.Text);
        _verdeel.IsChecked = Voorkeuren.Lees(VerdeelSleutel, "ja") == "ja";
        _verdeel.Checked += (_, _) => Voorkeuren.Bewaar(VerdeelSleutel, "ja");
        _verdeel.Unchecked += (_, _) => Voorkeuren.Bewaar(VerdeelSleutel, "nee");
        ToolTipService.SetToolTip(_verdeel, "Alleen bij ondertitels. Een Engelse regel die langer is dan 42 tekens wordt bij een spatie rond het midden in tweeën gebroken.");
        ScrollViewer.SetVerticalScrollBarVisibility(_bron, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(_resultaat, ScrollBarVisibility.Auto);

        _open = Bouw.Knop("Open bestand", async (_, _) => await OpenAsync());
        _vertaal = Bouw.Knop("Vertaal naar Engels", async (_, _) => await VertaalAsync(), "AccentBrushLight");
        _stop = Bouw.Knop("Stop", (_, _) => _loopt?.Cancel());
        _stop.IsEnabled = false;

        var links = new StackPanel
        {
            Spacing = 16,
            Children =
            {
                _bron,
                _woordenlijst,
                _model,
                _verdeel,
                Onderdelen.Knoppen(_open, _vertaal, _stop),
                _voortgang,
                _status,
            },
        };

        _kopieer = Bouw.Knop("Kopieer", (_, _) => Kopieer());
        _bewaar = Bouw.Knop("Bewaar als…", async (_, _) => await BewaarAsync());
        _kopieer.IsEnabled = _bewaar.IsEnabled = false;
        _resultaat.TextChanged += (_, _) => _kopieer.IsEnabled = _bewaar.IsEnabled = _resultaat.Text.Length > 0;
        var rechts = new StackPanel { Spacing = 12, Children = { _resultaat, Onderdelen.Knoppen(_kopieer, _bewaar) } };

        // Nederlands | Engels, tot onderaan; breedte schuifbaar en onthouden.
        Content = new Blokkenraster("imagefunn.vertalen",
            Blokkenraster.Rest(1, Blokkenraster.Deel(Blokkenraster.Rek(Bouw.Paneel("Nederlands", links)))),
            Blokkenraster.Rest(1, Blokkenraster.Deel(Blokkenraster.Rek(Bouw.Paneel("Engels", rechts)))));

        Unloaded += (_, _) => _loopt?.Cancel();
    }

    /// <summary>Tekst van een ander scherm (bijvoorbeeld de uitgelezen tekst van Beeld naar tekst) in het bronvak zetten.</summary>
    public void Ontvang(string tekst)
    {
        _bron.Text = tekst;
        _bestandsnaam = "vertaling";
        _status.Text = "Tekst overgenomen.";
    }

    private async Task OpenAsync()
    {
        var kiezer = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        kiezer.FileTypeFilter.Add(".srt");
        kiezer.FileTypeFilter.Add(".txt");
        if (App.Hoofdvenster is { } venster)
        {
            WinRT.Interop.InitializeWithWindow.Initialize(kiezer, WinRT.Interop.WindowNative.GetWindowHandle(venster));
        }

        var bestand = await kiezer.PickSingleFileAsync();
        if (bestand is null)
        {
            return;
        }

        try
        {
            _bron.Text = Lees(await File.ReadAllBytesAsync(bestand.Path));
            _bestandsnaam = Path.GetFileNameWithoutExtension(bestand.Name);
            var regels = Ondertitels.Lees(_bron.Text);
            _status.Text = regels.Count > 0
                ? $"{bestand.Name}: {regels.Count} ondertitelregels."
                : $"{bestand.Name}: gewone tekst, {_bron.Text.Length:N0} tekens.";
        }
        catch (Exception fout)
        {
            _status.Text = $"Dat bestand kon niet gelezen worden: {fout.Message}";
        }
    }

    /// <summary>UTF-8 (met of zonder BOM); lukt dat niet, dan Windows-latin (oudere ondertitelbestanden).</summary>
    private static string Lees(byte[] bytes)
    {
        try
        {
            return new UTF8Encoding(false, true).GetString(bytes).TrimStart('﻿');
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    private async Task VertaalAsync()
    {
        var invoer = _bron.Text;
        if (string.IsNullOrWhiteSpace(invoer))
        {
            _status.Text = "Er is nog niets om te vertalen.";
            return;
        }

        var regels = Ondertitels.Lees(invoer);
        _isOndertitel = regels.Count > 0;
        var woordenlijst = _woordenlijst.Text;
        var verdeel = _verdeel.IsChecked == true;
        var taalmodel = Modelkeuze.Gekozen(_model);

        _loopt = new CancellationTokenSource();
        var stop = _loopt.Token;
        _vertaal.IsEnabled = _open.IsEnabled = _model.IsEnabled = false;
        _stop.IsEnabled = true;
        _resultaat.Text = "";
        _voortgang.Value = 0;
        _voortgang.Visibility = Visibility.Visible;
        _status.Text = "Videogeheugen vrijmaken en het model starten…";
        var begin = DateTime.Now;

        // De voortgang komt van een achtergronddraad; het scherm bijwerken moet op de schermdraad.
        void Meld(int klaar, int totaal) => DispatcherQueue.TryEnqueue(() =>
        {
            _voortgang.Value = totaal == 0 ? 0 : (double)klaar / totaal;
            _status.Text = _isOndertitel
                ? $"Vertalen… {klaar} van {totaal} regels."
                : $"Vertalen… stuk {klaar} van {totaal}.";
        });

        try
        {
            App.AppLog.Schrijf("imagefunn", _isOndertitel ? $"Vertalen: {regels.Count} ondertitelregels" : $"Vertalen: {invoer.Length} tekens");
            if (_isOndertitel)
            {
                var (uitkomst, fout) = await Vertaler.VertaalOndertitelsAsync(regels, woordenlijst, verdeel, Meld, stop, taalmodel);
                if (uitkomst is null)
                {
                    _status.Text = $"Mislukt: {fout}";
                    return;
                }

                _resultaat.Text = Ondertitels.Schrijf(uitkomst.Regels);
                _status.Text = uitkomst.Niet.Count == 0
                    ? $"Klaar - {uitkomst.Regels.Count} regels vertaald door {uitkomst.Model} in {Bouw.Duur(DateTime.Now - begin)}."
                    : $"Klaar, maar {uitkomst.Niet.Count} regels kwamen niet terug van het model en staan nog in het Nederlands (nr. {Onderdelen.Kort(string.Join(", ", uitkomst.Niet), 80)}). Vertaal het bestand nog eens of pas ze zelf aan.";
            }
            else
            {
                var (tekst, fout, model) = await Vertaler.VertaalTekstAsync(invoer, woordenlijst, Meld, stop, taalmodel);
                if (tekst is null)
                {
                    _status.Text = $"Mislukt: {fout}";
                    return;
                }

                _resultaat.Text = tekst;
                _status.Text = $"Klaar - vertaald door {model} in {Bouw.Duur(DateTime.Now - begin)}.";
            }
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Gestopt.";
        }
        catch (Exception fout)
        {
            _status.Text = $"Er ging iets mis: {fout.Message}";
        }
        finally
        {
            _voortgang.Visibility = Visibility.Collapsed;
            _vertaal.IsEnabled = _open.IsEnabled = _model.IsEnabled = true;
            _stop.IsEnabled = false;
            _loopt?.Dispose();
            _loopt = null;
        }
    }

    private void Kopieer()
    {
        var pakket = new DataPackage();
        pakket.SetText(_resultaat.Text);
        Clipboard.SetContent(pakket);
        _status.Text = "Gekopieerd naar het klembord.";
    }

    private async Task BewaarAsync()
    {
        var kiezer = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = $"{_bestandsnaam}.en" };
        if (_isOndertitel)
        {
            kiezer.FileTypeChoices.Add("Ondertitels (srt)", [".srt"]);
        }
        else
        {
            kiezer.FileTypeChoices.Add("Tekst", [".txt"]);
        }

        if (App.Hoofdvenster is { } venster)
        {
            WinRT.Interop.InitializeWithWindow.Initialize(kiezer, WinRT.Interop.WindowNative.GetWindowHandle(venster));
        }

        var bestand = await kiezer.PickSaveFileAsync();
        if (bestand is null)
        {
            return;
        }

        try
        {
            await File.WriteAllTextAsync(bestand.Path, _resultaat.Text, new UTF8Encoding(false));
            _status.Text = $"Bewaard als {bestand.Name}.";
        }
        catch (Exception fout)
        {
            _status.Text = $"Bewaren mislukt: {fout.Message}";
        }
    }
}
