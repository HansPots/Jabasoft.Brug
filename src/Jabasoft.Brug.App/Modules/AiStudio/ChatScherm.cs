using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>
/// AI Studio › Chat: een gewoon gesprek met het chatmodel, los van een project. Afbeeldingen kunnen erbij (het
/// beeldmodel beschrijft ze), het antwoord komt streamend binnen, en gesprekken worden bewaard. Bevat een antwoord
/// HTML, dan kan die rechts als voorbeeld open.
/// </summary>
public sealed class ChatScherm : UserControl
{
    public ChatScherm()
    {
        var vak = new Gespreksvak("chat", "Vraag wat je wilt. Dit gesprek staat los van een project.", () => null);
        _ = new Vrijgesprek(vak, "chatModel", "Chat");
        var voorbeeld = new Voorbeeldpaneel();
        vak.VoorbeeldGevraagd += async (_, v) => await voorbeeld.ToonAsync(v.Html, v.Beelden);
        voorbeeld.BijvoegenGevraagd += (_, html) => vak.VoegHtmlToe(html);

        var raster = new Grid { ColumnSpacing = 24 };
        raster.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        raster.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var paneel = Bouw.Paneel("Voorbeeld", voorbeeld);
        paneel.Width = 640;
        paneel.Visibility = Visibility.Collapsed;
        voorbeeld.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => paneel.Visibility = voorbeeld.Visibility);
        Grid.SetColumn(paneel, 1);
        raster.Children.Add(Bouw.Paneel("Chat", vak));
        raster.Children.Add(paneel);

        Content = new Grid { Margin = new Thickness(32, 24, 32, 32), Children = { raster } };
    }
}
