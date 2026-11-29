using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Controls;

/// <summary>
/// De schil met vijf vaste regio's. Zie Basis.xaml voor de indeling.
/// </summary>
public sealed partial class Basis : UserControl
{
    public Basis()
    {
        InitializeComponent();
        ZetRuimte();
        Loaded += (_, _) => Layout.Ruimte.Gewijzigd += RuimteGewijzigd;
        Unloaded += (_, _) => Layout.Ruimte.Gewijzigd -= RuimteGewijzigd;
    }

    private void RuimteGewijzigd(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(ZetRuimte);

    /// <summary>
    /// De ruimte tussen de vijf regio's komt uit de instelling (Instellingen › Indeling), niet meer vast
    /// uit Maten.xaml: elk blok geeft ruimte links en boven, de schil rechts en onder.
    /// </summary>
    private void ZetRuimte()
    {
        var ruimte = Layout.Ruimte.Waarde;
        Schil.Padding = new Thickness(0, 0, ruimte, ruimte);
        foreach (var regio in new[] { HeaderRegio, MenuRegio, InhoudRegio, ActieRegio, FooterRegio })
        {
            regio.Margin = new Thickness(ruimte, ruimte, 0, 0);
        }
    }

    public static readonly DependencyProperty HeaderContentProperty =
        DependencyProperty.Register(nameof(HeaderContent), typeof(object), typeof(Basis), new PropertyMetadata(null));

    public static readonly DependencyProperty MenuContentProperty =
        DependencyProperty.Register(nameof(MenuContent), typeof(object), typeof(Basis), new PropertyMetadata(null));

    public static readonly DependencyProperty MainContentProperty =
        DependencyProperty.Register(nameof(MainContent), typeof(object), typeof(Basis), new PropertyMetadata(null));

    public static readonly DependencyProperty ActionContentProperty =
        DependencyProperty.Register(nameof(ActionContent), typeof(object), typeof(Basis), new PropertyMetadata(null));

    public static readonly DependencyProperty FooterContentProperty =
        DependencyProperty.Register(nameof(FooterContent), typeof(object), typeof(Basis), new PropertyMetadata(null));

    public object? HeaderContent
    {
        get => GetValue(HeaderContentProperty);
        set => SetValue(HeaderContentProperty, value);
    }

    public object? MenuContent
    {
        get => GetValue(MenuContentProperty);
        set => SetValue(MenuContentProperty, value);
    }

    public object? MainContent
    {
        get => GetValue(MainContentProperty);
        set => SetValue(MainContentProperty, value);
    }

    public object? ActionContent
    {
        get => GetValue(ActionContentProperty);
        set => SetValue(ActionContentProperty, value);
    }

    public object? FooterContent
    {
        get => GetValue(FooterContentProperty);
        set => SetValue(FooterContentProperty, value);
    }
}
