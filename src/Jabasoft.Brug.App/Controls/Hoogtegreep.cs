using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Jabasoft.Brug.App.Controls;

/// <summary>
/// De liggende tegenhanger van <see cref="Schuifgreep"/>: een greep tussen twee rijen van een Grid. Slepen maakt
/// de rij erboven hoger en die eronder lager (of andersom). De rijen worden bij het slepen "sterren"
/// (verhoudingen), zodat ze bij een ander venster mee schalen.
/// </summary>
public sealed partial class Hoogtegreep : Grid
{
    private const double MinimaleHoogte = 60;

    private Grid? _rooster;
    private double _vorigeY;

    public Hoogtegreep()
    {
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeNorthSouth);

        PointerPressed += Begin;
        PointerMoved += Sleep;
        PointerReleased += Einde;
        PointerCaptureLost += (_, _) => _rooster = null;
    }

    /// <summary>De rij boven de greep.</summary>
    public int BovenRij { get; set; }

    /// <summary>De rij onder de greep.</summary>
    public int OnderRij { get; set; }

    /// <summary>De hoogtes zijn veranderd (na slepen).</summary>
    public event EventHandler? Verschoven;

    private void Begin(object sender, PointerRoutedEventArgs e)
    {
        if (Parent is not Grid rooster)
        {
            return;
        }

        _rooster = rooster;
        _vorigeY = e.GetCurrentPoint(rooster).Position.Y;

        // Beide rijen eerst als sterren op hun huidige hoogte in pixels, zodat een sleep van 10 px ook 10 px is.
        foreach (var r in new[] { BovenRij, OnderRij })
        {
            var rij = rooster.RowDefinitions[r];
            rij.Height = new GridLength(rij.ActualHeight, GridUnitType.Star);
        }

        CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void Sleep(object sender, PointerRoutedEventArgs e)
    {
        if (_rooster is null)
        {
            return;
        }

        var y = e.GetCurrentPoint(_rooster).Position.Y;
        var dy = y - _vorigeY;
        var boven = _rooster.RowDefinitions[BovenRij];
        var onder = _rooster.RowDefinitions[OnderRij];
        var nieuwBoven = boven.Height.Value + dy;
        var nieuwOnder = onder.Height.Value - dy;
        if (nieuwBoven < MinimaleHoogte || nieuwOnder < MinimaleHoogte)
        {
            return;
        }

        boven.Height = new GridLength(nieuwBoven, GridUnitType.Star);
        onder.Height = new GridLength(nieuwOnder, GridUnitType.Star);
        _vorigeY = y;
        e.Handled = true;
    }

    private void Einde(object sender, PointerRoutedEventArgs e)
    {
        if (_rooster is null)
        {
            return;
        }

        _rooster = null;
        ReleasePointerCapture(e.Pointer);
        Verschoven?.Invoke(this, EventArgs.Empty);
    }
}
