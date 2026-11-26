using System.Text.RegularExpressions;

namespace Jabasoft.Brug.App.Modules.AiStudio.Analyse;

/// <summary>Een geparseerd codevoorstel: welk bestand, en de volledige nieuwe inhoud ervoor.</summary>
public sealed record CodevoorstelResultaat(string RelatiefPad, string NieuweInhoud);

/// <summary>
/// Haalt een codevoorstel uit het ruwe antwoord van het model.
///
/// Het model levert de VOLLEDIGE nieuwe bestandsinhoud, geen unified diff:
/// een lokaal model is onbetrouwbaar in diff-hunk-wiskunde (regelnummers,
/// context-regels), een volledige vervanging voorkomt die hele foutklasse.
/// Het verschil wordt door het scherm zelf berekend (zie CodevoorstelScherm).
///
/// De afgesproken vorm:
/// <code>
/// ***BESTAND: pad/naar/bestand.cs***
/// ```csharp
/// volledige nieuwe inhoud
/// ```
/// </code>
///
/// Een klein model houdt zich daar vaak niet strak aan (twee sterretjes, kleine
/// letters, geen codeblok, alleen "csharp" op een regel), dus dit is met
/// opzet ruimer dan de afspraak - zie <see cref="Probeer"/>.
/// </summary>
public static partial class Codevoorstel
{
    private const string Hek = "```";

    /// <summary>
    /// Een kopregel: eventueel sterretjes/#/&gt;/hekjes ervoor, dan "bestand:"
    /// in welke schrijfwijze dan ook, dan het pad tot het einde van de regel.
    /// Vastgeklikt aan het begin van de regel, zodat een opmerking in de code
    /// ("// Bestand: x") er nooit voor kan doorgaan.
    /// </summary>
    [GeneratedRegex(@"^[ \t]*[*#>`_ \t]*bestand[ \t]*:[ \t]*(?<pad>[^\r\n]*)\r?$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex KopRegel();

    /// <summary>Taalnamen die een model als losse regel boven de code kan zetten in plaats van als codeblok.</summary>
    private static readonly HashSet<string> TaalNamen = new(StringComparer.OrdinalIgnoreCase)
    {
        "csharp", "cs", "c#", "xml", "xaml", "json", "csproj", "javascript", "js", "typescript", "ts",
        "html", "css", "sql", "powershell", "python", "yaml", "yml", "markdown", "md", "text",
    };

    /// <summary>
    /// Probeert het voorstel eruit te halen. <paramref name="verwachtPad"/> is
    /// het bestand waar de app om vroeg: laat het model de kop weg, dan is de
    /// inhoud van het codeblok voor dat bestand - maar alleen als er een
    /// codeblok is, anders wordt een gewoon tekstantwoord ("dat kan ik niet")
    /// voor bestandsinhoud aangezien.
    ///
    /// Lukt niets, dan null: het model heeft zich niet aan de afspraak
    /// gehouden, en het scherm toont het ruwe antwoord als fout in plaats van
    /// stil niets te doen.
    /// </summary>
    public static CodevoorstelResultaat? Probeer(string? ruw, string? verwachtPad = null)
    {
        if (string.IsNullOrWhiteSpace(ruw))
        {
            return null;
        }

        string pad;
        int begin;

        var kop = KopRegel().Match(ruw);

        if (kop.Success)
        {
            pad = kop.Groups["pad"].Value.Trim().Trim('*', '`', '_', ' ', '\t');

            if (pad.Length == 0)
            {
                return null;
            }

            begin = kop.Index + kop.Length;
        }
        else if (!string.IsNullOrWhiteSpace(verwachtPad) && ruw.Contains(Hek, StringComparison.Ordinal))
        {
            pad = verwachtPad;
            begin = 0;
        }
        else
        {
            return null;
        }

        var inhoud = HaalInhoud(ruw, begin);

        return inhoud is null ? null : new CodevoorstelResultaat(pad, inhoud);
    }

    /// <summary>
    /// De bestandsinhoud achter de kop. Accepteert meerdere vormen in plaats
    /// van alleen de nette:
    /// <list type="bullet">
    /// <item>een opening en een sluiting (```csharp ... ```) - de inhoud daartussen;</item>
    /// <item>alleen een opening (het antwoord is afgekapt) - alles erna;</item>
    /// <item>alleen een sluiting (de opening is vergeten) - alles ervoor;</item>
    /// <item>helemaal geen hekjes - de rest van het antwoord.</item>
    /// </list>
    /// Een losse taalnaam als eerste regel (het model liet de hekjes weg maar
    /// zette "csharp" erboven) valt weg. Is er niets over, dan null.
    /// </summary>
    private static string? HaalInhoud(string ruw, int begin)
    {
        var eerste = ruw.IndexOf(Hek, begin, StringComparison.Ordinal);
        string inhoud;

        if (eerste < 0)
        {
            inhoud = ruw[begin..];
        }
        else
        {
            var tweede = ruw.IndexOf(Hek, eerste + Hek.Length, StringComparison.Ordinal);
            var regelEinde = ruw.IndexOf('\n', eerste);

            if (tweede >= 0 && regelEinde >= 0 && regelEinde < tweede)
            {
                // Netjes: de regel met het hekje kan een taalnaam dragen
                // (```csharp) - de inhoud begint pas op de regel erna.
                inhoud = ruw[(regelEinde + 1)..tweede];
            }
            else if (regelEinde >= 0 && ruw[(regelEinde + 1)..].Trim().Length > 0)
            {
                // Alleen een opening met tekst erna: afgekapt antwoord.
                inhoud = ruw[(regelEinde + 1)..];
            }
            else
            {
                // Alleen een sluiting aan het eind: de opening ontbreekt.
                inhoud = ruw[begin..eerste];
            }
        }

        inhoud = inhoud.Trim('\r', '\n');

        var eersteRegelEinde = inhoud.IndexOf('\n');
        var eersteRegel = (eersteRegelEinde < 0 ? inhoud : inhoud[..eersteRegelEinde]).Trim();

        if (TaalNamen.Contains(eersteRegel))
        {
            inhoud = eersteRegelEinde < 0 ? string.Empty : inhoud[(eersteRegelEinde + 1)..].TrimStart('\r', '\n');
        }

        return inhoud.Length == 0 ? null : inhoud;
    }
}
