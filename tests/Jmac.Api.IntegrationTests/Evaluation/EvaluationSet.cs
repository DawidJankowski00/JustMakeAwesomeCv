using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;

namespace Jmac.Api.IntegrationTests.Evaluation;

/// <summary>A salary range the extraction may report (the first contract type with a range, as the prompt asks).</summary>
public sealed record ExpectedSalary(decimal Min, decimal Max, string Currency, string Period);

/// <summary>
/// What a correct extraction contains. Every field lists the accepted answers (<c>null</c> = "not stated");
/// text fields match when the answer contains one of them as a phrase. <see cref="Skills"/> are the key
/// technologies the extraction must find, each with alternative names separated by <c>|</c>.
/// </summary>
public sealed record ExpectedExtraction(
    IReadOnlyList<string?> Title,
    IReadOnlyList<string?> Company,
    IReadOnlyList<string?> Location,
    IReadOnlyList<string> WorkMode,
    IReadOnlyList<string?> Seniority,
    IReadOnlyList<ExpectedSalary?> Salary,
    IReadOnlyList<string> Language,
    IReadOnlyList<string> Skills);

/// <summary>
/// One offer of the evaluation set: a real offer (anonymized: employer names, addresses, links and contacts
/// replaced or removed), the portal it came from, and the expected extraction.
/// </summary>
public sealed record EvaluationOffer(string Id, string Portal, string Format, string Text, ExpectedExtraction Expected)
{
    /// <summary>The offer's address in the run: unique per offer, so recorded answers can be matched to it.</summary>
    public string Url => $"https://evaluation.example/offers/{Id}";

    public string Title => Expected.Title.FirstOrDefault(title => title is not null) ?? "Offer";

    /// <summary>The employer the offer is saved with (the anonymized name, or a placeholder when none is stated).</summary>
    public string Company => Expected.Company.FirstOrDefault(company => company is not null) ?? $"Employer {Id}";
}

/// <summary>
/// One repository of the evaluation set (written for it, in the style of small public repositories): the technologies a
/// description must find, each with alternative names separated by <c>|</c>, and words that must never appear in it.
/// </summary>
public sealed record EvaluationRepository(
    string Id, string Name, string? Description, IReadOnlyList<string> Languages, IReadOnlyList<string> Topics, string? Readme,
    IReadOnlyList<string> Technologies, IReadOnlyList<string> Forbidden);

/// <summary>The AI evaluation set in <c>tests/fixtures/ai-evaluation</c>.</summary>
public static class EvaluationSet
{
    public static string OffersDirectory => Path.Combine(AppContext.BaseDirectory, "fixtures", "ai-evaluation", "offers");

    /// <summary>The CVMaker sample whose facts fill the profile library the tailoring chooses from.</summary>
    public static string ProfilePath => Path.Combine(AppContext.BaseDirectory, "fixtures", "cvmaker", "sample-pl.json");

    public static string RepositoriesDirectory => Path.Combine(AppContext.BaseDirectory, "fixtures", "ai-evaluation", "repositories");

    public static IReadOnlyList<EvaluationRepository> LoadRepositories() =>
        [.. Directory.GetFiles(RepositoriesDirectory, "repo-*.json")
            .Order(StringComparer.Ordinal)
            .Select(path => JsonSerializer.Deserialize<EvaluationRepository>(File.ReadAllText(path), HttpJson.Options)
                ?? throw new InvalidDataException($"{path} is empty."))];

    public static IReadOnlyList<EvaluationOffer> Load() =>
        [.. Directory.GetFiles(OffersDirectory, "offer-*.json")
            .Order(StringComparer.Ordinal)
            .Select(path => JsonSerializer.Deserialize<EvaluationOffer>(File.ReadAllText(path), HttpJson.Options)
                ?? throw new InvalidDataException($"{path} is empty."))];
}
