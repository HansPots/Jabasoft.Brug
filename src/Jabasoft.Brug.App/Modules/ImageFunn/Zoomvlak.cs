using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// Een beeld waarin je kunt inzoomen: Ctrl+scrollwiel zoomt (naar de muis toe), slepen verschuift, dubbelklik zet
/// het terug op passend. Onderaan − / Passend / 100% / + met het zoompercentage (100% = elke beeldpixel één
/// schermpixel). Gewoon scrollen blijft de pagina scrollen zolang er niets te verschuiven is.
///
/// De inhoud (het beeld, eventueel met een <see cref="Tekenlaag"/> erover) houdt de maat van het vlak: zoomen is
/// alleen vergroten bij het tekenen, dus een masker dat op de tekenlaag gezet wordt blijft precies op het beeld
/// passen. Op de tekenlaag tekenen gaat voor: daar verschuift slepen niets.
/// </summary>
public sealed class Zoomvlak : UserControl
{
    private const float MaxZoom = 8;

    private readonly ScrollViewer _rol;
    private readonly Grid _inhoud;
    private readonly Image _beeld;
    private readonly TextBlock _stand = Bouw.Melding("");
    private Point? _sleepVan;
    private (double H, double V) _sleepStart;

    /// <param name="beeld">Het beeld zelf (voor 100%: de pixelmaat).</param>
    /// <param name="inhoud">Wat er gezoomd wordt: het beeld, of een raster met het beeld en een laag erover.</param>
    public Zoomvlak(Image beeld, FrameworkElement inhoud)
    {
        _beeld = beeld;
        _inhoud = new Grid { Children = { inhoud } };
        _rol = new ScrollViewer
        {
            ZoomMode = ZoomMode.Enabled,
            MinZoomFactor = 1,
            MaxZoomFactor = MaxZoom,
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _inhoud,
        };

        // De inhoud zo groot als het vlak: bij zoom 1 past alles precies.
        _rol.SizeChanged += (_, e) =>
        {
            _inhoud.Width = e.NewSize.Width;
            _inhoud.Height = e.NewSize.Height;
        };
        _rol.ViewChanged += (_, _) => ZetStand();
        _rol.DoubleTapped += (_, e) =>
        {
            Passend();
            e.Handled = true;
        };
        _rol.AddHandler(PointerPressedEvent, new PointerEventHandler(Begin), false);
        _rol.AddHandler(PointerMovedEvent, new PointerEventHandler(Sleep), false);
        _rol.AddHandler(PointerReleasedEvent, new PointerEventHandler(Einde), false);
        _rol.PointerCaptureLost += (_, _) => _sleepVan = null;
        _beeld.ImageOpened += (_, _) => Passend();

        var balk = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        balk.Children.Add(Knop("−", "Uitzoomen (of Ctrl+scrollwiel)", () => ZoomNaar(_rol.ZoomFactor / 1.5f)));
        balk.Children.Add(Knop("Passend", "Het hele beeld in het vlak (of dubbelklik)", Passend));
        balk.Children.Add(Knop("100%", "Elke beeldpixel één schermpixel", HonderdProcent));
        balk.Children.Add(Knop("+", "Inzoomen (of Ctrl+scrollwiel)", () => ZoomNaar(_rol.ZoomFactor * 1.5f)));
        _stand.VerticalAlignment = VerticalAlignment.Center;
        _stand.MinWidth = 56;
        balk.Children.Insert(0, _stand);

        var geheel = new Grid { RowSpacing = 6 };
        geheel.RowDefinitions.Add(new RowDefinition());
        geheel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(balk, 1);
        geheel.Children.Add(_rol);
        geheel.Children.Add(balk);
        Content = geheel;

        // Een nieuw beeld begint passend; zonder beeld geen zoomknoppen.
        void BeeldGewisseld()
        {
            balk.Visibility = _beeld.Source is null ? Visibility.Collapsed : Visibility.Visible;
            Passend();
            ZetStand();
        }

        _beeld.RegisterPropertyChangedCallback(Image.SourceProperty, (_, _) => BeeldGewisseld());
        BeeldGewisseld();
    }

    /// <summary>Terug naar het hele beeld in het vlak (bijvoorbeeld bij een nieuw beeld).</summary>
    public void Passend() => _rol.ChangeView(0, 0, 1, true);

    private void HonderdProcent()
    {
        if (Pixelfactor() is { } factor)
        {
            ZoomNaar((float)factor);
        }
    }

    /// <summary>Zoomen rond het midden van wat je nu ziet.</summary>
    private void ZoomNaar(float zoom)
    {
        zoom = Math.Clamp(zoom, 1, MaxZoom);
        var oud = _rol.ZoomFactor;
        var midH = (_rol.HorizontalOffset + (_rol.ViewportWidth / 2)) / oud;
        var midV = (_rol.VerticalOffset + (_rol.ViewportHeight / 2)) / oud;
        _rol.ChangeView(Math.Max(0, (midH * zoom) - (_rol.ViewportWidth / 2)), Math.Max(0, (midV * zoom) - (_rol.ViewportHeight / 2)), zoom);
    }

    /// <summary>De zoomfactor waarbij één beeldpixel één schermpixel is, als het beeld er is.</summary>
    private double? Pixelfactor() =>
        _beeld.Source is BitmapSource { PixelWidth: > 0 } bron && _beeld.ActualWidth > 0
            ? bron.PixelWidth / _beeld.ActualWidth / (XamlRoot?.RasterizationScale ?? 1)
            : null;

    private void ZetStand() =>
        _stand.Text = Pixelfactor() is { } factor ? $"{_rol.ZoomFactor / factor * 100:0}%" : $"{_rol.ZoomFactor:0.0}×";

    private void Begin(object sender, PointerRoutedEventArgs e)
    {
        // Tekenen op de tekenlaag gaat voor; verschuiven heeft alleen zin als er ingezoomd is.
        if (e.OriginalSource is Tekenlaag || _rol.ZoomFactor <= 1.01f || !e.GetCurrentPoint(_rol).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _sleepVan = e.GetCurrentPoint(_rol).Position;
        _sleepStart = (_rol.HorizontalOffset, _rol.VerticalOffset);
        _rol.CapturePointer(e.Pointer);
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeAll);
        e.Handled = true;
    }

    private void Sleep(object sender, PointerRoutedEventArgs e)
    {
        if (_sleepVan is not { } van)
        {
            return;
        }

        var nu = e.GetCurrentPoint(_rol).Position;
        _rol.ChangeView(_sleepStart.H - (nu.X - van.X), _sleepStart.V - (nu.Y - van.Y), null, true);
        e.Handled = true;
    }

    private void Einde(object sender, PointerRoutedEventArgs e)
    {
        if (_sleepVan is null)
        {
            return;
        }

        _sleepVan = null;
        _rol.ReleasePointerCapture(e.Pointer);
        ProtectedCursor = null;
        e.Handled = true;
    }

    private static Button Knop(string tekst, string uitleg, Action klik)
    {
        var knop = Bouw.Knop(tekst, (_, _) => klik(), "AccentBrushLight");
        ToolTipService.SetToolTip(knop, uitleg);
        return knop;
    }
}
