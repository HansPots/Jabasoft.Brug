using Jabasoft.Brug.App.Layout;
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

        var paneel = Bouw.Paneel("Voorbeeld", voorbeeld);
        paneel.Visibility = Visibility.Collapsed;
        voorbeeld.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => paneel.Visibility = voorbeeld.Visibility);

        // Log: wat er naar en van het model ging, als kolom zolang LOG aan staat.
        var logpaneel = new Logpaneel();
        logpaneel.Toon(vak.Log);
        var log = Bouw.Paneel("Log", logpaneel, "naar en van het model");
        log.Visibility = vak.LogAan ? Visibility.Visible : Visibility.Collapsed;
        vak.LogGewisseld += (_, aan) => log.Visibility = aan ? Visibility.Visible : Visibility.Collapsed;

        // Chat links, Voorbeeld en Log rechts (alleen als ze iets tonen); breedtes schuifbaar en onthouden.
        Content = new Blokkenraster("aistudio.chat",
            Blokkenraster.Rest(1, Blokkenraster.Deel(Bouw.Paneel("Chat", vak))),
            Blokkenraster.Kolom(640, Blokkenraster.Deel(paneel)),
            Blokkenraster.Kolom(520, Blokkenraster.Deel(log)));
    }
}
