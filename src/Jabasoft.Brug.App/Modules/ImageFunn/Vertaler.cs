using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// Vertaalt Nederlandse tekst en ondertitels naar het Engels met het chatmodel uit Instellingen,
/// via de broker (zie <see cref="Taalvraag"/>). Voor ondertitels gaan de regels in blokken,
/// met de laatste vertaalde regels van het vorige blok als context: een ondertitelregel is vaak een halve zin
/// en zonder wat eraan voorafging klopt "je/u", "hij/zij" en het onderwerp niet. Tijdcodes blijven buiten het model.
/// </summary>
public static partial class Vertaler
{
    /// <summary>Hoeveel ondertitelregels er per vraag naar het model gaan.</summary>
    public const int BlokGrootte = 25;

    /// <summary>Hoeveel regels uit het vorige blok als context meegaan.</summary>
    public const int Contextregels = 6;

    private const string OndertitelInstructie =
        "You are a professional subtitle translator. Translate Dutch subtitles into natural, idiomatic English as spoken on screen. " +
        "You receive a JSON array of cues, each {\"id\": number, \"nl\": text}; a cue is often only part of a sentence, so use the neighbouring cues and the " +
        "given context to get meaning, tone, gender and who is speaking right. Dutch 'je/jij/u' all become 'you'. " +
        "Rules: translate every cue, never merge, split, drop or reorder cues, and keep each id. Keep it short enough to read on screen: at most two lines " +
        "of about 42 characters per cue (separate the lines with \\n only when the cue needs two). Keep speaker dashes ('- ') at the start of a line, " +
        "keep music notes and sound descriptions in square brackets (translate the text inside), and keep names, numbers and swearing as they are in tone. " +
        "The Dutch may come from automatic speech recognition and contain wrong words or missing punctuation; correct what the meaning makes obvious, " +
        "but never add information that is not there. {0}" +
        "Answer with ONLY a JSON array [{\"id\": number, \"en\": text}] with exactly one entry per input cue: no explanation, no code fences.";

    private const string TekstInstructie =
        "You are a professional translator. Translate the Dutch text into natural, idiomatic English. Keep the meaning, tone, paragraphs, line breaks " +
        "and any markdown or lists exactly as they are, and do not add or leave out anything. Dutch 'je/jij/u' all become 'you'. " +
        "The text may come from automatic speech recognition: correct obvious misheard words, but never add information. {0}" +
        "Answer with ONLY the English translation: no explanation, no quotes around it.";

    /// <summary>Wat er in een ondertitelbestand tijdens het vertalen gebeurde.</summary>
    public sealed record Ondertitelresultaat(IReadOnlyList<Ondertitelregel> Regels, IReadOnlyList<int> Niet, string Model);

    /// <summary>
    /// Vertaalt alle regels. <paramref name="voortgang"/> krijgt (klaar, totaal). Een regel die het model na een
    /// tweede poging nog niet teruggaf, blijft Nederlands staan en staat in <see cref="Ondertitelresultaat.Niet"/>.
    /// Een fout van de broker of het model stopt het geheel: dan is er geen halve uitkomst.
    /// </summary>
    public static async Task<(Ondertitelresultaat? Uitkomst, string? Fout)> VertaalOndertitelsAsync(
        IReadOnlyList<Ondertitelregel> regels,
        string woordenlijst,
        bool verdeelRegels,
        Action<int, int> voortgang,
        CancellationToken stop,
        string? taalmodel = null)
    {
        var instructie = OndertitelInstructie.Replace("{0}", Woordenlijst(woordenlijst));
        var vertaald = new Dictionary<int, string>();
        var niet = new List<int>();
        var model = "";

        voortgang(0, regels.Count);
        for (var begin = 0; begin < regels.Count; begin += BlokGrootte)
        {
            stop.ThrowIfCancellationRequested();
            var blok = regels.Skip(begin).Take(BlokGrootte).ToList();

            // Context: de laatste regels van het vorige blok, Nederlands met hun vertaling.
            var context = regels.Skip(Math.Max(0, begin - Contextregels)).Take(Math.Min(Contextregels, begin))
                .Where(r => vertaald.ContainsKey(r.Nummer))
                .Select(r => new JsonObject { ["id"] = r.Nummer, ["nl"] = r.Tekst, ["en"] = vertaald[r.Nummer] })
                .ToList();

            var ontbreekt = blok;
            for (var poging = 0; poging < 2 && ontbreekt.Count > 0; poging++)
            {
                var (antwoord, fout, gebruikt) = await VraagBlokAsync(instructie, ontbreekt, context, stop, taalmodel).ConfigureAwait(false);
                if (fout is not null)
                {
                    return (null, fout);
                }

                model = gebruikt;
                foreach (var (id, tekst) in antwoord)
                {
                    vertaald[id] = tekst;
                }

                ontbreekt = blok.Where(r => !vertaald.ContainsKey(r.Nummer)).ToList();
            }

            niet.AddRange(ontbreekt.Select(r => r.Nummer));
            voortgang(Math.Min(begin + BlokGrootte, regels.Count), regels.Count);
        }

        var uit = regels.Select(r =>
        {
            if (!vertaald.TryGetValue(r.Nummer, out var en) || string.IsNullOrWhiteSpace(en))
            {
                return r;
            }

            en = en.Replace("\\n", "\n").Trim();
            return r with { Tekst = verdeelRegels ? Ondertitels.Verdeel(en) : en };
        }).ToList();
        return (new Ondertitelresultaat(uit, niet, model), null);
    }

    private static async Task<(Dictionary<int, string> Antwoord, string? Fout, string Model)> VraagBlokAsync(
        string instructie, IReadOnlyList<Ondertitelregel> blok, IReadOnlyList<JsonObject> context, CancellationToken stop, string? taalmodel)
    {
        var invoer = new JsonArray(blok.Select(r => (JsonNode)new JsonObject { ["id"] = r.Nummer, ["nl"] = r.Tekst }).ToArray());
        var vraag = new StringBuilder();
        if (context.Count > 0)
        {
            vraag.AppendLine("Context (already translated, do NOT translate again):")
                 .AppendLine(new JsonArray(context.Select(c => (JsonNode)c.DeepClone()).ToArray()).ToJsonString(Json))
                 .AppendLine();
        }

        vraag.AppendLine("Translate these cues:").Append(invoer.ToJsonString(Json));

        var (tekst, fout, model) = await Taalvraag.VraagAsync(
            "chatModel",
            [new("system", instructie), new("user", vraag.ToString())],
            "Vertalen (ondertitels)",
            temperatuur: 0.2,
            limiet: TimeSpan.FromMinutes(10),
            stop: stop,
            model: taalmodel).ConfigureAwait(false);

        if (tekst is null)
        {
            return ([], fout ?? "Het model gaf geen antwoord.", model);
        }

        return (LeesAntwoord(tekst, blok.Select(r => r.Nummer).ToHashSet()), null, model);
    }

    /// <summary>
    /// Haalt [{id, en}] uit het antwoord, ook als het model er een codeblok of een zin omheen zet.
    /// Alleen ids die gevraagd zijn tellen mee; een lege vertaling telt niet.
    /// </summary>
    internal static Dictionary<int, string> LeesAntwoord(string antwoord, ISet<int> gevraagd)
    {
        var uit = new Dictionary<int, string>();
        var begin = antwoord.IndexOf('[');
        var einde = antwoord.LastIndexOf(']');
        if (begin < 0 || einde <= begin)
        {
            return uit;
        }

        JsonNode? knoop;
        try
        {
            knoop = JsonNode.Parse(antwoord[begin..(einde + 1)]);
        }
        catch (JsonException)
        {
            return uit;
        }

        if (knoop is not JsonArray lijst)
        {
            return uit;
        }

        foreach (var item in lijst.OfType<JsonObject>())
        {
            var id = item["id"] is JsonValue v && v.TryGetValue<int>(out var i) ? i
                : int.TryParse(item["id"]?.ToString(), out var s) ? s : -1;
            var en = item["en"]?.ToString();
            if (gevraagd.Contains(id) && !string.IsNullOrWhiteSpace(en))
            {
                uit[id] = en;
            }
        }

        return uit;
    }

    /// <summary>Vertaalt gewone tekst, in stukken langs de alinea's zodat een lange tekst niet in een keer hoeft.</summary>
    public static async Task<(string? Tekst, string? Fout, string Model)> VertaalTekstAsync(
        string tekst, string woordenlijst, Action<int, int> voortgang, CancellationToken stop, string? taalmodel = null)
    {
        var instructie = TekstInstructie.Replace("{0}", Woordenlijst(woordenlijst));
        var stukken = Knip(tekst.Replace("\r\n", "\n"), 2500);
        var uit = new List<string>();
        var model = "";
        voortgang(0, stukken.Count);
        foreach (var stuk in stukken)
        {
            stop.ThrowIfCancellationRequested();
            var (antwoord, fout, gebruikt) = await Taalvraag.VraagAsync(
                "chatModel",
                [new("system", instructie), new("user", stuk)],
                "Vertalen (tekst)",
                temperatuur: 0.2,
                limiet: TimeSpan.FromMinutes(10),
                stop: stop,
                model: taalmodel).ConfigureAwait(false);
            if (antwoord is null)
            {
                return (null, fout ?? "Het model gaf geen antwoord.", gebruikt);
            }

            model = gebruikt;
            uit.Add(antwoord.Trim());
            voortgang(uit.Count, stukken.Count);
        }

        return (string.Join("\n\n", uit), null, model);
    }

    /// <summary>Knipt op lege regels (alinea's) in stukken van ongeveer <paramref name="max"/> tekens; een te lange alinea op een zinseinde.</summary>
    internal static List<string> Knip(string tekst, int max)
    {
        var stukken = new List<string>();
        var huidig = new StringBuilder();
        foreach (var alinea in Regex.Split(tekst.Trim(), @"\n\s*\n").SelectMany(a => a.Length > max ? KnipZinnen(a, max) : [a]))
        {
            if (huidig.Length > 0 && huidig.Length + alinea.Length > max)
            {
                stukken.Add(huidig.ToString());
                huidig.Clear();
            }

            huidig.Append(huidig.Length > 0 ? "\n\n" : "").Append(alinea);
        }

        if (huidig.Length > 0)
        {
            stukken.Add(huidig.ToString());
        }

        return stukken;
    }

    private static IEnumerable<string> KnipZinnen(string alinea, int max)
    {
        var huidig = new StringBuilder();
        foreach (var zin in ZinEinde().Split(alinea))
        {
            if (huidig.Length > 0 && huidig.Length + zin.Length > max)
            {
                yield return huidig.ToString();
                huidig.Clear();
            }

            huidig.Append(huidig.Length > 0 ? " " : "").Append(zin);
        }

        if (huidig.Length > 0)
        {
            yield return huidig.ToString();
        }
    }

    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex ZinEinde();

    private static string Woordenlijst(string lijst) =>
        string.IsNullOrWhiteSpace(lijst)
            ? ""
            : "Use these translations for names and terms (one per line, 'Dutch = English'): " + lijst.Trim().Replace("\r", "").Replace("\n", "; ") + ". ";

    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}
