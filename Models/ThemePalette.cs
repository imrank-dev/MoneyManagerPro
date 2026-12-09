namespace MoneyManagerPro.Models;

public sealed record ThemePalette(string Name, string Accent, string AccentSoft)
{
    public static IReadOnlyList<ThemePalette> All { get; } = new[]
    {
        new ThemePalette("Ocean Blue", "#2D5A9D", "#E7EFFA"),
        new ThemePalette("Forest Green", "#287A63", "#E3F2EC"),
        new ThemePalette("Royal Purple", "#6E56A5", "#EEE9F7"),
        new ThemePalette("Modern Teal", "#147D87", "#E1F2F3"),
        new ThemePalette("Graphite", "#4B5563", "#E9EDF1")
    };

    public static ThemePalette FromName(string? name) =>
        All.FirstOrDefault(palette => string.Equals(palette.Name, name, StringComparison.OrdinalIgnoreCase)) ?? All[0];
}
