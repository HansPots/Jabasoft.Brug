namespace Jabasoft.Brug.App.Paginas;

/// <summary>
/// Een scherm (of zijn inhoud) met schuifbare blokken, meestal een <see cref="Layout.Blokkenraster"/>. Rechtsklik op
/// de verversknop in de actiebalk zet de blokken terug op hun basismaten; gewoon klikken blijft verversen.
/// </summary>
public interface IIndeling
{
    void ZetIndelingTerug();
}
