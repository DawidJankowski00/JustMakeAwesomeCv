using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Users;

namespace Jmac.Desktop.Core.Profile;

/// <summary>A text of the profile in one language (pl or en), to propose in the other one.</summary>
public sealed record TextToTranslate(string Key, string From, string Text);

/// <summary>
/// The proposal for a text. <see cref="Text"/> is null when there is none: the AI gave none, or the translation lost a number,
/// technology or name of the source (<see cref="Missing"/>) or added one (<see cref="Added"/>), so the API did not use it.
/// </summary>
public sealed record TextProposal(string Key, string? Text, IReadOnlyList<string> Missing, IReadOnlyList<string> Added);

/// <summary>
/// Proposes the other language of profile texts with the AI chosen in the settings (the server's or Claude Code); the API
/// checks every proposal. Nothing is saved.
/// </summary>
/// <remarks>
/// Throws <see cref="ApiUnavailableException"/> (no server, the AI's limit), <see cref="ApiRejectedException"/> (code
/// <c>ai_not_configured</c>: no AI is set up), <see cref="SessionExpiredException"/> and <see cref="LocalAiException"/>.
/// </remarks>
public interface IProfileTranslator
{
    Task<IReadOnlyList<TextProposal>> TranslateAsync(IReadOnlyList<TextToTranslate> texts, CancellationToken cancellationToken);
}

public static class ProfileTranslation
{
    /// <summary>The API's limits of one request (more texts are sent in several).</summary>
    public const int MaxTexts = 40;

    public const int MaxTotalLength = 20_000;

    /// <summary>The problem code of an API without any AI set up.</summary>
    public const string NotConfigured = "ai_not_configured";

    /// <summary>Why a text got no proposal.</summary>
    public static string Reason(TextProposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var facts = proposal.Missing.Concat(proposal.Added).ToList();
        return facts.Count > 0 ? Texts.Format("translate.changed", string.Join(", ", facts)) : Texts.Get("translate.none");
    }

    /// <summary>What the user sees when asking failed.</summary>
    public static string Failure(Exception failure) => failure switch
    {
        ApiRejectedException { Code: NotConfigured } => Texts.Get("translate.setup"),
        LocalAiException local => Texts.Get($"fill.local.{local.Code}"),
        ApiUnavailableException => Texts.Get("fill.unavailable"),
        SessionExpiredException => Texts.Get("error.sessionExpired"),
        _ => Texts.Get("translate.failed"),
    };

    /// <summary>Texts grouped into requests within the API's limits.</summary>
    public static IReadOnlyList<IReadOnlyList<TextToTranslate>> Batches(IReadOnlyList<TextToTranslate> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        var batches = new List<IReadOnlyList<TextToTranslate>>();
        var current = new List<TextToTranslate>();
        var length = 0;
        foreach (var text in texts)
        {
            if (current.Count > 0 && (current.Count >= MaxTexts || length + text.Text.Length > MaxTotalLength))
            {
                batches.Add(current);
                current = [];
                length = 0;
            }

            current.Add(text);
            length += text.Text.Length;
        }

        if (current.Count > 0)
        {
            batches.Add(current);
        }

        return batches;
    }
}
