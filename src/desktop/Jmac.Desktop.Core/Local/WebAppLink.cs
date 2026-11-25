namespace Jmac.Desktop.Core.Local;

/// <summary>
/// The address the web app's sign-in button opens: <c>justmakeawsomecv://open-web?return=/cvs</c>. Any web page can try to
/// open it, so nothing but a page of the web app to return to is taken from it.
/// </summary>
public static class WebAppLink
{
    public const string Scheme = "justmakeawsomecv";

    public const string OpenAction = "open-web";

    public const string DefaultReturnPath = "/cvs";

    private const int MaxReturnPathLength = 512;

    /// <summary>Whether a start argument is an address of the app (also one it does not know).</summary>
    public static bool IsLink(string? argument) =>
        argument is not null && argument.StartsWith(Scheme + ":", StringComparison.OrdinalIgnoreCase);

    /// <summary>The page to open, or null when the arguments ask for something else.</summary>
    public static string? FindReturnPath(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return arguments is [{ } only] ? ReturnPath(only) : null;
    }

    /// <summary>The page to open for the open-web address (the list of CVs when none, or not a page of the web app), else null.</summary>
    public static string? ReturnPath(string argument)
    {
        ArgumentNullException.ThrowIfNull(argument);
        if (!IsLink(argument)
            || !Uri.TryCreate(argument, UriKind.Absolute, out var link)
            || !string.Equals(link.Host, OpenAction, StringComparison.OrdinalIgnoreCase)
            || link.AbsolutePath is not ("" or "/")
            || link.UserInfo.Length > 0
            || !link.IsDefaultPort
            || link.Fragment.Length > 0)
        {
            return null;
        }

        const string Return = "return=";
        var wanted = link.Query.TrimStart('?').Split('&').FirstOrDefault(part => part.StartsWith(Return, StringComparison.Ordinal));
        return wanted is null ? DefaultReturnPath : SafeReturnPath(Uri.UnescapeDataString(wanted[Return.Length..]));
    }

    /// <summary>The same rule as the web app's <c>safeReturnPath</c>: a path of the same site, never the sign-in page.</summary>
    public static string SafeReturnPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var safe = path.Length <= MaxReturnPathLength
            && path.StartsWith('/')
            && !path.StartsWith("//", StringComparison.Ordinal)
            && !path.Contains('\\', StringComparison.Ordinal)
            && !path.Any(char.IsControl)
            && !IsSignIn(path);
        return safe ? path : DefaultReturnPath;
    }

    private static bool IsSignIn(string path) =>
        path.StartsWith("/signin", StringComparison.Ordinal) && (path.Length == "/signin".Length || path["/signin".Length] is '?' or '#' or '/');
}

/// <summary>The page of the web app to open once the app has started (set by the start, taken once).</summary>
public sealed class PendingWebApp
{
    private string? _returnPath;

    public void Set(string? returnPath) => Volatile.Write(ref _returnPath, returnPath);

    public string? Take() => Interlocked.Exchange(ref _returnPath, null);
}
