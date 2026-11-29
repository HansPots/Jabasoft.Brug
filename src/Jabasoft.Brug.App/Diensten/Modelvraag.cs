using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Jabasoft.Brug.App.Diensten;

/// <summary>
/// Een vraag aan een taalmodel via de broker (/api/chat/stream), voor alle modules: altijd via de stroomroute (de
/// enige die afbeeldingen meegeeft), met het antwoord stukje voor stukje (<c>live</c>) en de tokens van de server.
/// Welk model: het model dat in de broker voor de taak staat (chatModel, codeModel, controleModel, beeldModel) op de
/// actieve server; een lege taak valt terug op het chatmodel. Denkblokken (&lt;think&gt;) gaan eruit.
/// </summary>
public static partial class Modelvraag
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Een bericht: rol (system, user, assistant), tekst, en eventueel afbeeldingen (base64).</summary>
    public sealed record Bericht(string Role, string Content, IReadOnlyList<string>? Images = null);

    /// <summary>Welke server en welk model een vraag krijgt.</summary>
    public sealed record Keuze(string Provider, string ServerUrl, string Model);

    /// <summary>De uitkomst: het schone antwoord of een fout die zo op het scherm kan, plus het model en de tokens.</summary>
    public sealed record Uitkomst(string? Antwoord, string? Fout, string Model, long PromptTokens, long AntwoordTokens)
    {
        public long Tokens => PromptTokens + AntwoordTokens;
    }

    /// <summary>
    /// Het model voor <paramref name="taak"/> (bijvoorbeeld "codeModel") op de actieve server; is dat leeg en
    /// <paramref name="terugvalOpChat"/>, dan het chatmodel. Null met een reden als er geen is.
    /// </summary>
    public static async Task<(Keuze? Keuze, string? Fout)> KiesAsync(string taak, bool terugvalOpChat = true)
    {
        var instellingen = await BrokerApi.InstellingenAsync().ConfigureAwait(false);
        if (instellingen.Waarde is not { } geheel)
        {
            return (null, $"De broker is niet bereikbaar ({instellingen.Fout}).");
        }

        var provider = geheel["provider"]?.GetValue<string>() ?? "LmStudio";
        var sectie = geheel[provider == "Ollama" ? "ollama" : "lmStudio"] as JsonObject;
        var url = sectie?["url"]?.GetValue<string>() ?? "";
        var model = sectie?[taak]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(model) && terugvalOpChat && taak != "chatModel")
        {
            model = sectie?["chatModel"]?.GetValue<string>();
        }

        return string.IsNullOrWhiteSpace(model)
            ? (null, "Er is geen model voor deze taak ingesteld (Instellingen).")
            : (new Keuze(provider, url, model), null);
    }

    /// <summary>Een getal uit de broker-instellingen (bijvoorbeeld maxContextRondes), of de standaard.</summary>
    public static async Task<double> InstellingAsync(string sleutel, double standaard)
    {
        var instellingen = await BrokerApi.InstellingenAsync().ConfigureAwait(false);
        return instellingen.Waarde?[sleutel] is JsonValue waarde && waarde.TryGetValue<double>(out var getal) ? getal : standaard;
    }

    /// <summary>
    /// Stelt de vraag. <paramref name="live"/> krijgt telkens de tekst tot nu toe (zonder denkblokken), terwijl het
    /// antwoord binnenkomt. Een fout komt terug als <see cref="Uitkomst.Fout"/>, nooit als uitzondering. Handelt een
    /// gesprek met een <see cref="Modellog"/> deze vraag af, dan komt hij daar in: berichten, ruw antwoord, tokens.
    /// </summary>
    public static async Task<Uitkomst> VraagAsync(
        Keuze keuze,
        IReadOnlyList<Bericht> berichten,
        string applicatie,
        string onderdeel,
        Action<string>? live = null,
        double? temperatuur = null,
        TimeSpan? limiet = null,
        CancellationToken stop = default)
    {
        var log = Modellog.Huidig;
        var begin = DateTime.Now;
        var klok = System.Diagnostics.Stopwatch.StartNew();
        var ruw = new StringBuilder();
        var uitkomst = await StelAsync(keuze, berichten, applicatie, onderdeel, live, temperatuur, limiet, ruw, stop).ConfigureAwait(false);
        log?.Voeg(new Modellogregel(begin, onderdeel, keuze.Model, berichten, ruw.ToString(), uitkomst.Fout,
            uitkomst.PromptTokens, uitkomst.AntwoordTokens, klok.Elapsed));
        return uitkomst;
    }

    private static async Task<Uitkomst> StelAsync(
        Keuze keuze,
        IReadOnlyList<Bericht> berichten,
        string applicatie,
        string onderdeel,
        Action<string>? live,
        double? temperatuur,
        TimeSpan? limiet,
        StringBuilder tekst,
        CancellationToken stop)
    {
        using var tijd = CancellationTokenSource.CreateLinkedTokenSource(stop);
        tijd.CancelAfter(limiet ?? TimeSpan.FromMinutes(10));

        long prompt = 0, antwoordTokens = 0;
        try
        {
            using var vraag = new HttpRequestMessage(HttpMethod.Post, $"{BrokerApi.BasisUrl}/api/chat/stream")
            {
                Content = JsonContent.Create(new
                {
                    provider = keuze.Provider,
                    serverUrl = keuze.ServerUrl,
                    model = keuze.Model,
                    messages = berichten,
                    application = applicatie,
                    temperature = temperatuur,
                    onderdeel,
                }, options: Json),
            };

            using var antwoord = await Http.SendAsync(vraag, HttpCompletionOption.ResponseHeadersRead, tijd.Token).ConfigureAwait(false);
            if (!antwoord.IsSuccessStatusCode)
            {
                return new Uitkomst(null, $"De broker gaf {(int)antwoord.StatusCode}.", keuze.Model, 0, 0);
            }

            using var lezer = new StreamReader(await antwoord.Content.ReadAsStreamAsync(tijd.Token).ConfigureAwait(false));
            while (await lezer.ReadLineAsync(tijd.Token).ConfigureAwait(false) is { } regel)
            {
                if (regel.Length == 0)
                {
                    continue;
                }

                var stukje = JsonNode.Parse(regel);
                if (stukje?["errorMessage"]?.GetValue<string>() is { Length: > 0 } fout)
                {
                    return new Uitkomst(null, fout, keuze.Model, prompt, antwoordTokens);
                }

                if (stukje?["thinking"]?.GetValue<bool>() != true && stukje?["text"]?.GetValue<string>() is { Length: > 0 } stuk)
                {
                    tekst.Append(stuk);
                    live?.Invoke(TijdensStromen(tekst.ToString()));
                }

                if (stukje?["done"]?.GetValue<bool>() == true)
                {
                    prompt = stukje["promptTokens"]?.GetValue<long>() ?? 0;
                    antwoordTokens = stukje["completionTokens"]?.GetValue<long>() ?? 0;
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            return new Uitkomst(null, "Het model deed er te lang over.", keuze.Model, prompt, antwoordTokens);
        }
        catch (OperationCanceledException)
        {
            return new Uitkomst(null, "Gestopt.", keuze.Model, prompt, antwoordTokens);
        }
        catch (Exception fout) when (fout is HttpRequestException or IOException or JsonException)
        {
            return new Uitkomst(null, $"Kon de broker niet bereiken: {fout.Message}", keuze.Model, prompt, antwoordTokens);
        }

        var schoon = ZonderDenken(tekst.ToString());
        return schoon.Length == 0
            ? new Uitkomst(null, "Het model gaf geen antwoord.", keuze.Model, prompt, antwoordTokens)
            : new Uitkomst(schoon, null, keuze.Model, prompt, antwoordTokens);
    }

    /// <summary>Haalt &lt;think&gt;…&lt;/think&gt;-blokken weg (ook een losse sluittag zonder opening).</summary>
    public static string ZonderDenken(string antwoord)
    {
        var schoon = HeleBlokken().Replace(antwoord, string.Empty);
        if (!schoon.Contains("<think", StringComparison.OrdinalIgnoreCase))
        {
            schoon = LosseSluittag().Replace(schoon, string.Empty);
        }

        schoon = schoon.Trim();
        return schoon.Length == 0 ? antwoord.Trim() : schoon;
    }

    /// <summary>Tijdens het stromen: een denkblok dat nog open staat, nog niet tonen.</summary>
    private static string TijdensStromen(string ruw)
    {
        var schoon = HeleBlokken().Replace(ruw, string.Empty);
        var open = schoon.IndexOf("<think", StringComparison.OrdinalIgnoreCase);
        return (open >= 0 ? schoon[..open] : schoon).TrimStart();
    }

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex HeleBlokken();

    [GeneratedRegex(@"^.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex LosseSluittag();
}
