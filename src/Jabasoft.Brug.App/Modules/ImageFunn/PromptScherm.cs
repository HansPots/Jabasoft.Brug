using Jabasoft.Brug.App.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// ImageFunn &gt; Prompt: alles om met taalmodellen aan prompts en teksten te werken, in twee onderdelen onder een
/// tabbalk: Vertalen (Nederlandse tekst of ondertitels naar het Engels, zie <see cref="VertaalScherm"/>) en Verbeteren
/// (een omschrijving door een zelf gekozen taalmodel laten omschrijven tot een prompt, zie <see cref="VerbeterScherm"/>).
/// Tekst die een ander scherm doorstuurt komt in het onderdeel dat nu open staat.
/// </summary>
public sealed class PromptScherm : UserControl, IOntvangtTekst
{
    private const string TabSleutel = "ImageFunn.Prompt.Tab";

    private readonly SelectorBarItem _tabVertalen = new() { Text = "Vertalen" };
    private readonly SelectorBarItem _tabVerbeteren = new() { Text = "Verbeteren" };
    private readonly VertaalScherm _vertalen = new();
    private readonly VerbeterScherm _verbeteren = new();
    private readonly SelectorBar _tabs;

    public PromptScherm()
    {
        _tabs = new SelectorBar { Items = { _tabVertalen, _tabVerbeteren } };
        _tabs.SelectedItem = Voorkeuren.Lees(TabSleutel) == "verbeteren" ? _tabVerbeteren : _tabVertalen;
        _tabs.SelectionChanged += (_, _) =>
        {
            Voorkeuren.Bewaar(TabSleutel, _tabs.SelectedItem == _tabVerbeteren ? "verbeteren" : "vertalen");
            Toon();
        };
        Toon();

        Content = Blokkenraster.Vul(
            (_tabs, false),
            (new Grid { Children = { _vertalen, _verbeteren } }, true));
    }

    private void Toon()
    {
        var verbeteren = _tabs.SelectedItem == _tabVerbeteren;
        _vertalen.Visibility = verbeteren ? Visibility.Collapsed : Visibility.Visible;
        _verbeteren.Visibility = verbeteren ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Ontvang(string tekst)
    {
        if (_tabs.SelectedItem == _tabVerbeteren)
        {
            _verbeteren.Ontvang(tekst);
        }
        else
        {
            _vertalen.Ontvang(tekst);
        }
    }
}
