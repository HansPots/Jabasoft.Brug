using Jabasoft.Brug.App.Diensten;
using Jabasoft.Brug.App.Layout;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>
/// Wat er naar en van het model ging bij een gesprek (zie <see cref="Modellog"/>), zoals het logpaneel van de oude
/// AI Studio: per vraag een kop (tijd, onderdeel, model, tokens, duur), en ingeklapt elk verzonden bericht en het
/// ruwe antwoord, selecteerbaar om te kopiëren. De inhoud van een bericht wordt pas opgebouwd als je hem openklapt:
/// een bericht met een heel bestand als context zou anders het scherm traag maken.
/// </summary>
public sealed class Logpaneel : UserControl
{
    /// <summary>Langer dan dit wordt een bericht afgekapt op het scherm (de rest staat er wel in het log).</summary>
    private const int MaxTekens = 200_000;

    private readonly StackPanel _lijst = new() { Spacing = 8 };
    private readonly TextBlock _stand = Bouw.Melding("");
    private readonly ScrollViewer _rol;
    private Modellog? _log;

    public Logpaneel()
    {
        var wis = Bouw.Knop("Wissen", (_, _) => _log?.Wis(), "TextMutedBrush");
        var kop = new Grid { ColumnSpacing = 12 };
        kop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        kop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _stand.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(wis, 1);
        kop.Children.Add(_stand);
        kop.Children.Add(wis);
        _rol = Blokkenraster.Rol(_lijst);
        Content = Blokkenraster.Vul((kop, false), (_rol, true));
        Unloaded += (_, _) => Ontkoppel();
        Loaded += (_, _) => Koppel();
        Teken();
    }

    /// <summary>Toont het log van dit gesprek (en volgt het: nieuwe vragen komen er meteen bij).</summary>
    public void Toon(Modellog log)
    {
        Ontkoppel();
        _log = log;
        Koppel();
        Teken();
    }

    private void Koppel()
    {
        if (_log is not null)
        {
            _log.Toegevoegd -= Toegevoegd;
            _log.Gewist -= Gewist;
            _log.Toegevoegd += Toegevoegd;
            _log.Gewist += Gewist;
        }
    }

    private void Ontkoppel()
    {
        if (_log is not null)
        {
            _log.Toegevoegd -= Toegevoegd;
            _log.Gewist -= Gewist;
        }
    }

    private void Toegevoegd(object? sender, Modellogregel regel) => DispatcherQueue.TryEnqueue(() =>
    {
        _lijst.Children.Add(Regel(regel));
        ZetStand();
        _rol.ChangeView(null, double.MaxValue, null);
    });

    private void Gewist(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Teken);

    private void Teken()
    {
        _lijst.Children.Clear();
        foreach (var regel in _log?.Regels ?? [])
        {
            _lijst.Children.Add(Regel(regel));
        }

        ZetStand();
    }

    private void ZetStand()
    {
        var regels = _log?.Regels ?? [];
        _stand.Text = regels.Count == 0
            ? "Nog niets. Stel een vraag: alles wat er naar en van het model gaat, komt hier."
            : $"{regels.Count} {(regels.Count == 1 ? "vraag" : "vragen")} aan een model · {Bouw.Getal(regels.Sum(r => r.PromptTokens + r.AntwoordTokens))} tokens";
    }

    /// <summary>Eén vraag: de kop zichtbaar, de berichten en het antwoord ingeklapt.</summary>
    private static Expander Regel(Modellogregel regel)
    {
        var duur = regel.Duur.TotalSeconds < 60 ? $"{regel.Duur.TotalSeconds:0.0} s" : $"{regel.Duur:m\\:ss} min";
        var kop = $"{regel.Tijd:HH:mm:ss}  ·  {regel.Onderdeel}  ·  {regel.Model}  ·  "
                  + $"{Bouw.Getal(regel.PromptTokens)} + {Bouw.Getal(regel.AntwoordTokens)} tokens  ·  {duur}"
                  + (regel.Fout is { } fout ? $"  ·  FOUT: {fout}" : "");
        var binnen = new StackPanel { Spacing = 6 };
        var uitklap = new Expander
        {
            Header = new TextBlock { Text = kop, TextWrapping = TextWrapping.Wrap, Foreground = Bouw.Kleur(regel.Fout is null ? "TextPrimaryBrush" : "AccentBrush") },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = binnen,
        };

        // Pas bij het openklappen opbouwen: berichten met hele bestanden zijn groot.
        uitklap.Expanding += (_, _) =>
        {
            if (binnen.Children.Count > 0)
            {
                return;
            }

            foreach (var bericht in regel.Verzonden)
            {
                var beelden = bericht.Images is { Count: > 0 } b ? $", {b.Count} afbeelding{(b.Count == 1 ? "" : "en")}" : "";
                binnen.Children.Add(Bericht($"NAAR HET MODEL · {bericht.Role.ToUpperInvariant()}  ({Bouw.Getal(bericht.Content.Length)} tekens{beelden})", bericht.Content));
            }

            binnen.Children.Add(Bericht(
                $"VAN HET MODEL  ({Bouw.Getal(regel.Antwoord.Length)} tekens, ruw, met eventuele denkblokken)",
                regel.Antwoord.Length > 0 ? regel.Antwoord : regel.Fout ?? "(geen antwoord)"));
        };
        return uitklap;
    }

    /// <summary>Eén bericht, zelf ook inklapbaar, met selecteerbare tekst.</summary>
    private static Expander Bericht(string kop, string tekst)
    {
        var inhoud = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            FontFamily = new FontFamily("Consolas"),
            FontSize = Bouw.Maat("FontSizeSmall"),
        };
        var uitklap = new Expander
        {
            Header = new TextBlock { Text = kop, TextWrapping = TextWrapping.Wrap, Foreground = Bouw.Kleur("TextMutedBrush") },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = inhoud,
        };
        uitklap.Expanding += (_, _) =>
        {
            if (inhoud.Text.Length == 0)
            {
                inhoud.Text = tekst.Length > MaxTekens ? $"{tekst[..MaxTekens]}\n\n… ({Bouw.Getal(tekst.Length - MaxTekens)} tekens meer)" : tekst;
            }
        };
        return uitklap;
    }
}
