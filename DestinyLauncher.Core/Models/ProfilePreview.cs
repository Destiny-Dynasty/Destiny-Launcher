namespace DestinyLauncher.Models;

internal readonly record struct ProfilePreview(string Input, string Original, bool Editing)
{
    internal const string Glyph = "M12 3 A4 4 0 1 1 12 11 A4 4 0 1 1 12 3 M4 21 V19 A6 6 0 0 1 10 13 H14 A6 6 0 0 1 20 19 V21 Z";
    internal string Name => Input.Trim();
    internal bool Valid => LauncherConfig.ValidPlayerName(Name);
    internal bool Error => Editing && !Valid;
    internal string DisplayName => Valid ? Name : "Jugador";
    internal string Initial => Valid ? Name[..1].ToUpperInvariant() : "D";
    internal bool ShowPortrait => Valid && Name.Equals(Original, StringComparison.OrdinalIgnoreCase);
    internal string Hint => !Error ? "De 3 a 16 letras, números o guiones bajos."
        : Name.Length < 3 ? "Escribe al menos 3 caracteres."
        : "Usa solo letras de la A a la Z, números o guiones bajos.";
}
