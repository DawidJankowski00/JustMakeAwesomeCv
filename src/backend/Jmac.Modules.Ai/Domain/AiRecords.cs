using Jmac.SharedKernel.Domain;
using Jmac.SharedKernel.Users;

namespace Jmac.Modules.Ai.Domain;

/// <summary>
/// A stored extraction result. The same input with the same prompt version and model is answered from
/// here, so a repeated offer never costs a request.
/// </summary>
public sealed class AiExtraction : UserOwnedEntity
{
    private AiExtraction()
    {
    }

    public AiExtraction(
        Guid id, Guid userId, string inputHash, string provider, string model, string promptVersion,
        string output, int? inputTokens, int? outputTokens, int durationMs)
        : base(id, userId)
    {
        InputHash = inputHash;
        Provider = provider;
        Model = model;
        PromptVersion = promptVersion;
        Output = output;
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
        DurationMs = durationMs;
    }

    /// <summary>SHA-256 (hex) of the normalized input.</summary>
    public string InputHash { get; private set; } = string.Empty;

    public string Provider { get; private set; } = string.Empty;

    public string Model { get; private set; } = string.Empty;

    public string PromptVersion { get; private set; } = string.Empty;

    /// <summary>The validated result as JSON.</summary>
    public string Output { get; private set; } = string.Empty;

    public int? InputTokens { get; private set; }

    public int? OutputTokens { get; private set; }

    public int DurationMs { get; private set; }
}

/// <summary>
/// A stored CV tailoring proposal for an offer: the same offer text, profile library and language with
/// the same prompt version and model are answered from here.
/// </summary>
public sealed class AiTailoring : UserOwnedEntity
{
    private AiTailoring()
    {
    }

    public AiTailoring(
        Guid id, Guid userId, Guid offerId, string inputHash, string provider, string model, string promptVersion,
        string selection, int? inputTokens, int? outputTokens, int durationMs)
        : base(id, userId)
    {
        OfferId = offerId;
        InputHash = inputHash;
        Provider = provider;
        Model = model;
        PromptVersion = promptVersion;
        Selection = selection;
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
        DurationMs = durationMs;
    }

    public Guid OfferId { get; private set; }

    /// <summary>SHA-256 (hex) of the offer text, the profile library and the language.</summary>
    public string InputHash { get; private set; } = string.Empty;

    public string Provider { get; private set; } = string.Empty;

    public string Model { get; private set; } = string.Empty;

    public string PromptVersion { get; private set; } = string.Empty;

    /// <summary>The validated selection (library IDs) as JSON.</summary>
    public string Selection { get; private set; } = string.Empty;

    public int? InputTokens { get; private set; }

    public int? OutputTokens { get; private set; }

    public int DurationMs { get; private set; }
}

/// <summary>Requests and tokens of one user on one quota day, per feature (per-user daily quota).</summary>
public sealed class AiUsageDaily : IUserOwned
{
    private AiUsageDaily()
    {
    }

    public AiUsageDaily(Guid userId, DateOnly day, string feature)
    {
        UserId = userId;
        Day = day;
        Feature = feature;
    }

    public Guid UserId { get; private set; }

    public DateOnly Day { get; private set; }

    public string Feature { get; private set; } = string.Empty;

    public int Requests { get; }

    public long InputTokens { get; }

    public long OutputTokens { get; }
}

/// <summary>
/// Requests sent to one model on one quota day by all users together: the provider's daily limit is
/// per project, so it survives restarts here instead of in memory.
/// </summary>
public sealed class AiModelUsageDaily
{
    private AiModelUsageDaily()
    {
    }

    public AiModelUsageDaily(DateOnly day, string provider, string model)
    {
        Day = day;
        Provider = provider;
        Model = model;
    }

    public DateOnly Day { get; private set; }

    public string Provider { get; private set; } = string.Empty;

    public string Model { get; private set; } = string.Empty;

    public int Requests { get; }

    /// <summary>Set when the provider itself reported the daily limit as reached.</summary>
    public bool Exhausted { get; }
}
