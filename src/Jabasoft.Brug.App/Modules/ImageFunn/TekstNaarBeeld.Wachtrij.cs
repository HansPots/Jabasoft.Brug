using Jabasoft.Brug.App.Layout;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// Het wachtrijdeel van Tekst naar beeld: beeldmodellen aanvinken (elk aangevinkt model maakt een beeld van de
/// opdracht) en de opdracht in de wachtrij zetten. De wachtrij zelf is <see cref="Beeldwachtrij"/> en staat op een
/// eigen pagina (<see cref="WachtrijScherm"/>). Alles wat je maakt gaat via de wachtrij, ook één beeld met één model.
/// </summary>
public sealed partial class TekstNaarBeeld : IOntvangtBeeld
{
    private const string VoorkeurModellen = "ImageFunn.Beeldmodellen";

    private readonly List<CheckBox> _modelVinkjes = [];

    /// <summary>Wordt bij elk getoond beeld één hoger: zo zie je of je tijdens het wachten zelf een ander beeld hebt gekozen.</summary>
    private int _toonTeller;

    private int _toonTellerBijToevoegen;
    private bool _bezig;

    // ---------------------------------------------------------------- modellen aanvinken

    private StackPanel MaakModelKeuze()
    {
        var bewaard = Voorkeuren.Lees(VoorkeurModellen)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet();
        if (!bewaard.Overlaps(Beeldmodellen.Select(m => m.Tag)))
        {
            bewaard = [Voorkeuren.Lees(Beeldservice.VoorkeurBeeldmodel, "realvis")];
        }

        var raster = Bouw.Kolommen(2, 4);
        for (var i = 0; i < Beeldmodellen.Length; i++)
        {
            var (tag, naam) = Beeldmodellen[i];
            var vinkje = new CheckBox
            {
                Tag = tag,
                IsChecked = bewaard.Contains(tag),
                MinWidth = 0,
                Content = new TextBlock { Text = naam, TextWrapping = TextWrapping.Wrap },
            };
            vinkje.Checked += (_, _) => ModelKeuzeGewijzigd();
            vinkje.Unchecked += (_, _) => ModelKeuzeGewijzigd();
            _modelVinkjes.Add(vinkje);
            Bouw.Zet(raster, vinkje, i / 2, i % 2);
        }

        return new StackPanel
        {
            Spacing = 4,
            Children =
            {
                Bouw.Tekst("Beeldmodellen - vink er een of meer aan; elk aangevinkt model maakt een beeld van deze opdracht", "LabelStijl", true),
                raster,
            },
        };
    }

    private void ModelKeuzeGewijzigd()
    {
        Voorkeuren.Bewaar(VoorkeurModellen, string.Join(",", GekozenModellen()));
        ZetTip();
    }

    /// <summary>De aangevinkte modellen, in de volgorde van de lijst.</summary>
    private List<string> GekozenModellen() =>
        _modelVinkjes.Where(v => v.IsChecked == true).Select(v => (string)v.Tag).ToList();

    /// <summary>Het eerste aangevinkte model: voor wat maar één model kan gebruiken (verbeteren van de prompt, bijsturen).</summary>
    private string EersteModel() => GekozenModellen().FirstOrDefault() ?? "realvis";

    // ---------------------------------------------------------------- opdracht in de wachtrij

    /// <summary>Zet de opdracht (omschrijving met stijltekst, negatief, formaat, seed) voor elk aangevinkt model in de wachtrij.</summary>
    private void ZetInWachtrij()
    {
        var tekst = _omschrijving.Text.Trim();
        if (tekst.Length == 0)
        {
            _status.Text = "Typ eerst een omschrijving van het beeld.";
            return;
        }

        var modellen = GekozenModellen();
        if (modellen.Count == 0)
        {
            _status.Text = "Vink minstens één beeldmodel aan.";
            return;
        }

        if (!LeesSeed(out var seed))
        {
            return;
        }

        // De omschrijving zoals je hem typte, met het vak Stijltekst erachter: niets vertaald. Een lege seed wordt één
        // vaste seed voor de hele opdracht, gedeeld door alle modellen, zodat ze eerlijk te vergelijken zijn.
        var prompt = Beeldstijl.Samen(tekst, _stijltekst.Text);
        var formaat = Onderdelen.Gekozen(_formaat).Split('x');
        var gebruikteSeed = seed ?? Random.Shared.Next(0, int.MaxValue);

        _toonTellerBijToevoegen = _toonTeller;
        Beeldwachtrij.VoegToe(prompt, _negatief.Text.Trim(), int.Parse(formaat[0], Bouw.Nl), int.Parse(formaat[1], Bouw.Nl), gebruikteSeed, modellen);
        _status.Text = (modellen.Count == 1
            ? $"In de wachtrij gezet - seed {gebruikteSeed}."
            : $"In de wachtrij gezet voor {modellen.Count} modellen - seed {gebruikteSeed}.")
            + " Volg hem bij ImageFunn › Wachtrij.";
    }

    /// <summary>Het scherm opent en wil een beeld tonen (bijvoorbeeld uit de wachtrij): groot in beeld, met zijn prompt.</summary>
    public async Task OntvangAsync(string pad)
    {
        BeeldJobStatus? taak = null;
        try
        {
            taak = (await Beeldservice.LijstAsync("beeld")).FirstOrDefault(t => string.Equals(t.Bestand, pad, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception)
        {
            // Zonder de lijst toont het beeld zonder zijn gegevens.
        }

        await ToonAsync(pad, taak?.Prompt ?? "", taak);
    }

    /// <summary>Volgt de wachtrij zolang dit scherm zichtbaar is: de galerij ververst en het laatste beeld komt zo nodig groot in beeld.</summary>
    private void KoppelWachtrij()
    {
        Loaded += (_, _) => Beeldwachtrij.TaakKlaar += WachtrijTaakKlaar;
        Unloaded += (_, _) => Beeldwachtrij.TaakKlaar -= WachtrijTaakKlaar;
    }

    /// <summary>Een beeld uit de wachtrij is klaar: de galerij ververst, en het laatste beeld komt groot in beeld als je intussen niets anders koos.</summary>
    private async void WachtrijTaakKlaar(WachtrijOpdracht opdracht, WachtrijTaak taak, bool wachtrijLeeg)
    {
        if (opdracht.Soort != WachtrijOpdracht.Beeld)
        {
            return;
        }

        try
        {
            await VerversAsync();
            if (wachtrijLeeg && !_bezig && _toonTeller == _toonTellerBijToevoegen && taak.Bestand is not null)
            {
                await ToonAsync(taak.Bestand, opdracht.Prompt);
            }
        }
        catch (Exception fout)
        {
            App.AppLog.Schrijf("imagefunn", $"Wachtrij: resultaat tonen mislukt ({fout.Message})");
        }
    }
}
