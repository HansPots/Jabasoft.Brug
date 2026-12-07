using Microsoft.UI.Xaml;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// Volgt de prompt die een scherm in de wachtrij zette en meldt het scherm elke verandering, tot hij klaar, mislukt,
/// gestopt of uit de lijst gehaald is (dan is de taak null). Ging je intussen naar een ander scherm, dan krijgt het
/// scherm de stand zodra het weer in beeld is; anders staat het resultaat op de wachtrijpagina.
/// </summary>
public sealed class Promptvolger
{
    private readonly Action<WachtrijTaak?> _stand;
    private WachtrijOpdracht? _opdracht;

    public Promptvolger(FrameworkElement scherm, Action<WachtrijTaak?> stand)
    {
        _stand = stand;
        scherm.Loaded += (_, _) =>
        {
            Beeldwachtrij.Veranderd += Kijk;
            Kijk();
        };
        scherm.Unloaded += (_, _) => Beeldwachtrij.Veranderd -= Kijk;
    }

    /// <summary>Zet de omschrijving in de wachtrij en volgt hem; een eerder gevolgde prompt blijft in de lijst staan.</summary>
    public void Vraag(string omschrijving, Promptsoort soort, string? beeldmodel = null, string? taalmodel = null)
    {
        _opdracht = Beeldwachtrij.VoegPromptToe(omschrijving, soort, beeldmodel, taalmodel);
        Kijk();
    }

    public void Stop()
    {
        if (_opdracht is { } opdracht)
        {
            Beeldwachtrij.StopPrompt(opdracht);
        }
    }

    /// <summary>Wat het scherm kan tonen zolang de prompt nog niet klaar is.</summary>
    public static string Wachttekst(WachtrijTaak taak) => taak.Status == WachtrijTaak.Bezig
        ? "Het taalmodel schrijft de prompt…"
        : Beeldwachtrij.Gepauzeerd
            ? "In de wachtrij gezet, maar die is gepauzeerd: druk op Hervat bij ImageFunn › Wachtrij."
            : "In de wachtrij gezet; gaat voor bij de volgende modelwissel.";

    private void Kijk()
    {
        if (_opdracht is not { } opdracht)
        {
            return;
        }

        var taak = Beeldwachtrij.Opdrachten.Contains(opdracht) ? opdracht.Taken.FirstOrDefault() : null;
        if (taak is null || taak.Status is WachtrijTaak.Klaar or WachtrijTaak.Mislukt or WachtrijTaak.Gestopt)
        {
            _opdracht = null;
        }

        _stand(taak);
    }
}
