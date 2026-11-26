namespace Jabasoft.Brug.App.Modules.TabStudio;

/// <summary>
/// Waar een <see cref="TabSpeler"/> zijn tab, geluid, video en verbeteringen vandaan haalt. Afspelen geeft een tab
/// uit de bibliotheek (<see cref="TaakTabbron"/>); Leerdata en Referenties krijgen later hun eigen bron. Zo heeft de
/// speler overal dezelfde mogelijkheden. Overgenomen uit de oude TabStudio-app (ITabBron).
/// </summary>
public interface ITabbron
{
    /// <summary>Om te zien of het nog dezelfde bron is (job-id of video-id).</summary>
    string Id { get; }

    /// <summary>True als het geluid meteen klaarstaat (bibliotheek); false als het pas bij Afspelen opgehaald wordt.</summary>
    bool GeluidMeteen { get; }

    /// <summary>De tab met de context voor de editor, en de lengte in seconden (0 = pas bekend als het geluid er is).</summary>
    Task<(TabResultaat Tab, double DuurS)> LaadAsync();

    /// <summary>De geluidsbestanden per spoor (origineel, guitar, drums, bass, piano, vocals, other).</summary>
    Task<Dictionary<string, string>> GeluidAsync(Action<string> meld);

    /// <summary>Het pad van de video, of null als er geen is.</summary>
    Task<string?> VideoPadAsync();

    /// <summary>De editor koos een andere snaar/fret; geeft de bijgewerkte tab.</summary>
    Task<TabResultaat?> CorrigeerAsync(Correctie correctie);

    /// <summary>De editor zette een tweede noot bij een noot; geeft de bijgewerkte tab.</summary>
    Task<TabResultaat?> NootErbijAsync(NootErbij noot);

    /// <summary>De editor haalde een noot weg; geeft de bijgewerkte tab.</summary>
    Task<TabResultaat?> NootWegAsync(NootWeg noot);
}

/// <summary>Een tab uit de bibliotheek: alles staat al klaar in de map van de taak.</summary>
public sealed class TaakTabbron(string jobId) : ITabbron
{
    /// <summary>Standaardstemming, laag naar hoog - zelfde als notes_to_tab.STEMMING.</summary>
    internal static readonly int[] Open = [40, 45, 50, 55, 59, 64];

    private TabResultaat? _resultaat;

    public string Id => jobId;

    public bool GeluidMeteen => true;

    public async Task<(TabResultaat Tab, double DuurS)> LaadAsync()
    {
        var status = await Tabservice.StatusAsync(jobId);
        _resultaat = Verwijderbaar(status.Resultaat) ?? throw new TabserviceFout("Deze tab is (nog) niet klaar.");
        return (_resultaat, 0);
    }

    public Task<Dictionary<string, string>> GeluidAsync(Action<string> meld) => Task.FromResult(_resultaat?.Bestanden ?? []);

    public Task<string?> VideoPadAsync() => Tabservice.VideoPadAsync(jobId);

    public async Task<TabResultaat?> CorrigeerAsync(Correctie correctie) =>
        _resultaat = Verwijderbaar((await Tabservice.CorrigeerAsync(jobId, correctie)).Resultaat);

    public async Task<TabResultaat?> NootErbijAsync(NootErbij noot) =>
        _resultaat = Verwijderbaar((await Tabservice.NootErbijAsync(jobId, noot)).Resultaat);

    public async Task<TabResultaat?> NootWegAsync(NootWeg noot) =>
        _resultaat = Verwijderbaar((await Tabservice.NootWegAsync(jobId, noot)).Resultaat);

    /// <summary>
    /// Elke noot in ExtraNoten, zodat de editor bij elke noot een verwijderknop toont: een verkeerd gehoorde noot moet
    /// weg kunnen (de service onthoudt dat in VerwijderdeNoten), anders kan een tab nooit volledig nagekeken worden.
    /// </summary>
    internal static TabResultaat? Verwijderbaar(TabResultaat? resultaat)
    {
        if (resultaat is null)
        {
            return null;
        }

        resultaat.ExtraNoten = resultaat.Kolommen
            .SelectMany(k => k.Snaren.Select((fret, s) => fret is { } f ? new NootPlek { Tijd = k.Tijd, Midi = Open[s] + f } : null))
            .OfType<NootPlek>()
            .ToList();
        return resultaat;
    }
}
