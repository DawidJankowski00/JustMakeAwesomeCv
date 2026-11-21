using System.Globalization;
using System.Resources;

namespace Jmac.Desktop.Core.Resources;

/// <summary>
/// Interface texts in English (Strings.resx) and Polish (Strings.pl.resx), in the current UI culture. A
/// missing text shows its key, so it is easy to spot.
/// </summary>
public static class Texts
{
    internal static ResourceManager Manager { get; } = new("Jmac.Desktop.Core.Resources.Strings", typeof(Texts).Assembly);

    public static string Get(string key) => Manager.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    public static string Format(string key, params object?[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), arguments);
}
