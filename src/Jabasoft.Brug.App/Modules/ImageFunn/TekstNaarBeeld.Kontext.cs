using System.Buffers.Binary;
using Jabasoft.Brug.App.Diensten;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// Het derde deel van Tekst naar beeld: het getoonde beeld bewerken met een opdracht ("make the car blue"), met
/// FLUX.1 Kontext dev via ComfyUI. Net als A14B loopt dat via de broker (werkstroom flux_kontext_bewerk), die de
/// videokaart vrijmaakt, ComfyUI start en daarna weer stopt. Anders dan bijsturen hoeft er geen prompt van het hele
/// beeld bij: Kontext houdt wat er staat en verandert alleen wat de opdracht zegt. Het resultaat wordt een nieuwe
/// versie in de sessie en een gewone opdracht in de uitvoermap van ImageFunn (zichtbaar in de galerij zodra de
/// beeldservice zijn lijst opnieuw inleest, bij zijn volgende start).
/// </summary>
public sealed partial class TekstNaarBeeld
{
    private const string KontextWerkstroom = "flux_kontext_bewerk";

    private readonly TextBox _kontextOpdracht = new()
    {
        Header = "Bewerk met een opdracht (FLUX Kontext via ComfyUI, liefst in het Engels)",
        PlaceholderText = "Bijvoorbeeld: make the car blue, keep everything else the same",
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        Height = 80,
    };

    private Button _kontextKnop = null!;
    private string? _kontextTaak;

    private StackPanel MaakKontextDeel()
    {
        _kontextKnop = Bouw.Knop("Bewerk met opdracht", async (_, _) => await BewerkMetOpdrachtAsync());
        ToolTipService.SetToolTip(_kontextKnop,
            "FLUX Kontext verandert alleen wat de opdracht zegt en houdt de rest van het beeld gelijk. Loopt via de broker naar ComfyUI " +
            "(zolang wachten andere AI-vragen). Zeg wat er moet veranderen en wat moet blijven, bijvoorbeeld 'change the background to a snowy forest, keep the car unchanged'.");
        return new StackPanel { Spacing = 12, Children = { Bouw.Kop("BEWERKEN MET EEN OPDRACHT"), _kontextOpdracht, _kontextKnop } };
    }

    private async Task BewerkMetOpdrachtAsync()
    {
        if (_bestand is null)
        {
            return;
        }

        var opdracht = _kontextOpdracht.Text.Trim();
        if (opdracht.Length == 0)
        {
            _status.Text = "Typ eerst wat er aan het beeld moet veranderen.";
            return;
        }

        if (!LeesSeed(out var seed))
        {
            return;
        }

        var bron = _bestand;
        var gebruikteSeed = seed ?? Random.Shared.Next(0, int.MaxValue);
        ZetBezig(true);
        _status.Text = "Opdracht naar de broker…";
        try
        {
            var taak = await ComfyApi.StartAsync(KontextWerkstroom, new Dictionary<string, object?>
            {
                ["bronbeeld"] = bron,
                ["prompt"] = opdracht,
                ["seed"] = gebruikteSeed,
            }, "Bewerken met opdracht (Kontext)");
            _kontextTaak = taak.Id;
            _stop.IsEnabled = true;
            App.AppLog.Schrijf("imagefunn", $"Bewerken met opdracht via ComfyUI (Kontext): {opdracht}");

            while (!taak.IsAfgelopen)
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
                taak = await ComfyApi.TaakAsync(taak.Id);
                _status.Text = taak.Status == "wachtend" ? "Wacht op de videokaart (zie Nu bezig)…" : $"ComfyUI: {taak.Stand}";
                _voortgang.Value = taak.Voortgang ?? 0;
            }

            if (!taak.IsKlaar || taak.Bestanden.FirstOrDefault(b => b.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) is not { } png)
            {
                _status.Text = taak.Status == "geannuleerd" ? "Gestopt." : $"Mislukt: {taak.Fout ?? "geen beeld ontvangen."}";
                App.AppLog.Schrijf("imagefunn", $"Bewerken via ComfyUI: {_status.Text}");
                return;
            }

            var prompt = _prompt ?? opdracht;
            var resultaat = ZetBeeldInGalerij(png, prompt, bron, gebruikteSeed);
            VoegVersieToe(resultaat.Bestand!, prompt, $"opdracht: {opdracht}", false);
            await ToonAsync(resultaat.Bestand!, prompt, resultaat);
            _kontextOpdracht.Text = "";
            _status.Text = $"Bewerkt met FLUX Kontext - seed {gebruikteSeed}. Het origineel staat bij Versies.";
            App.AppLog.Schrijf("imagefunn", "Bewerken via ComfyUI klaar");
        }
        catch (Exception fout)
        {
            _status.Text = $"Mislukt: {fout.Message}";
            App.AppLog.Schrijf("imagefunn", $"Bewerken via ComfyUI mislukt: {fout.Message}");
        }
        finally
        {
            _kontextTaak = null;
            _stop.IsEnabled = false;
            ZetBezig(false);
        }
    }

    /// <summary>
    /// Kopieert een ComfyUI-beeld naar de uitvoermap van ImageFunn als een gewone beeldopdracht (map met beeld.png en
    /// meta.json in de vorm van de beeldservice).
    /// </summary>
    private static BeeldJobStatus ZetBeeldInGalerij(string png, string prompt, string bron, int seed)
    {
        var id = Guid.NewGuid().ToString("N")[..12];
        var map = Path.Combine(Beeldservice.Uitvoermap, id);
        Directory.CreateDirectory(map);
        var bestand = Path.Combine(map, "beeld.png");
        File.Copy(png, bestand, overwrite: true);
        var (breedte, hoogte) = PngMaat(bestand);
        var nu = DateTimeOffset.UtcNow;
        var meta = new Dictionary<string, object?>
        {
            ["job_id"] = id,
            ["prompt"] = prompt,
            ["gemaakt_op"] = nu.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            ["status"] = "klaar",
            ["stap"] = "Klaar",
            ["voortgang"] = 1.0,
            ["bestand"] = bestand,
            ["breedte"] = breedte,
            ["hoogte"] = hoogte,
            ["stappen"] = 20,
            ["soort"] = "beeld",
            ["bron_beeld"] = bron,
            ["beeldmodel"] = "flux_kontext",
            ["seed"] = seed,
            ["fase"] = "",
            ["voorproef"] = null,
            ["voorproef_nr"] = 0,
            ["foutmelding"] = null,
        };
        File.WriteAllText(Path.Combine(map, "meta.json"), System.Text.Json.JsonSerializer.Serialize(meta));
        return new BeeldJobStatus
        {
            JobId = id,
            Prompt = prompt,
            GemaaktOp = nu,
            Status = "klaar",
            Stap = "Klaar",
            Voortgang = 1,
            Bestand = bestand,
            Breedte = breedte,
            Hoogte = hoogte,
            Seed = seed,
            Soort = "beeld",
            BronBeeld = bron,
            Beeldmodel = "flux_kontext",
        };
    }

    /// <summary>Breedte en hoogte uit de kop van een PNG (IHDR).</summary>
    private static (int Breedte, int Hoogte) PngMaat(string pad)
    {
        Span<byte> kop = stackalloc byte[24];
        using var stroom = File.OpenRead(pad);
        stroom.ReadExactly(kop);
        return ((int)BinaryPrimitives.ReadUInt32BigEndian(kop[16..20]), (int)BinaryPrimitives.ReadUInt32BigEndian(kop[20..24]));
    }
}
