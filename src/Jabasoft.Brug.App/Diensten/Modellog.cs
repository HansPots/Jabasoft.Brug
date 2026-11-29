namespace Jabasoft.Brug.App.Diensten;

/// <summary>Eén vraag aan een model: wat er heen ging, wat er terugkwam, en wat het kostte.</summary>
public sealed record Modellogregel(
    DateTime Tijd,
    string Onderdeel,
    string Model,
    IReadOnlyList<Modelvraag.Bericht> Verzonden,
    string Antwoord,
    string? Fout,
    long PromptTokens,
    long AntwoordTokens,
    TimeSpan Duur);

/// <summary>
/// Het log van wat er naar en van het model ging, zoals de LOG-knop in de oude AI Studio. Een gesprek (zie
/// Gespreksvak) zet zijn log klaar met <see cref="Volg"/> zolang het een vraag afhandelt; elke
/// <see cref="Modelvraag.VraagAsync"/> daarbinnen, ook tussenstappen (vraagsoort, extra context-rondes, de
/// controlevraag, een codevoorstel), komt er dan vanzelf in. Dat werkt via een AsyncLocal: het log reist mee met
/// de await's, zonder dat elke aanroep het hoeft door te geven. Alleen in het geheugen, per gesprek.
/// </summary>
public sealed class Modellog
{
    private static readonly AsyncLocal<Modellog?> Actief = new();

    private readonly Lock _slot = new();
    private readonly List<Modellogregel> _regels = [];

    /// <summary>Er kwam een regel bij (kan op elke draad gebeuren).</summary>
    public event EventHandler<Modellogregel>? Toegevoegd;

    /// <summary>Het log is leeggemaakt.</summary>
    public event EventHandler? Gewist;

    /// <summary>Het log van het gesprek dat nu (in deze asynchrone stroom) een vraag afhandelt, of null.</summary>
    internal static Modellog? Huidig => Actief.Value;

    public IReadOnlyList<Modellogregel> Regels
    {
        get
        {
            lock (_slot)
            {
                return [.. _regels];
            }
        }
    }

    /// <summary>Alles wat binnen deze scope aan een model gevraagd wordt, komt in <paramref name="log"/>.</summary>
    public static IDisposable Volg(Modellog log)
    {
        var vorige = Actief.Value;
        Actief.Value = log;
        return new Terugzetter(() => Actief.Value = vorige);
    }

    internal void Voeg(Modellogregel regel)
    {
        lock (_slot)
        {
            _regels.Add(regel);
        }

        Toegevoegd?.Invoke(this, regel);
    }

    public void Wis()
    {
        lock (_slot)
        {
            _regels.Clear();
        }

        Gewist?.Invoke(this, EventArgs.Empty);
    }

    private sealed class Terugzetter(Action terug) : IDisposable
    {
        public void Dispose() => terug();
    }
}
