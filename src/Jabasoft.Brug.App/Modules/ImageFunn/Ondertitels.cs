using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>Een regel uit een ondertitelbestand: nummer, tijdregel en tekst (meerdere regels met \n).</summary>
public sealed record Ondertitelregel(int Nummer, string Tijd, string Tekst);

/// <summary>
/// Leest en schrijft SRT-ondertitels. De tijdcodes en nummers blijven buiten het taalmodel:
/// het model krijgt alleen de tekst, met het nummer als sleutel, en de vertaling gaat er
/// daarna weer onder.
/// </summary>
public static partial class Ondertitels
{
    [GeneratedRegex(@"^\d{1,2}:\d{2}:\d{2}[,.]\d{1,3}\s*-->\s*\d{1,2}:\d{2}:\d{2}[,.]\d{1,3}")]
    private static partial Regex TijdPatroon();

    /// <summary>
    /// Leest SRT-tekst. Geeft een lege lijst als dit geen SRT is (dan wordt het als gewone tekst vertaald).
    /// Een ontbrekend of dubbel nummer wordt opnieuw doorgeteld, de tijdregel is leidend.
    /// </summary>
    public static IReadOnlyList<Ondertitelregel> Lees(string tekst)
    {
        var regels = new List<Ondertitelregel>();
        var blokken = Regex.Split(tekst.Replace("\r\n", "\n").Replace('\r', '\n').TrimStart('﻿').Trim(), @"\n\s*\n");
        foreach (var blok in blokken)
        {
            var lijnen = blok.Split('\n').Select(l => l.TrimEnd()).ToList();
            var tijdIndex = lijnen.FindIndex(l => TijdPatroon().IsMatch(l.Trim()));
            if (tijdIndex < 0 || tijdIndex > 1)
            {
                // Geen tijdregel: geen SRT, of een kapot blok. Eén kapot blok mag het geheel niet ongeldig maken,
                // maar een bestand zonder één geldig blok is geen SRT.
                continue;
            }

            var nummer = tijdIndex == 1 && int.TryParse(lijnen[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
                ? n
                : regels.Count + 1;
            var inhoud = string.Join("\n", lijnen.Skip(tijdIndex + 1)).Trim();
            regels.Add(new Ondertitelregel(nummer, lijnen[tijdIndex].Trim(), inhoud));
        }

        // Nummers uniek maken: het model vindt zijn antwoord terug op nummer.
        var gezien = new HashSet<int>();
        for (var i = 0; i < regels.Count; i++)
        {
            if (!gezien.Add(regels[i].Nummer))
            {
                regels[i] = regels[i] with { Nummer = i + 1 };
                gezien.Add(i + 1);
            }
        }

        return regels;
    }

    /// <summary>Schrijft de regels als SRT, genummerd van 1.</summary>
    public static string Schrijf(IEnumerable<Ondertitelregel> regels)
    {
        var uit = new StringBuilder();
        var teller = 0;
        foreach (var regel in regels)
        {
            teller++;
            uit.Append(teller).Append("\r\n").Append(regel.Tijd).Append("\r\n").Append(regel.Tekst.Replace("\n", "\r\n")).Append("\r\n\r\n");
        }

        return uit.ToString();
    }

    /// <summary>
    /// Verdeelt een tekst over maximaal twee regels van ongeveer <paramref name="breedte"/> tekens,
    /// op een spatie bij het midden. Korte teksten en teksten die al uit meerdere regels bestaan blijven staan.
    /// </summary>
    public static string Verdeel(string tekst, int breedte = 42)
    {
        tekst = tekst.Trim();
        if (tekst.Contains('\n') || tekst.Length <= breedte)
        {
            return tekst;
        }

        var midden = tekst.Length / 2;
        var links = tekst.LastIndexOf(' ', midden);
        var rechts = tekst.IndexOf(' ', midden);
        var knip = links < 0 ? rechts : rechts < 0 ? links : (midden - links <= rechts - midden ? links : rechts);
        return knip < 0 ? tekst : tekst[..knip].TrimEnd() + "\n" + tekst[(knip + 1)..].TrimStart();
    }
}
