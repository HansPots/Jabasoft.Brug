using Jabasoft.Brug.App.Diensten;
using Jabasoft.Brug.App.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// Een keuzelijst met het taalmodel voor een scherm: "Standaard" (het chatmodel uit Instellingen) of een van de
/// modellen op de AI-server. De keuze wordt per scherm onthouden. De lijst komt asynchroon binnen zodra het scherm
/// open is (en elke keer dat het weer in beeld komt, zodat een net geladen model er staat); tot dan staat alleen
/// "Standaard" en het eerder gekozen model erin. Embedding- en beeldmodellen staan er niet bij.
/// </summary>
public static class Modelkeuze
{
    private const string Standaard = "Standaard (chatmodel uit Instellingen)";

    /// <param name="sleutel">Voorkeur waarin de keuze wordt onthouden, bijvoorbeeld "ImageFunn.Vertalen.Model".</param>
    public static ComboBox Maak(string sleutel)
    {
        var keuze = new ComboBox { Header = "Taalmodel", HorizontalAlignment = HorizontalAlignment.Stretch };
        keuze.Items.Add(new ComboBoxItem { Content = Standaard, Tag = "" });
        keuze.SelectedIndex = 0;

        var opgeslagen = Voorkeuren.Lees(sleutel);
        if (opgeslagen.Length > 0)
        {
            var item = new ComboBoxItem { Content = opgeslagen, Tag = opgeslagen };
            keuze.Items.Add(item);
            keuze.SelectedItem = item;
        }

        // Tag = true terwijl de lijst wordt ververst: dan is een wijziging van de keuze geen keuze van de gebruiker.
        keuze.SelectionChanged += (_, _) =>
        {
            if (keuze.Tag is not true && keuze.SelectedItem is ComboBoxItem gekozen)
            {
                Voorkeuren.Bewaar(sleutel, gekozen.Tag as string ?? "");
            }
        };
        keuze.Loaded += async (_, _) => await VulAsync(keuze);
        ToolTipService.SetToolTip(keuze, "Welk taalmodel dit scherm gebruikt. Standaard is het chatmodel dat bij Instellingen staat.");
        return keuze;
    }

    /// <summary>Het gekozen model, of null voor het standaardmodel.</summary>
    public static string? Gekozen(ComboBox keuze) =>
        keuze.SelectedItem is ComboBoxItem { Tag: string tag } && tag.Length > 0 ? tag : null;

    private static async Task VulAsync(ComboBox keuze)
    {
        var lijst = await BrokerApi.ServerModellenAsync();
        if (lijst.Waarde?.Models is not { } modellen)
        {
            return; // broker of AI-server niet bereikbaar: de lijst blijft zoals hij was
        }

        var huidig = Gekozen(keuze);
        keuze.Tag = true;
        try
        {
            keuze.Items.Clear();
            keuze.Items.Add(new ComboBoxItem { Content = Standaard, Tag = "" });
            var namen = modellen
                .Where(m => !EenAnderSoort(m))
                .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (huidig is not null && !namen.Contains(huidig))
            {
                namen.Add(huidig); // een model dat nu niet geladen/zichtbaar is, blijft gekozen
            }

            foreach (var naam in namen)
            {
                keuze.Items.Add(new ComboBoxItem { Content = naam, Tag = naam });
            }

            keuze.SelectedItem = keuze.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as string) == (huidig ?? ""))
                ?? keuze.Items[0];
        }
        finally
        {
            keuze.Tag = null;
        }
    }

    /// <summary>Embeddingmodellen en beeldmodellen (flux, sdxl, juggernaut) schrijven geen tekst.</summary>
    private static bool EenAnderSoort(string model) =>
        model.Contains("embed", StringComparison.OrdinalIgnoreCase)
        || model.Contains("flux", StringComparison.OrdinalIgnoreCase)
        || model.Contains("sdxl", StringComparison.OrdinalIgnoreCase)
        || model.Contains("juggernaut", StringComparison.OrdinalIgnoreCase);
}
