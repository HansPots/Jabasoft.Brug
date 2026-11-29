using System.Globalization;
using Jabasoft.Brug.App.Layout;
using Jabasoft.Brug.App.Modules.AiStudio.Analyse;
using Jabasoft.Brug.App.Modules.ImageFunn;
using Jabasoft.Brug.App.Paginas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>
/// AI Studio &gt; Project: het Visual Studio-project kiezen waar de rest van AI Studio mee werkt (.sln, .slnx of
/// .csproj). De boom laat het zien zoals de Solution Explorer: de oplossing, haar mappen en projecten, en onder elk
/// project zijn bestanden (een map leest pas in als je hem openklapt). Klik een bestand aan, dan staan de gegevens en
/// de code ernaast. Overgenomen uit de oude AI Studio (Projectselectie).
/// </summary>
public sealed class ProjectScherm : UserControl, IVerversbaar
{
    private const long MaxTelbareGrootte = 2 * 1024 * 1024;

    private readonly TextBox _pad = new() { Header = "Project (.sln, .slnx of .csproj)", IsReadOnly = true, PlaceholderText = "Nog geen project gekozen" };
    private readonly TreeView _boom = new() { SelectionMode = TreeViewSelectionMode.Single };
    private readonly TextBlock _boomMelding = Bouw.Melding("");
    private readonly Codevak _code = new() { AlleenLezen = true };
    private readonly Grid _info = new() { ColumnSpacing = 12, RowSpacing = 6 };
    private readonly Dictionary<string, TextBlock> _waarden = [];

    /// <summary>
    /// Een regel in de boom: wat er staat, en het pad erachter (leeg voor een map uit de oplossing). Bewust een
    /// class en geen record: de boom (een ListView eronder) zoekt items op gelijkheid, en twee mappen met dezelfde
    /// naam zouden als record "hetzelfde" item zijn.
    /// </summary>
    private sealed class Regel(string naam, string pad, bool isProject = false)
    {
        public string Naam { get; } = naam;
        public string Pad { get; } = pad;
        public bool IsProject { get; } = isProject;
        public override string ToString() => Naam;
    }

    public ProjectScherm()
    {
        var kies = Bouw.Knop("Project kiezen", async (_, _) => await KiesAsync());
        var herlees = Bouw.Knop("Opnieuw inlezen", (_, _) => HuidigProject.Herlees(), "AccentBrushLight");
        ToolTipService.SetToolTip(herlees, "Er is op schijf iets veranderd: lees het project opnieuw in (ook Afhankelijkheden, Zoeken en Assistent).");
        // Smal, rechtsboven: het pad (afgebroken, zodat het helemaal te lezen is) met de knoppen eronder.
        _pad.TextWrapping = TextWrapping.Wrap;
        var kop = new StackPanel { Spacing = 12, Children = { _pad, Onderdelen.Knoppen(kies, herlees) } };

        _boom.Expanding += (_, e) => VulMap(e.Node);
        _boom.ItemInvoked += (_, e) => ToonBestand((e.InvokedItem as TreeViewNode)?.Content as Regel ?? e.InvokedItem as Regel);

        _info.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foreach (var (label, i) in new[] { "Naam", "Map", "Type", "Grootte", "Regels", "Gewijzigd" }.Select((l, i) => (l, i)))
        {
            _info.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = Bouw.Melding(label);
            var w = Bouw.Tekst("", "WaardeStijl", omloop: true);
            Grid.SetRow(l, i);
            Grid.SetRow(w, i);
            Grid.SetColumn(w, 1);
            _info.Children.Add(l);
            _info.Children.Add(w);
            _waarden[label] = w;
        }

        // Drie kolommen naast elkaar: structuur | code | project + bestandsinformatie, alles schuifbaar en onthouden
        // (Blokkenraster); rechtsklik op de verversknop zet de basis terug. De kaders lopen tot onderaan.
        _boomMelding.IsHitTestVisible = false;
        // Melding en boom onder elkaar, niet op elkaar: een (lege) TextBlock over de boom heen vangt alle klikken af,
        // en dan klapt er niets open en toont een aangeklikt bestand niets (de fout tot 2.0.0.72).
        var boomvak = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        Grid.SetRow(_boom, 1);
        boomvak.Children.Add(_boomMelding);
        boomvak.Children.Add(_boom);
        Content = new Blokkenraster("aistudio.project",
            Blokkenraster.Kolom(420, Blokkenraster.Deel(Bouw.Paneel("Projectstructuur", boomvak))),
            Blokkenraster.Rest(1, Blokkenraster.Deel(Bouw.Paneel("Code", _code))),
            Blokkenraster.Kolom(420,
                Blokkenraster.Passend(Bouw.Paneel("Project", Blokkenraster.Rol(kop))),
                Blokkenraster.Deel(Bouw.Paneel("Bestandsinformatie", Blokkenraster.Rol(_info)))));

        HuidigProject.Gewijzigd += (_, _) => DispatcherQueue.TryEnqueue(() => Toon(HuidigProject.Pad));
        Loaded += (_, _) =>
        {
            if (_boom.RootNodes.Count == 0)
            {
                Toon(HuidigProject.Pad);
            }
        };
    }

    /// <summary>De verversknop in de actiebalk: het project opnieuw inlezen (rechtsklik zet de indeling terug).</summary>
    public Task VerversAsync()
    {
        HuidigProject.Herlees();
        return Task.CompletedTask;
    }

    private async Task KiesAsync()
    {
        var kiezer = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        foreach (var extensie in new[] { ".slnx", ".sln", ".csproj" })
        {
            kiezer.FileTypeFilter.Add(extensie);
        }

        if (App.Hoofdvenster is { } venster)
        {
            WinRT.Interop.InitializeWithWindow.Initialize(kiezer, WinRT.Interop.WindowNative.GetWindowHandle(venster));
        }

        if (await kiezer.PickSingleFileAsync() is { } bestand)
        {
            HuidigProject.Kies(bestand.Path);
        }
    }

    /// <summary>Zet de boom op dit project, opgebouwd zoals de Solution Explorer.</summary>
    private void Toon(string pad)
    {
        _pad.Text = pad;
        _boom.RootNodes.Clear();
        LeegInformatie();
        _boomMelding.Text = "";

        if (string.IsNullOrWhiteSpace(pad))
        {
            _boomMelding.Text = "Kies een project met de knop hierboven.";
            return;
        }

        if (!File.Exists(pad))
        {
            _boomMelding.Text = $"Het bewaarde project bestaat niet meer: {pad}. Kies het opnieuw.";
            App.AppLog.Schrijf("aistudio", $"Het bewaarde project bestaat niet meer: {pad}");
            return;
        }

        var delen = Oplossing.Lees(pad);
        if (Path.GetExtension(pad).Equals(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var deel in delen)
            {
                _boom.RootNodes.Add(MaakDeel(deel));
            }

            return;
        }

        var aantal = Oplossing.Projecten(delen).Count();
        var wortel = new TreeViewNode
        {
            Content = new Regel($"Oplossing '{Path.GetFileNameWithoutExtension(pad)}' ({aantal} {(aantal == 1 ? "project" : "projecten")})", pad),
            IsExpanded = true,
        };
        foreach (var deel in delen)
        {
            wortel.Children.Add(MaakDeel(deel));
        }

        _boom.RootNodes.Add(wortel);
    }

    /// <summary>Een map uit de oplossing (geen plek op schijf), een project (bestanden zodra hij opengaat) of een los bestand.</summary>
    private TreeViewNode MaakDeel(Oplossingsdeel deel)
    {
        switch (deel)
        {
            case Oplossingsmap map:
                var mapKnoop = new TreeViewNode { Content = new Regel(map.Naam, ""), IsExpanded = true };
                foreach (var kind in map.Inhoud)
                {
                    mapKnoop.Children.Add(MaakDeel(kind));
                }

                return mapKnoop;

            case Oplossingsproject project when File.Exists(project.Pad):
                var projectKnoop = new TreeViewNode { Content = new Regel(project.Naam, project.Pad, isProject: true), HasUnrealizedChildren = true };
                VulMap(projectKnoop);
                projectKnoop.IsExpanded = true;
                return projectKnoop;

            case Oplossingsproject project:
                return new TreeViewNode { Content = new Regel($"{project.Naam} (niet gevonden)", "") };

            default:
                var los = ((Oplossingsbestand)deel).Pad;
                return new TreeViewNode { Content = new Regel(Path.GetFileName(los), los) };
        }
    }

    /// <summary>
    /// Vult een map of project met wat erin staat (eerst mappen, dan bestanden, op naam), pas bij het openklappen:
    /// anders loopt het kiezen van een groot project eerst de hele schijf af. Gebouwde rommel (bin, obj, .git) niet.
    /// </summary>
    private static void VulMap(TreeViewNode knoop)
    {
        if (!knoop.HasUnrealizedChildren || knoop.Content is not Regel regel)
        {
            return;
        }

        knoop.HasUnrealizedChildren = false;
        var projectbestand = regel.IsProject ? regel.Pad : null;
        var pad = projectbestand is null ? regel.Pad : Path.GetDirectoryName(regel.Pad) ?? regel.Pad;
        try
        {
            foreach (var map in Directory.EnumerateDirectories(pad).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                if (!Projectbestanden.OvergeslagenMappen.Contains(Path.GetFileName(map)))
                {
                    knoop.Children.Add(new TreeViewNode { Content = new Regel(Path.GetFileName(map), map), HasUnrealizedChildren = true });
                }
            }

            // Net als de Solution Explorer: App.xaml.cs hangt onder App.xaml (en zo elk "X.cs" onder een "X" ernaast).
            var bestanden = Directory.EnumerateFiles(pad)
                .Where(b => !string.Equals(b, projectbestand, StringComparison.OrdinalIgnoreCase))
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var namen = new HashSet<string>(bestanden.Select(b => Path.GetFileName(b)!), StringComparer.OrdinalIgnoreCase);
            var knopen = new Dictionary<string, TreeViewNode>(StringComparer.OrdinalIgnoreCase);
            foreach (var bestand in bestanden)
            {
                var naam = Path.GetFileName(bestand);
                var bestandKnoop = new TreeViewNode { Content = new Regel(naam, bestand) };
                knopen[naam] = bestandKnoop;
                var hoofd = naam.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? naam[..^3] : null;
                if (hoofd is not null && namen.Contains(hoofd) && knopen.TryGetValue(hoofd, out var hoofdKnoop))
                {
                    hoofdKnoop.Children.Add(bestandKnoop);
                }
                else
                {
                    knoop.Children.Add(bestandKnoop);
                }
            }
        }
        catch (Exception fout) when (fout is UnauthorizedAccessException or IOException)
        {
            App.AppLog.Schrijf("aistudio", $"Map niet te lezen: {pad}");
        }
    }

    /// <summary>Gegevens en code van het aangeklikte bestand; van een map alleen naam, plek en datum.</summary>
    private void ToonBestand(Regel? regel)
    {
        if (regel is null || string.IsNullOrEmpty(regel.Pad))
        {
            LeegInformatie();
            return;
        }

        if (Directory.Exists(regel.Pad))
        {
            var map = new DirectoryInfo(regel.Pad);
            _code.Wis();
            Zet(map.Name, map.Parent?.FullName ?? regel.Pad, "map", "", "", map.LastWriteTime);
            return;
        }

        if (!File.Exists(regel.Pad))
        {
            LeegInformatie();
            return;
        }

        var bestand = new FileInfo(regel.Pad);
        _code.LaadBestand(regel.Pad);
        Zet(bestand.Name, bestand.DirectoryName ?? "", bestand.Extension, Grootte(bestand.Length), TelRegels(bestand), bestand.LastWriteTime);
    }

    private void Zet(string naam, string map, string type, string grootte, string regels, DateTime gewijzigd)
    {
        _waarden["Naam"].Text = naam;
        _waarden["Map"].Text = map;
        _waarden["Type"].Text = type;
        _waarden["Grootte"].Text = grootte;
        _waarden["Regels"].Text = regels;
        _waarden["Gewijzigd"].Text = gewijzigd.ToString("g", Bouw.Nl);
    }

    private void LeegInformatie()
    {
        _code.Wis();
        foreach (var waarde in _waarden.Values)
        {
            waarde.Text = "";
        }
    }

    private static string Grootte(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{(bytes / 1024.0).ToString("0.#", Bouw.Nl)} KB",
        _ => $"{(bytes / (1024.0 * 1024.0)).ToString("0.#", Bouw.Nl)} MB",
    };

    /// <summary>Het aantal regels, alleen als het bestand klein genoeg is om als tekst te lezen.</summary>
    private static string TelRegels(FileInfo bestand)
    {
        if (bestand.Length > MaxTelbareGrootte)
        {
            return "";
        }

        try
        {
            return File.ReadLines(bestand.FullName).Count().ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception fout) when (fout is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }
}
