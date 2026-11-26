using System.Net.Http.Json;

namespace Jabasoft.Brug.App.Modules.TabStudio;

/// <summary>
/// Maakt zichtbaar wat TabStudio op de achtergrond doet: in het activiteitenblok een regel als een leervideo of
/// referentie klaar is of mislukt, en als het snaarkeuze-model begint of klaar is met trainen. Kijkt alleen als de
/// tabservice al draait (start hem nooit zelf), elke <see cref="Interval"/>.
/// </summary>
public static class Tabvolger
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    private static Dictionary<string, string>? _vorige;
    private static bool? _traindeVorige;
    private static bool _gestart;

    public static void Start()
    {
        if (_gestart)
        {
            return;
        }

        _gestart = true;
        _ = Task.Run(VolgAsync);
    }

    private static async Task VolgAsync()
    {
        using var klok = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await KijkAsync().ConfigureAwait(false);
            }
            catch (Exception fout)
            {
                App.AppLog.Schrijf("tabstudio", $"Volgen van de leerdata mislukt: {fout.Message}");
            }
        }
        while (await klok.WaitForNextTickAsync().ConfigureAwait(false));
    }

    private static async Task KijkAsync()
    {
        if (await Tabservice.LeerdataAlsHijDraaitAsync().ConfigureAwait(false) is not { } overzicht)
        {
            // Service gestopt: bij de volgende start opnieuw beginnen, zonder alles als nieuw te melden.
            _vorige = null;
            _traindeVorige = null;
            return;
        }

        var nu = overzicht.Videos.ToDictionary(v => v.VideoId, v => v.Status);
        if (_vorige is not null)
        {
            foreach (var video in overzicht.Videos)
            {
                if (_vorige.TryGetValue(video.VideoId, out var was) && was != video.Status)
                {
                    var soort = video.Meetstuk ? "Referentie" : "Leerdata";
                    if (video.Status == "klaar")
                    {
                        App.AppLog.Schrijf("tabstudio", video.Meetstuk
                            ? $"{soort} klaar: {video.TitelOfId} ({video.OcrNoten} noten in beeld)"
                            : $"{soort} klaar: {video.TitelOfId} ({video.LeerNoten} van {video.OcrNoten} noten bevestigd)");
                    }
                    else if (video.Status == "mislukt")
                    {
                        App.AppLog.Schrijf("tabstudio", $"{soort} mislukt: {video.TitelOfId} - {video.Foutmelding}");
                    }
                }
            }
        }

        _vorige = nu;

        try
        {
            using var http = new HttpClient { BaseAddress = new Uri(Tabservice.Adres), Timeout = TimeSpan.FromSeconds(5) };
            if (await http.GetFromJsonAsync<ModelStatus>("/model").ConfigureAwait(false) is { } model)
            {
                var traint = model.Training.Bezig;
                if (_traindeVorige is { } vorig && vorig != traint)
                {
                    App.AppLog.Schrijf("tabstudio", traint
                        ? "Snaarkeuze-model: training begonnen"
                        : !string.IsNullOrEmpty(model.Training.Fout)
                            ? $"Snaarkeuze-model: training mislukt - {model.Training.Fout}"
                            : $"Snaarkeuze-model klaar: {model.Info.MetModel:P1} juiste snaar (zonder model {model.Info.ZonderModel:P1})");
                }

                _traindeVorige = traint;
            }
        }
        catch (Exception)
        {
            // /model is niet nodig om de video's te volgen.
        }
    }
}
