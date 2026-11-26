using Jabasoft.Brug.App.Modules.ImageFunn;

namespace Jabasoft.Brug.App.Modules.TabStudio;

/// <summary>
/// TabStudio en ImageFunn op één videokaart (12 GB), tot de broker in fase 6 de GPU-beurt regelt:
/// - begint ImageFunn een opdracht terwijl de leerdata van TabStudio loopt (Demucs, noten horen, tab lezen), dan zet de
///   Brug die wachtrij op pauze met <see cref="Reden"/>; is de beeldservice klaar (geen model meer geladen, of gestopt),
///   dan hervat de Brug hem vanzelf;
/// - begint TabStudio zelf zwaar werk (een nieuwe tab, de leerdata hervatten), dan vraagt de Brug de beeldservice eerst
///   zijn model los te laten; loopt daar nog een opdracht, dan gebeurt er niets.
/// Alleen een pauze met <see cref="Reden"/> wordt vanzelf hervat: een pauze van de gebruiker blijft staan.
/// </summary>
public static class Videokaartdeling
{
    public const string Reden = "ImageFunn gebruikt de videokaart; TabStudio gaat vanzelf verder als die klaar is.";

    private static readonly TimeSpan Controle = TimeSpan.FromSeconds(30);
    private static readonly SemaphoreSlim Slot = new(1, 1);
    private static bool _wacht;

    /// <summary>ImageFunn begint een opdracht: de leerdata van TabStudio (als die loopt) even op pauze.</summary>
    public static async Task BeeldBegintAsync()
    {
        await Slot.WaitAsync().ConfigureAwait(false);
        try
        {
            if (await Tabservice.LeerdataAlsHijDraaitAsync().ConfigureAwait(false) is not { } overzicht)
            {
                return;
            }

            var gepauzeerd = false;
            foreach (var referenties in new[] { false, true })
            {
                var staatStil = referenties ? overzicht.GepauzeerdReferenties : overzicht.Gepauzeerd;
                var heeftWerk = overzicht.Videos.Any(v => v.Meetstuk == referenties && v.Status is "wachtrij" or "bezig");
                if (!staatStil && heeftWerk && await Tabservice.ZetPauzeZonderStartAsync(referenties, pauze: true, Reden).ConfigureAwait(false))
                {
                    gepauzeerd = true;
                }
            }

            if (gepauzeerd)
            {
                App.AppLog.Schrijf("tabstudio", "Leerdata op pauze: ImageFunn gebruikt de videokaart");
                if (!_wacht)
                {
                    _wacht = true;
                    _ = WachtOpBeeldAsync();
                }
            }
        }
        finally
        {
            Slot.Release();
        }
    }

    /// <summary>TabStudio begint zwaar werk: de beeldservice zijn model laten loslaten als hij niets doet.</summary>
    public static Task TabBegintAsync() => Beeldservice.MaakRuimteVoorTaalmodelAsync();

    /// <summary>
    /// Hervat wat de Brug zelf op pauze zette, als de beeldservice niets meer vasthoudt. Ook bij het starten van de
    /// tabservice: na een herstart van de Brug kan er nog zo'n pauze staan.
    /// </summary>
    public static async Task HervatAlsBeeldKlaarIsAsync()
    {
        if (await BeeldBezigAsync().ConfigureAwait(false))
        {
            if (!_wacht)
            {
                _wacht = true;
                _ = WachtOpBeeldAsync();
            }

            return;
        }

        await HervatOnzePauzeAsync().ConfigureAwait(false);
    }

    private static async Task WachtOpBeeldAsync()
    {
        try
        {
            while (await BeeldBezigAsync().ConfigureAwait(false))
            {
                await Task.Delay(Controle).ConfigureAwait(false);
            }

            await HervatOnzePauzeAsync().ConfigureAwait(false);
        }
        finally
        {
            _wacht = false;
        }
    }

    private static async Task<bool> BeeldBezigAsync() =>
        await Beeldservice.GezondheidAsync().ConfigureAwait(false) is { } gezond && (gezond.ModelGeladen || gezond.VideoModelGeladen);

    private static async Task HervatOnzePauzeAsync()
    {
        await Slot.WaitAsync().ConfigureAwait(false);
        try
        {
            if (await Tabservice.LeerdataAlsHijDraaitAsync().ConfigureAwait(false) is not { } overzicht)
            {
                return;
            }

            var hervat = false;
            if (overzicht.Gepauzeerd && overzicht.PauzeReden == Reden)
            {
                hervat |= await Tabservice.ZetPauzeZonderStartAsync(referenties: false, pauze: false).ConfigureAwait(false);
            }

            if (overzicht.GepauzeerdReferenties && overzicht.PauzeRedenReferenties == Reden)
            {
                hervat |= await Tabservice.ZetPauzeZonderStartAsync(referenties: true, pauze: false).ConfigureAwait(false);
            }

            if (hervat)
            {
                App.AppLog.Schrijf("tabstudio", "Leerdata hervat: de videokaart is weer vrij");
            }
        }
        finally
        {
            Slot.Release();
        }
    }
}
