using System.Text.RegularExpressions;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>
/// Toont de HTML uit een antwoord als echte pagina, naast het gesprek. De pagina staat op zichzelf: wegnavigeren en
/// nieuwe vensters worden tegengehouden, zodat een link in gegenereerde HTML niet ineens een website in de app opent.
/// Met Code zie je de bron (Monaco), met Bijvoegen gaat de HTML mee met de volgende vraag ("maak de knop groter"), en
/// de afbeeldingen die bij de vraag zaten staan eronder om te vergelijken. Overgenomen uit de oude AI Studio.
/// </summary>
public sealed partial class Voorbeeldpaneel : UserControl
{
    private readonly WebView2 _web = new() { MinHeight = 420 };
    private readonly Codevak _code = new() { AlleenLezen = true, MinHeight = 420, Visibility = Visibility.Collapsed };
    private readonly Button _wissel;
    private readonly StackPanel _beelden = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly TextBlock _beeldKop = Bouw.Melding("Bijgevoegde afbeelding(en), om te vergelijken:");
    private string _html = "";
    private bool _gestart;

    public Voorbeeldpaneel()
    {
        _wissel = Bouw.Knop("Code", (_, _) => Wissel());
        var bijvoegen = Bouw.Knop("Bijvoegen", (_, _) => BijvoegenGevraagd?.Invoke(this, _html), "AccentBrushLight");
        ToolTipService.SetToolTip(bijvoegen, "Stuur deze HTML mee met de volgende vraag, om er iets aan te laten veranderen.");
        var sluit = Bouw.Knop("Sluiten", (_, _) => Visibility = Visibility.Collapsed, "TextMutedBrush");
        _beeldKop.Visibility = Visibility.Collapsed;

        var vlak = new Grid();
        vlak.Children.Add(_web);
        vlak.Children.Add(_code);

        var raster = new Grid { RowSpacing = 12 };
        raster.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        raster.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        raster.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var knoppen = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _wissel, bijvoegen, sluit } };
        var onder = new StackPanel { Spacing = 6, Children = { _beeldKop, _beelden } };
        Grid.SetRow(vlak, 1);
        Grid.SetRow(onder, 2);
        raster.Children.Add(knoppen);
        raster.Children.Add(vlak);
        raster.Children.Add(onder);
        Content = raster;
        Visibility = Visibility.Collapsed;
    }

    /// <summary>Er is op Bijvoegen geklikt: de HTML die nu getoond wordt.</summary>
    public event EventHandler<string>? BijvoegenGevraagd;

    [GeneratedRegex(@"```\s*html[^\r\n]*\r?\n(.*?)```", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HtmlBlok();

    [GeneratedRegex(@"(<!DOCTYPE html.*?</html>|<html.*?</html>)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex LosseHtml();

    /// <summary>De HTML in een antwoord: een ```html-blok, of anders een los document; null als er geen in staat.</summary>
    public static string? HaalHtml(string tekst)
    {
        if (string.IsNullOrEmpty(tekst))
        {
            return null;
        }

        var blok = HtmlBlok().Match(tekst);
        if (blok.Success && blok.Groups[1].Value.Trim() is { Length: > 0 } inhoud)
        {
            return inhoud;
        }

        var los = LosseHtml().Match(tekst);
        return los.Success ? los.Value : null;
    }

    /// <summary>Toont de HTML (als weergave) met de afbeeldingen (PNG in base64) eronder.</summary>
    public async Task ToonAsync(string html, IReadOnlyList<string> beelden)
    {
        _html = html;
        Visibility = Visibility.Visible;
        _web.Visibility = Visibility.Visible;
        _code.Visibility = Visibility.Collapsed;
        _wissel.Content = "Code";
        _code.ZetTaal("voorbeeld.html");
        _code.Tekst = html;

        _beelden.Children.Clear();
        foreach (var beeld in beelden)
        {
            try
            {
                _beelden.Children.Add(new Image { Source = await Beeldbijlage.MiniatuurAsync(beeld, 160), Height = 160 });
            }
            catch (FormatException)
            {
            }
        }

        _beeldKop.Visibility = _beelden.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        try
        {
            await StartAsync();
            _web.CoreWebView2.NavigateToString(html);
        }
        catch (Exception fout)
        {
            App.AppLog.Schrijf("aistudio", $"Voorbeeld: WebView2 kon niet starten: {fout.Message}");
            Wissel();
        }
    }

    private void Wissel()
    {
        var naarCode = _code.Visibility == Visibility.Collapsed;
        _code.Visibility = naarCode ? Visibility.Visible : Visibility.Collapsed;
        _web.Visibility = naarCode ? Visibility.Collapsed : Visibility.Visible;
        _wissel.Content = naarCode ? "Weergave" : "Code";
    }

    private async Task StartAsync()
    {
        if (_gestart)
        {
            return;
        }

        await _web.EnsureCoreWebView2Async();
        var kern = _web.CoreWebView2;
        kern.Settings.AreDevToolsEnabled = false;
        kern.Settings.IsStatusBarEnabled = false;
        kern.NavigationStarting += (_, e) =>
        {
            if (!e.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && !e.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
            {
                e.Cancel = true;
            }
        };
        kern.NewWindowRequested += (_, e) => e.Handled = true;
        _gestart = true;
    }
}
