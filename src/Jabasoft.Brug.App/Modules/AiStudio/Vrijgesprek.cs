using System.Diagnostics;
using Jabasoft.Brug.App.Diensten;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>
/// Een gewoon gesprek met het model, zonder projectcontext: voor AI Studio › Chat (het chatmodel) en voor het tabblad
/// Afbeelding van de Assistent (het codemodel, zodat het een ontwerp kan nabouwen). Afbeeldingen beschrijft eerst het
/// beeldmodel; het antwoord komt streamend binnen en elke beurt wordt bewaard. Overgenomen uit Dailychat.
/// </summary>
public sealed class Vrijgesprek
{
    private readonly Gespreksvak _vak;
    private readonly string _taak;
    private readonly string _onderdeel;
    private readonly List<Modelvraag.Bericht> _verloop = [];

    public Vrijgesprek(Gespreksvak vak, string taak, string onderdeel)
    {
        _vak = vak;
        _taak = taak;
        _onderdeel = onderdeel;
        vak.Behandel = VraagAsync;
        vak.Gewist += (_, _) => _verloop.Clear();
        vak.Hersteld += (_, beurten) =>
        {
            _verloop.Clear();
            _verloop.AddRange(beurten.Select(b => new Modelvraag.Bericht(b.Rol, b.ModelTekst ?? b.Tekst)));
        };
    }

    /// <summary>De laatste vraag (zoals het model hem kreeg) en het laatste antwoord; null als er nog geen antwoord is.</summary>
    public (string Vraag, string Antwoord)? Laatste =>
        _verloop.Count >= 2 && _verloop[^1].Role == "assistant" && _verloop[^2].Role == "user"
            ? (_verloop[^2].Content, _verloop[^1].Content)
            : null;

    private async Task VraagAsync(Vraagstuk vraag)
    {
        var weergave = vraag.Tekst;
        if (vraag.Beelden.Count > 0)
        {
            weergave += $"\n📎 {vraag.Beelden.Count} afbeelding(en) bijgevoegd";
        }

        if (vraag.Html is not null)
        {
            weergave += "\n📎 HTML bijgevoegd";
        }

        var modelVraag = vraag.Html is null
            ? vraag.Tekst
            : $"{vraag.Tekst}\n\n[Eerder gegenereerde HTML, ter referentie:\n```html\n{vraag.Html}\n```]";

        _vak.Toon("user", weergave);
        var klok = Stopwatch.StartNew();

        var (keuze, kiesFout) = await Modelvraag.KiesAsync(_taak);
        if (keuze is null)
        {
            await MislukAsync(weergave, modelVraag, kiesFout ?? "Er staat geen model ingesteld (Broker › Instellingen).");
            return;
        }

        long beeldTokens = 0;
        if (vraag.Beelden.Count > 0)
        {
            var (beschrijving, tokens, ontwerp, beeldFout) = await Beeldbeschrijver.BeschrijfAsync(Projectgesprek.Applicatie, vraag.Tekst, vraag.Beelden, _vak.Meld);
            if (beeldFout is not null)
            {
                await MislukAsync(weergave, modelVraag, beeldFout);
                return;
            }

            beeldTokens = tokens;
            modelVraag = Beeldbeschrijver.Verrijk(modelVraag, beschrijving, ontwerp);
        }

        _vak.Meld($"{keuze.Model} denkt na…");
        var berichten = new List<Modelvraag.Bericht>(_verloop) { new("user", modelVraag) };
        var blok = _vak.Toon("assistant", "…");
        var uitkomst = await Modelvraag.VraagAsync(keuze, berichten, Projectgesprek.Applicatie, _onderdeel, blok.Zet, stop: vraag.Stop);

        if (uitkomst.Antwoord is not { } antwoord)
        {
            _vak.HaalWeg(blok);
            await MislukAsync(weergave, modelVraag, uitkomst.Fout ?? "Het model gaf geen antwoord.");
            return;
        }

        blok.Zet(antwoord);
        var totaal = beeldTokens + uitkomst.Tokens;
        blok.Onderschrift(uitkomst.Model, totaal);
        _verloop.Add(new Modelvraag.Bericht("user", modelVraag));
        _verloop.Add(new Modelvraag.Bericht("assistant", antwoord));

        await _vak.BewaarAsync(new Beurt("user", weergave, modelVraag == weergave ? null : modelVraag));
        await _vak.BewaarAsync(new Beurt("assistant", antwoord, null, uitkomst.Model, totaal));
        _vak.Meld($"Antwoord van {uitkomst.Model}: {totaal} tokens in {klok.Elapsed.TotalSeconds:0.#} s.");
        App.AppLog.Schrijf("aistudio", $"{_onderdeel}: antwoord van {uitkomst.Model}, {totaal} tokens in {klok.Elapsed.TotalSeconds:0.#} s");
    }

    /// <summary>
    /// Geen antwoord: de reden staat als melding in het gesprek (en wordt bewaard, zodat je later ziet wat er gebeurde),
    /// maar de vraag gaat niet in het verloop: het model hoeft een vraag zonder antwoord niet terug te krijgen.
    /// </summary>
    private async Task MislukAsync(string weergave, string modelVraag, string tekst)
    {
        _vak.Toon("melding", tekst);
        _vak.Meld("");
        App.AppLog.Schrijf("aistudio", $"{_onderdeel}: geen antwoord - {tekst}");
        await _vak.BewaarAsync(new Beurt("user", weergave, modelVraag == weergave ? null : modelVraag));
        await _vak.BewaarAsync(new Beurt("melding", tekst));
    }
}
