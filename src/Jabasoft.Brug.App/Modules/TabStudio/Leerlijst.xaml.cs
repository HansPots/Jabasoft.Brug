using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Jabasoft.Brug.App.Modules.TabStudio;

/// <summary>De lijst van leer- of referentievideo's; zie Leerlijst.xaml.</summary>
public sealed partial class Leerlijst : UserControl
{
    private string _vingerafdruk = "";
    private bool _vullen;

    public Leerlijst()
    {
        InitializeComponent();
        Lijst.SelectionChanged += (_, _) =>
        {
            if (!_vullen)
            {
                Gekozen?.Invoke(Lijst.SelectedItem as LeerVideo);
            }
        };
    }

    /// <summary>De gebruiker koos een video (of niets meer).</summary>
    public event Action<LeerVideo?>? Gekozen;

    public LeerVideo? Keuze => Lijst.SelectedItem as LeerVideo;

    public int Aantal { get; private set; }

    /// <summary>
    /// Zet de video's in de lijst, mislukte onderaan; de keuze blijft staan. Alleen opnieuw opbouwen als er echt iets
    /// veranderde, anders springt de lijst bij elke peilronde terug naar boven.
    /// </summary>
    public void Zet(IReadOnlyList<LeerVideo> videos)
    {
        var volgorde = videos.Where(v => v.Status != "mislukt").Concat(videos.Where(v => v.Status == "mislukt")).ToList();
        var vingerafdruk = string.Join("|", volgorde.Select(v => $"{v.VideoId}:{v.Status}:{v.Afgekeurd}:{v.LeerNoten}:{v.Plek}:{(v.Status == "bezig" ? "" : v.Stap)}"));
        Aantal = volgorde.Count;
        if (vingerafdruk == _vingerafdruk)
        {
            return;
        }

        _vingerafdruk = vingerafdruk;
        var gekozen = Keuze?.VideoId;
        _vullen = true;
        Lijst.ItemsSource = volgorde;
        var opnieuw = volgorde.FirstOrDefault(v => v.VideoId == gekozen);
        Lijst.SelectedItem = opnieuw;
        _vullen = false;

        if (opnieuw is not null)
        {
            Lijst.ScrollIntoView(opnieuw);
        }

        // De keuze is van dezelfde video maar een nieuwe stand (bijvoorbeeld klaar geworden): ook melden.
        Gekozen?.Invoke(opnieuw);
    }

    /// <summary>Kleur van de tweede regel: mislukt in de accentkleur (binnen het LCARS-thema), de rest gedempt.</summary>
    public static Brush Kleur(string status) => Bouw.Kleur(status == "mislukt" ? "AccentBrush" : "TextMutedBrush");
}
