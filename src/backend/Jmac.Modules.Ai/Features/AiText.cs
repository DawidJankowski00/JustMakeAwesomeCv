using System.Text.RegularExpressions;

namespace Jmac.Modules.Ai.Features;

/// <summary>Text helpers of the AI features: prompts, untrusted blocks and cleaning of model output.</summary>
internal static partial class AiText
{
    /// <summary>Plain text: no HTML elements, no control characters, single spaces, at most <paramref name="max"/> characters.</summary>
    public static string? Plain(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var plain = CollapseWhitespace(Tag().Replace(value, " ")).Trim();
        plain = new string(plain.Where(c => !char.IsControl(c)).ToArray());
        if (plain.Length == 0 || string.Equals(plain, "null", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return plain.Length <= max ? plain : plain[..max].TrimEnd();
    }

    public static string CollapseWhitespace(string value) => Whitespace().Replace(value, " ");

    /// <summary>
    /// Breaks up opening and closing <paramref name="tag"/> tags inside <paramref name="text"/>, so data put
    /// into a delimited block cannot end the block early and pose as instructions after it.
    /// </summary>
    public static string Defuse(string text, string tag) =>
        Regex.Replace(text, $"</?\\s*{Regex.Escape(tag)}", match => match.Value.Replace("<", "< ", StringComparison.Ordinal), RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));

    /// <summary>A prompt shipped with the module (<c>Prompts/*.md</c>).</summary>
    public static string ReadPrompt(string name)
    {
        var assembly = typeof(AiText).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith(name, StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Trim();
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    /// <summary>
    /// HTML elements only, with or without attributes: "Task&lt;Result&gt;", "IEnumerable&lt;T&gt;" or
    /// "&lt;3 years, salary &gt;10k" are text and stay (everything is shown as plain text anyway; this only
    /// keeps markup out of stored data).
    /// </summary>
    [GeneratedRegex(
        @"</?(?:a|abbr|b|big|blockquote|body|br|button|center|code|div|em|font|form|h[1-6]|head|hr|html|i|iframe|img|input|label|li|link|meta|object|ol|p|pre|s|script|small|span|strike|strong|style|sub|sup|svg|table|tbody|td|textarea|th|thead|title|tr|u|ul)(?:\s[^<>]{0,200})?/?>",
        RegexOptions.IgnoreCase)]
    private static partial Regex Tag();
}
