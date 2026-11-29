using Jabasoft.Brug.App.Layout;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Diensten;

/// <summary>
/// Stelt voor de ComfyUI-werkplaats te sluiten als hij een tijd stilstaat. Zolang de werkplaats open is, houdt de
/// broker de videokaart vast: taalmodelvragen wachten en de beeldservice krijgt geen beurt. Een vergeten werkplaats
/// houdt dus alles op. Elke minuut kijkt de wachter bij de broker hoe lang ComfyUI al niets doet (geen werk in zijn
/// wachtrij); is dat langer dan de ingestelde tijd (Instellingen › ComfyUI, standaard 15 minuten, 0 = nooit), dan
/// vraagt hij het. Sluiten doet hij nooit zelf. Kies je "Laten staan", dan vraagt hij het pas weer na nog eens die tijd.
/// </summary>
public sealed class Werkplaatswachter
{
    /// <summary>Voorkeur: na hoeveel minuten stilstand het voorstel komt; 0 = nooit.</summary>
    public const string VoorkeurSluitNa = "ComfyUI.WerkplaatsSluitNaMinuten";

    public const int StandaardMinuten = 15;

    private readonly Func<XamlRoot?> _xamlRoot;
    private readonly DispatcherQueueTimer _klok;
    private DateTimeOffset _nietVoor = DateTimeOffset.MinValue;
    private bool _vraagOpen;

    public Werkplaatswachter(DispatcherQueue wachtrij, Func<XamlRoot?> xamlRoot)
    {
        _xamlRoot = xamlRoot;
        _klok = wachtrij.CreateTimer();
        _klok.Interval = TimeSpan.FromMinutes(1);
        _klok.Tick += async (_, _) => await KijkAsync();
    }

    /// <summary>Na hoeveel minuten stilstand het voorstel komt (0 = nooit).</summary>
    public static int SluitNaMinuten => Math.Max(0, Voorkeuren.Lees(VoorkeurSluitNa, StandaardMinuten));

    public void Start() => _klok.Start();

    private async Task KijkAsync()
    {
        var minuten = SluitNaMinuten;
        if (_vraagOpen || minuten == 0 || DateTimeOffset.Now < _nietVoor || _xamlRoot() is not { } root)
        {
            return;
        }

        var meting = await ComfyApi.StatusAsync();
        if (meting.Waarde is not { WerkplaatsOpen: true } st)
        {
            return;
        }

        var stilSinds = st.LaatsteActiviteit ?? st.WerkplaatsSinds ?? DateTimeOffset.Now;
        var stil = DateTimeOffset.Now - stilSinds;
        if (stil < TimeSpan.FromMinutes(minuten))
        {
            return;
        }

        _vraagOpen = true;
        try
        {
            var dialoog = new ContentDialog
            {
                XamlRoot = root,
                Title = "ComfyUI-werkplaats sluiten?",
                Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Text = $"De ComfyUI-werkplaats staat al {stil.TotalMinutes:0} minuten stil. Zolang hij open is, houdt de broker "
                           + "de videokaart vast: taalmodelvragen wachten en de beeldservice van ImageFunn krijgt geen beurt.\n\n"
                           + "Sluiten stopt ComfyUI en geeft de kaart terug. Niet bewaard werk in de ComfyUI-app gaat dan verloren.",
                },
                PrimaryButtonText = "Sluiten",
                CloseButtonText = "Laten staan",
                DefaultButton = ContentDialogButton.Primary,
            };

            if (await dialoog.ShowAsync() == ContentDialogResult.Primary)
            {
                await ComfyApi.SluitWerkplaatsAsync();
                App.AppLog.Schrijf("brug", $"ComfyUI-werkplaats gesloten na {stil.TotalMinutes:0} minuten stilstand");
            }
            else
            {
                _nietVoor = DateTimeOffset.Now.AddMinutes(minuten);
                App.AppLog.Schrijf("brug", $"ComfyUI-werkplaats blijft open; volgende vraag over {minuten} minuten");
            }
        }
        catch (Exception fout) when (fout is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // Er stond al een ander venstertje open: de volgende minuut opnieuw.
        }
        finally
        {
            _vraagOpen = false;
        }
    }
}
