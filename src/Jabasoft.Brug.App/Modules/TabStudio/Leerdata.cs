using Jabasoft.Brug.App.Layout;
using Jabasoft.Brug.App.Modules.ImageFunn;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Modules.TabStudio;

/// <summary>
/// TabStudio &gt; Leerdata en &gt; Referenties. Leerdata: video's met een tab in beeld waarvan TabStudio de snaarkeuze
/// leert (trainingssongs). Referenties: de video's waarop elk model gemeten wordt; die tellen nooit mee voor het leren.
/// Alles gebeurt in de tabservice (leerdata.py, met een eigen wachtrij per soort): dit scherm zet links in de rij,
/// peilt elke paar seconden, en toont van de gekozen video de uit beeld gelezen tab in de <see cref="TabSpeler"/>,
/// waar je hem kunt verbeteren. Overgenomen uit de oude app (één pagina in twee standen).
/// </summary>
public sealed class Leerdata : UserControl, IVerversbaar
{
    private static readonly TimeSpan PeilInterval = TimeSpan.FromSeconds(3);

    private readonly bool _referenties;
    private readonly TextBox _links;
    private readonly Button _toevoegen;
    private readonly TextBlock _toevoegStatus = Bouw.Melding("");
    private readonly TextBlock _bezigTitel = Bouw.Tekst("Ophalen…");
    private readonly TextBlock _bezigStap = Bouw.Melding("");
    private readonly ProgressBar _bezigBalk = new() { Maximum = 1, Foreground = Bouw.Kleur("AccentBrush"), Visibility = Visibility.Collapsed };
    private readonly TextBlock _wachtrij = Bouw.Melding("");
    private readonly TextBlock _totaal = Bouw.Melding("");
    private readonly TextBlock _model = Bouw.Melding("");
    private readonly Button _pauze;
    private readonly Leerlijst _lijst = new() { Height = 700 };  // vaste hoogte: dan virtualiseert de lijst ook binnen het scrollvlak
    private readonly TextBlock _leegLijst = Bouw.Melding("");
    private readonly TextBlock _detailTitel = Bouw.Tekst("");
    private readonly Button _afkeuren;
    private readonly Button _verwijder;
    private readonly TextBlock _leeg = Bouw.Melding("Kies links een video om de uitgelezen tab te zien.");
    private readonly TabSpeler _speler = new() { Visibility = Visibility.Collapsed };
    private readonly DispatcherQueueTimer _peiler;

    private bool _gepauzeerd;
    private bool _peilt;
    private string? _getoondId;
    private string? _getoondStatus;

    public Leerdata(bool referenties)
    {
        _referenties = referenties;

        _links = new TextBox
        {
            Header = referenties ? "YouTube-links van referenties (één per regel)" : "YouTube-links van trainingssongs (één per regel)",
            PlaceholderText = referenties
                ? "Video's met een tab in beeld waarop elk model gemeten wordt. Een korte clip is genoeg."
                : "Video's met een tab in beeld. Ook een playlist, Mix of kanaal (bijv. https://www.youtube.com/@thebluesclub/shorts).",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 96,
        };
        ToolTipService.SetToolTip(_links, referenties
            ? "Hangt er een lijst achter de link (playlist, Mix), dan wordt alleen de gekozen video referentie en gaat de rest als trainingssongs naar Leerdata. Een video die er al staat, wordt overgeslagen."
            : "Een korte clip is net zo bruikbaar als een heel nummer, zolang de tab in beeld staat. Een lijst of kanaal zet alle video's erin, zonder dubbele; Leerdata gaat dan op pauze tot je op Hervatten klikt.");
        _toevoegen = Bouw.Knop(referenties ? "Als referentie toevoegen" : "Toevoegen", async (_, _) => await VoegToeAsync());
        _pauze = Bouw.Knop("Pauzeren", async (_, _) => await WisselPauzeAsync(), "AccentBrushLight");
        _afkeuren = Bouw.Knop("Afkeuren", async (_, _) => await WisselAfkeurAsync(), "AccentBrushLight");
        _verwijder = Bouw.Knop("Verwijderen", async (_, _) => await VerwijderAsync(), "AccentBrushLight");
        _afkeuren.IsEnabled = _verwijder.IsEnabled = false;
        _afkeuren.Visibility = referenties ? Visibility.Collapsed : Visibility.Visible;
        _model.Visibility = referenties ? Visibility.Collapsed : Visibility.Visible;
        _model.Foreground = Bouw.Kleur("AccentBrush");
        _bezigTitel.TextTrimming = TextTrimming.CharacterEllipsis;

        var toevoegen = Bouw.Paneel("Toevoegen", new StackPanel { Spacing = 12, Children = { _links, Onderdelen.Knoppen(_toevoegen), _toevoegStatus } });
        var wachtrij = Bouw.Paneel("Wachtrij", new StackPanel
        {
            Spacing = 8,
            Children = { _bezigTitel, _bezigStap, _bezigBalk, _wachtrij, _totaal, _model, Onderdelen.Knoppen(_pauze) },
        });
        var sleutel = referenties ? "tabstudio.referenties" : "tabstudio.leerdata";
        var boven = new Blokkenraster($"{sleutel}.boven", false,
            Blokkenraster.Rest(1, Blokkenraster.Deel(Blokkenraster.Rek(toevoegen))),
            Blokkenraster.Rest(1, Blokkenraster.Deel(Blokkenraster.Rek(wachtrij))));

        var links = Bouw.Paneel(referenties ? "Referenties" : "Trainingssongs", new Grid { Children = { _lijst, _leegLijst } });
        _lijst.Gekozen += async video => await ToonAsync(video);

        var detailKop = new Grid { ColumnSpacing = 12 };
        detailKop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        detailKop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _detailTitel.TextTrimming = TextTrimming.CharacterEllipsis;
        _detailTitel.VerticalAlignment = VerticalAlignment.Center;
        var detailKnoppen = Onderdelen.Knoppen(_afkeuren, _verwijder);
        Grid.SetColumn(detailKnoppen, 1);
        detailKop.Children.Add(_detailTitel);
        detailKop.Children.Add(detailKnoppen);

        var detailInhoud = new Grid { RowSpacing = 12 };
        detailInhoud.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        detailInhoud.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var onderDetail = new Grid { Children = { _leeg, _speler } };
        Grid.SetRow(onderDetail, 1);
        detailInhoud.Children.Add(detailKop);
        detailInhoud.Children.Add(onderDetail);
        var rechts = Bouw.Paneel("Tab uit beeld", detailInhoud);

        var onder = new Blokkenraster($"{sleutel}.onder", false,
            Blokkenraster.Kolom(420, Blokkenraster.Deel(links)),
            Blokkenraster.Rest(1, Blokkenraster.Deel(rechts)));

        // Toevoegen | Wachtrij boven, lijst | detail eronder tot onderaan; alles schuifbaar en onthouden.
        Content = new Blokkenraster(sleutel, Blokkenraster.Rest(1, Blokkenraster.Deel(boven, 1), Blokkenraster.Deel(onder, 3)));

        _peiler = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _peiler.Interval = PeilInterval;
        _peiler.Tick += async (_, _) => await VerversAsync();
        Loaded += async (_, _) =>
        {
            await VerversAsync();
            _peiler.Start();
        };
        Unloaded += (_, _) => _peiler.Stop();
    }

    public async Task VerversAsync()
    {
        if (_peilt)
        {
            return;
        }

        _peilt = true;
        try
        {
            LeerdataOverzicht overzicht;
            try
            {
                overzicht = await Tabservice.LeerdataAsync();
            }
            catch (Exception fout)
            {
                _bezigTitel.Text = "De tabservice is niet bereikbaar.";
                _bezigStap.Text = fout.Message;
                return;
            }

            ToonVoortgang(overzicht);
            if (!_referenties)
            {
                await ToonModelAsync();
            }

            // Alleen de video's van dit scherm; de service levert beide soorten.
            var videos = overzicht.Videos.Where(v => v.Meetstuk == _referenties).ToList();
            var bruikbaar = videos.Where(v => v.Status == "klaar" && !v.Afgekeurd).ToList();
            _totaal.Text = _referenties
                ? $"Referenties: {bruikbaar.Count} klaar, {bruikbaar.Sum(v => v.OcrNoten)} noten in beeld. Elk snaarkeuze-model wordt hierop gemeten (Meting)."
                : $"Trainingssongs: {bruikbaar.Count} klaar, {bruikbaar.Sum(v => v.LeerNoten)} bevestigde noten, {bruikbaar.Sum(v => v.DuurS) / 60:0.#} minuten.";
            _leegLijst.Text = _referenties
                ? "Nog geen referenties. Plak hierboven links en klik op Als referentie toevoegen."
                : "Nog geen trainingssongs. Plak hierboven links en klik op Toevoegen.";
            _leegLijst.Visibility = videos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            _lijst.Zet(videos);
            if (_lijst.Keuze is { } huidig)
            {
                _detailTitel.Text = $"{huidig.TitelOfId}  ·  {huidig.Omschrijving}";
                ZetKnoppen(huidig);
            }
        }
        finally
        {
            _peilt = false;
        }
    }

    private async Task ToonAsync(LeerVideo? video)
    {
        if (video is null)
        {
            if (_getoondId is not null)
            {
                _getoondId = _getoondStatus = null;
                _detailTitel.Text = "";
                _afkeuren.IsEnabled = _verwijder.IsEnabled = false;
                ToonLeeg("Kies links een video om de uitgelezen tab te zien.");
            }

            return;
        }

        _detailTitel.Text = $"{video.TitelOfId}  ·  {video.Omschrijving}";
        ZetKnoppen(video);
        if (video.VideoId == _getoondId && video.Status == _getoondStatus)
        {
            return;
        }

        _getoondId = video.VideoId;
        _getoondStatus = video.Status;
        if (video.Status != "klaar")
        {
            ToonLeeg(video.Status == "mislukt" ? "Deze video is mislukt; er is geen tab om te tonen." : "De tab verschijnt hier als de video klaar is.");
            return;
        }

        if (_speler.Bron?.Id == video.VideoId)
        {
            return;  // staat er al (en speelt misschien): niet opnieuw laden
        }

        _leeg.Visibility = Visibility.Collapsed;
        _speler.Visibility = Visibility.Visible;
        await _speler.ToonAsync(new LeerTabbron(video.VideoId));
    }

    /// <summary>Verbergt de tabspeler en zet er een korte uitleg voor in de plaats.</summary>
    private void ToonLeeg(string tekst)
    {
        _ = _speler.ToonAsync(null);
        _speler.Visibility = Visibility.Collapsed;
        _leeg.Text = tekst;
        _leeg.Visibility = Visibility.Visible;
    }

    private void ZetKnoppen(LeerVideo video)
    {
        _afkeuren.IsEnabled = video.Status == "klaar";
        _afkeuren.Content = video.Afgekeurd ? "Weer gebruiken" : "Afkeuren";
        _verwijder.IsEnabled = video.Status != "bezig";
    }

    private void ToonVoortgang(LeerdataOverzicht overzicht)
    {
        // Elk scherm heeft zijn eigen pauze: Referenties en Leerdata staan los van elkaar aan en uit.
        _gepauzeerd = _referenties ? overzicht.GepauzeerdReferenties : overzicht.Gepauzeerd;
        _pauze.Content = _gepauzeerd ? "Hervatten" : "Pauzeren";

        var eigen = overzicht.Videos.Count(v => v.Meetstuk == _referenties && v.Status is "wachtrij" or "bezig");
        var soort = _referenties ? "referentie(s)" : "trainingssong(s)";
        if (overzicht.Bezig is { } bezig)
        {
            var vanAnder = overzicht.Videos.FirstOrDefault(v => v.VideoId == bezig.VideoId) is { } lopend && lopend.Meetstuk != _referenties;
            _bezigTitel.Text = $"Bezig: {(string.IsNullOrWhiteSpace(bezig.Titel) ? bezig.VideoId : bezig.Titel)}"
                               + (vanAnder ? (_referenties ? "  (trainingssong, Leerdata)" : "  (referentie, Referenties)") : "");
            _bezigStap.Text = $"{bezig.Stap}  ·  {Duur(bezig.Seconden)} bezig"
                              + (!_gepauzeerd ? ""
                                  : vanAnder ? $"  ·  {(_referenties ? "Referenties" : "Leerdata")} staat op pauze"
                                  : "  ·  pauzeren: stopt na deze stap");
            _bezigBalk.Value = bezig.Voortgang;
            _bezigBalk.Visibility = Visibility.Visible;
        }
        else
        {
            _bezigTitel.Text = _gepauzeerd ? "Gepauzeerd." : eigen > 0 ? "Volgende video starten…" : "Niets in de wachtrij.";
            var reden = _referenties ? overzicht.PauzeRedenReferenties : overzicht.PauzeReden;
            _bezigStap.Text = !_gepauzeerd || eigen == 0 ? ""
                : string.IsNullOrWhiteSpace(reden) ? "Klik op Hervatten om verder te gaan."
                : $"{reden} Klik op Hervatten om verder te gaan.";
            _bezigBalk.Visibility = Visibility.Collapsed;
        }

        // Alleen wat er van DIT scherm in de rij staat; de resttijd is het eigen aantal maal de gemiddelde tijd.
        _wachtrij.Text = eigen == 0
            ? ""
            : $"Nog {eigen} {soort} in de wachtrij"
              + (overzicht.GemiddeldS is { } gem ? $"  ·  nog ongeveer {Duur(eigen * gem)}  ·  gemiddeld {Duur(gem)} per video" : "  ·  resttijd volgt na de eerste video");
    }

    /// <summary>Wat het snaarkeuze-model nu doet: hoe goed het laatste was, of de voortgang van een lopende training.</summary>
    private async Task ToonModelAsync()
    {
        ModelStatus model;
        try
        {
            model = await Tabservice.ModelAsync();
        }
        catch (Exception)
        {
            return;
        }

        var t = model.Training;
        if (t.Bezig)
        {
            _model.Text = $"Snaarkeuze-model trainen: {t.Stap}";
        }
        else if (!string.IsNullOrEmpty(t.Fout))
        {
            _model.Text = $"Trainen mislukt: {t.Fout}";
        }
        else if (model.Bestaat)
        {
            var i = model.Info;
            var na = i.Songs is { } songs ? $"model na {songs} songs" : "model";
            _model.Text = $"Snaarkeuze-{na}: {i.MetModel:P1} juiste snaar op {i.ControleVideos} controlevideo's (zonder model {i.ZonderModel:P1}), "
                          + $"getraind op {i.Videos} video's / {i.Noten} noten, {model.GetraindOp:dd-MM HH:mm}. Na elke 25 trainingssongs komt er vanzelf een nieuw model (Meting).";
        }
        else
        {
            _model.Text = "Nog geen snaarkeuze-model: het eerste wordt vanzelf getraind en gemeten na 25 trainingssongs.";
        }
    }

    private async Task VoegToeAsync()
    {
        var links = _links.Text.Split(['\r', '\n', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (links.Length == 0)
        {
            _toevoegStatus.Text = "Plak eerst een of meer YouTube-links (één per regel).";
            return;
        }

        _toevoegen.IsEnabled = false;
        _toevoegStatus.Text = "Links verwerken… (een playlist of kanaal uitvouwen kan even duren)";
        try
        {
            var a = await Tabservice.VoegLeerVideosToeAsync(links, _referenties);
            var tekst = _referenties ? $"{a.Nieuw} referentie(s) in de wachtrij gezet" : $"{a.Nieuw} video('s) in de wachtrij gezet";
            if (a.UitLijst > 0)
            {
                tekst += $", {a.UitLijst} uit de lijst als trainingssongs naar Leerdata";
            }

            if (a.AlAanwezig > 0)
            {
                tekst += $", {a.AlAanwezig} stond(en) er al";
            }

            if (a.Onbekend.Count > 0)
            {
                tekst += $", niet herkend: {string.Join(", ", a.Onbekend)}";
            }

            if (a.Gepauzeerd)
            {
                tekst += ". Leerdata staat op pauze: klik op Leerdata op Hervatten om te beginnen";
            }

            _toevoegStatus.Text = tekst + ".";
            _links.Text = "";
            App.AppLog.Schrijf("tabstudio", $"{(_referenties ? "Referenties" : "Leerdata")}: {a.Nieuw} video('s) toegevoegd");
            await VerversAsync();
        }
        catch (Exception fout)
        {
            _toevoegStatus.Text = $"Toevoegen mislukt: {fout.Message}";
        }
        finally
        {
            _toevoegen.IsEnabled = true;
        }
    }

    private async Task WisselPauzeAsync()
    {
        _pauze.IsEnabled = false;
        try
        {
            if (_gepauzeerd)
            {
                await Videokaartdeling.TabBegintAsync();
            }

            await Tabservice.ZetPauzeAsync(_referenties, pauze: !_gepauzeerd);
            App.AppLog.Schrijf("tabstudio", $"{(_referenties ? "Referenties" : "Leerdata")} {(_gepauzeerd ? "hervat" : "gepauzeerd")}");
            await VerversAsync();
        }
        catch (Exception fout)
        {
            _bezigStap.Text = $"Pauzeren/hervatten mislukt: {fout.Message}";
        }
        finally
        {
            _pauze.IsEnabled = true;
        }
    }

    private async Task WisselAfkeurAsync()
    {
        if (_lijst.Keuze is not { } video)
        {
            return;
        }

        try
        {
            await Tabservice.ZetAfgekeurdAsync(video.VideoId, !video.Afgekeurd);
            await VerversAsync();
        }
        catch (Exception fout)
        {
            _detailTitel.Text = $"Afkeuren mislukt: {fout.Message}";
        }
    }

    private async Task VerwijderAsync()
    {
        if (_lijst.Keuze is not { } video || XamlRoot is null)
        {
            return;
        }

        if (!await Onderdelen.BevestigAsync(XamlRoot, "Video verwijderen",
                $"\"{video.TitelOfId}\" helemaal verwijderen? De uitgelezen tab en de {video.LeerNoten} leervoorbeelden gaan weg. Dit kan niet ongedaan gemaakt worden."))
        {
            return;
        }

        try
        {
            if (!await Tabservice.VerwijderLeerVideoAsync(video.VideoId))
            {
                _detailTitel.Text = "Deze video wordt nu verwerkt - pauzeer eerst, dan kun je hem verwijderen.";
                return;
            }

            App.AppLog.Schrijf("tabstudio", $"Video verwijderd: {video.TitelOfId}");
            await VerversAsync();
        }
        catch (Exception fout)
        {
            _detailTitel.Text = $"Verwijderen mislukt: {fout.Message}";
        }
    }

    private static string Duur(double seconden)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconden));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours} u {t.Minutes} min"
             : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} min {t.Seconds} s"
             : $"{t.Seconds} s";
    }
}
