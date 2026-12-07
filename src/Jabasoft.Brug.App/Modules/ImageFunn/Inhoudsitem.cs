using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

public enum Inhoudsoort
{
    Beeld,
    Video,
    Film,
    Castbeeld,
    Sleutelbeeld,
    Scene,

    /// <summary>Een hele opdrachtmap zonder eindresultaat (cast, sleutelbeelden, voorvertoning, gestopt of mislukt).</summary>
    Werkmap,
}

/// <summary>
/// Eén beeld of video op ImageFunn › Content, met zijn groep en labels. De sleutel is het pad ten opzichte van de
/// uitvoermap; zo blijft de indeling kloppen als de gegevensmap verhuist.
/// </summary>
public sealed class Inhoudsitem(string sleutel, string bestand, Inhoudsoort soort, string titel) : INotifyPropertyChanged
{
    private static readonly SemaphoreSlim Laadslot = new(4, 4);

    private bool _laadt;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Sleutel { get; } = sleutel;

    public string Bestand { get; } = bestand;

    public Inhoudsoort Soort { get; } = soort;

    public string Titel { get; } = titel;

    /// <summary>De prompt waarmee het gemaakt is; leeg bij filmonderdelen.</summary>
    public string Prompt { get; init; } = "";

    /// <summary>Het model waarmee het gemaakt is (beeldmodel, bij video en film het videomodel); leeg als het niet bekend is.</summary>
    public string Model { get; init; } = "";

    public string Beeldmodel { get; init; } = "";

    public string Videomodel { get; init; } = "";

    /// <summary>Alles wat bekend is over hoe het gemaakt is, als regels "Naam: waarde" (model, formaat, seed, kwaliteit, bron...).</summary>
    public IReadOnlyList<string> Eigenschappen { get; init; } = [];

    public DateTimeOffset Gemaakt { get; init; }

    public Inhoudsgroep? Groep { get; private set; }

    public IReadOnlyList<string> Labels { get; private set; } = [];

    public bool IsVideo => Bestand.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);

    /// <summary>Gemaakt als eindresultaat (met een eigen opdrachtmap), geen onderdeel van een film.</summary>
    public bool IsResultaat => Soort is Inhoudsoort.Beeld or Inhoudsoort.Video or Inhoudsoort.Film;

    /// <summary>In een groep die uit staat: dan toont geen ander scherm dit.</summary>
    public bool Verborgen => Groep is { Zichtbaar: false };

    public bool IsWerkmap => Soort == Inhoudsoort.Werkmap;

    /// <summary>Een los beeldbestand: alleen dat kan naar een ander scherm.</summary>
    public bool IsBeeld => !IsVideo && !IsWerkmap;

    public Visibility Speelteken => IsVideo ? Visibility.Visible : Visibility.Collapsed;

    public Visibility Mapteken => IsWerkmap ? Visibility.Visible : Visibility.Collapsed;

    public string Soortnaam => Naam(Soort);

    public string Onderschrift
    {
        get
        {
            var delen = new List<string> { $"{Soortnaam} · {Gemaakt.LocalDateTime:dd-MM HH:mm}" };
            if (Model.Length > 0)
            {
                delen.Add(Model);
            }

            if (Groep is not null)
            {
                delen.Add(Verborgen ? $"{Groep.Naam} (uit)" : Groep.Naam);
            }

            if (Labels.Count > 0)
            {
                delen.Add(string.Join(", ", Labels));
            }

            return string.Join("\n", delen);
        }
    }

    public ImageSource? Miniatuur { get; private set; }

    public static string Naam(Inhoudsoort soort) => soort switch
    {
        Inhoudsoort.Beeld => "Beeld",
        Inhoudsoort.Video => "Video",
        Inhoudsoort.Film => "Film",
        Inhoudsoort.Castbeeld => "Castbeeld",
        Inhoudsoort.Sleutelbeeld => "Sleutelbeeld",
        Inhoudsoort.Werkmap => "Werkmap",
        _ => "Scène",
    };

    public void ZetIndeling(Inhoudsgroep? groep, IReadOnlyList<string> labels)
    {
        Groep = groep;
        Labels = labels;
        Meld(nameof(Onderschrift));
    }

    /// <summary>Haalt de miniatuur op (bij een video een beeld uit de video, via Windows). Eén keer per item.</summary>
    public async Task LaadMiniatuurAsync()
    {
        if (_laadt || Miniatuur is not null || IsWerkmap)
        {
            return;
        }

        _laadt = true;
        await Laadslot.WaitAsync();
        try
        {
            if (!IsVideo)
            {
                Miniatuur = await Onderdelen.LaadBeeldAsync(Bestand, 300);
            }
            else
            {
                var bestand = await StorageFile.GetFileFromPathAsync(Bestand);
                using var klein = await bestand.GetThumbnailAsync(ThumbnailMode.SingleItem, 300);
                if (klein is { Type: ThumbnailType.Image })
                {
                    var beeld = new BitmapImage();
                    await beeld.SetSourceAsync(klein);
                    Miniatuur = beeld;
                }
            }

            Meld(nameof(Miniatuur));
        }
        catch (Exception)
        {
            // Zonder miniatuur blijft het vak leeg; titel en soort staan eronder.
        }
        finally
        {
            Laadslot.Release();
            _laadt = false;
        }
    }

    private void Meld(string eigenschap) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(eigenschap));
}
