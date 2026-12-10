# Jabasoft.Brug — regels voor lokale AI (Goose, Hermes)

Dit is de echte Jabasoft-app (WinUI 3, C#, .NET 10). Lees dit hele bestand voordat je iets doet, en volg het
precies. Claude controleert achteraf alles wat je gedaan hebt; houd het dus klein en navolgbaar.

## 1. Begin altijd op een eigen tak

- Werk nooit rechtstreeks op `main`. Maak aan het begin van een opdracht een eigen tak vanaf `main`:
  `git switch -c model/JJJJ-MM-DD-korte-omschrijving` (bijvoorbeeld `model/2026-12-11-menu-kleuren`).
- Eén opdracht = één tak. Ga voor een nieuwe opdracht eerst terug naar `main` (`git switch main`).
- Niet samenvoegen in `main`, niet pushen, geen tags maken of verwijderen, geen geschiedenis herschrijven
  (geen `reset --hard`, `rebase`, `push --force`, `commit --amend` op bestaande commits).
- De tag `terugzetpunt-2026-12-10` is het vaste terugzetpunt. Raak hem nooit aan.

## 2. Na elke afgeronde wijziging

1. Bouwen: `dotnet build Jabasoft.Brug.slnx -c Debug` (altijd de oplossing, nooit het losse projectbestand).
   Staat de Brug open en blokkeert die de build, sluit dan eerst `Jabasoft.Brug`.
2. Versie: verhoog het laatste cijfer van `<Version>` in `src/Jabasoft.Brug.App/Jabasoft.Brug.App.csproj` met 1.
3. Werklog: voeg bovenaan in `WERKLOG.md` een blok toe (vorm staat in dat bestand).
4. Committen: `git add -A` en `git commit` met een Nederlandse boodschap die zegt wat er veranderd is,
   met de versie erin, bijvoorbeeld `Menu: kleuren van de knoppen aangepast (2.0.0.123)`.

Lukt bouwen niet en kom je er niet uit: commit dan toch, zet in het werklog "BOUWT NIET" en wat er misgaat,
en stop.

## 3. Wat je niet doet

- Niets buiten `D:\Repos\Jabasoft.Brug` aanpassen, tenzij de opdracht een ander project noemt.
- `Jabasoft.Broker` nooit starten of stoppen; de broker hoort bij de gebruiker.
- Geen bestanden of mappen in `D:\JabasoftDeBrug` (de gegevens van de gebruiker) verwijderen of leegmaken.
- Geen databasetabellen of -schema's verwijderen. Een nieuwe tabel of kolom mag, met een migratie of script dat
  in de repo staat en in het werklog genoemd wordt.
- Geen pakketten (NuGet) toevoegen of bijwerken zonder dat de opdracht erom vraagt.
- Geen bestanden verwijderen die je niet zelf in deze opdracht gemaakt hebt, tenzij de opdracht het vraagt.

## 4. Afspraken in de code

- Taal in code, commentaar en schermen is Nederlands.
- Pagina's tekenen meteen met "Ophalen…", halen hun bronnen tegelijk op en elk onderdeel vult zichzelf.
- Elke databasetabel heeft `CreatedAtUtc` en `UpdatedAtUtc` als laatste kolommen, door de database gevuld.
- Lees een bestand altijd opnieuw vlak voordat je het aanpast, en pas alleen aan wat nodig is: schrijf nooit een
  heel bestaand bestand opnieuw.
