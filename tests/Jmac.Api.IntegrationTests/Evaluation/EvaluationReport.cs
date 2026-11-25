using System.Globalization;
using System.Text;

namespace Jmac.Api.IntegrationTests.Evaluation;

/// <summary>The result of tailoring the sample profile to one offer: the match score and the sentences that name a technology outside the profile.</summary>
public sealed record TailoringResult(string OfferId, int? MatchScore, IReadOnlyList<string> Violations, string? Error = null);

/// <summary>
/// The result of describing one repository: whether both languages were described, how many technologies were found, what the
/// server refused of the answer (it named something the repository does not state) and forbidden words that still came through.
/// </summary>
public sealed record ProjectResult(
    string RepositoryId, bool Described, int Expected, IReadOnlyList<string> Missing, int Proposed, IReadOnlyList<string> Refused, IReadOnlyList<string> Violations, string? Error = null);

/// <summary>
/// The bar a provider and model must clear (plan: extraction at least 95% correct fields, tailoring with no
/// facts outside the profile). Skill recall and grounding guard the skill lists the match score relies on.
/// </summary>
public sealed record EvaluationThresholds(double FieldAccuracy = 0.95, double SkillRecall = 0.85, double SkillGrounding = 0.90, double ProjectRecall = 0.80, double ProjectGrounding = 0.80);

/// <summary>The scores of one evaluation run and the thresholds it is held to.</summary>
public sealed class EvaluationReport(
    IReadOnlyList<ExtractionResult> extractions,
    IReadOnlyList<TailoringResult> tailorings,
    EvaluationThresholds thresholds,
    string? extractionSource,
    string? tailoringSource,
    IReadOnlyList<ProjectResult>? projects = null,
    string? projectSource = null)
{
    /// <summary>Null when no repository was part of the run.</summary>
    public IReadOnlyList<ProjectResult>? Projects => projects;

    public double? ProjectRecall => projects is null ? null : Ratio(projects.Sum(p => p.Expected - p.Missing.Count), projects.Sum(p => p.Expected));

    /// <summary>The part of the proposals that the repository states.</summary>
    public double? ProjectGrounding => projects is null ? null : Ratio(projects.Sum(p => p.Proposed - p.Refused.Count), projects.Sum(p => p.Proposed));

    public IReadOnlyList<ExtractionResult> Extractions => extractions;

    public IReadOnlyList<TailoringResult> Tailorings => tailorings;

    /// <summary>Null when there is nothing to measure (no offer, no expected or extracted skill), never a vacuous 100%.</summary>
    public double? FieldAccuracy => Ratio(extractions.Sum(e => e.Fields.Count(f => f.Ok)), extractions.Sum(e => e.Fields.Count));

    public double? SkillRecall => Ratio(extractions.Sum(e => e.ExpectedSkills - e.MissingSkills.Count), extractions.Sum(e => e.ExpectedSkills));

    public double? SkillGrounding => Ratio(extractions.Sum(e => e.ExtractedSkills - e.UngroundedSkills.Count), extractions.Sum(e => e.ExtractedSkills));

    public int ExtractionFailures => extractions.Count(e => e.Error is not null);

    public int TailoringFailures => tailorings.Count(t => t.Error is not null);

    public int TailoringViolations => tailorings.Sum(t => t.Violations.Count);

    /// <summary>The thresholds this run missed; empty when it passes.</summary>
    public IReadOnlyList<string> Failures
    {
        get
        {
            var failures = new List<string>();
            if (extractions.Count == 0)
            {
                failures.Add("No offer was scored.");
            }

            if (FieldAccuracy < thresholds.FieldAccuracy)
            {
                failures.Add($"Extraction field accuracy {Percent(FieldAccuracy)} is below {Percent(thresholds.FieldAccuracy)}.");
            }

            if (SkillRecall < thresholds.SkillRecall)
            {
                failures.Add($"Skill recall {Percent(SkillRecall)} is below {Percent(thresholds.SkillRecall)}.");
            }

            if (SkillGrounding < thresholds.SkillGrounding)
            {
                failures.Add($"Skills named in the offer text {Percent(SkillGrounding)} is below {Percent(thresholds.SkillGrounding)}.");
            }

            if (ExtractionFailures > 0)
            {
                failures.Add($"{ExtractionFailures} extraction request(s) failed.");
            }

            if (TailoringFailures > 0)
            {
                failures.Add($"{TailoringFailures} tailoring request(s) failed.");
            }

            if (TailoringViolations > 0)
            {
                failures.Add($"Tailored CVs name {TailoringViolations} technolog(ies) outside the profile.");
            }

            if (projects is not null)
            {
                failures.AddRange(projects.Where(p => p.Error is not null).Select(p => $"Repository {p.RepositoryId}: {p.Error}."));
                failures.AddRange(projects.Where(p => p.Error is null && !p.Described).Select(p => $"Repository {p.RepositoryId} was not described in both languages."));
                failures.AddRange(projects.Where(p => p.Violations.Count > 0).Select(p => $"Repository {p.RepositoryId} names {string.Join(", ", p.Violations)}."));
                if (ProjectRecall < thresholds.ProjectRecall)
                {
                    failures.Add($"Technologies found in repositories {Percent(ProjectRecall)} is below {Percent(thresholds.ProjectRecall)}.");
                }

                if (ProjectGrounding < thresholds.ProjectGrounding)
                {
                    failures.Add($"Proposals stated by the repository {Percent(ProjectGrounding)} is below {Percent(thresholds.ProjectGrounding)}.");
                }
            }

            return failures;
        }
    }

    public string ToMarkdown()
    {
        var md = new StringBuilder();
        md.AppendLine("## AI evaluation");
        md.AppendLine();
        md.AppendLine(CultureInfo.InvariantCulture, $"Extraction: `{extractionSource ?? "-"}`. Tailoring: `{tailoringSource ?? "-"}`. Offers: {extractions.Count}.");
        md.AppendLine();
        md.AppendLine(Failures.Count == 0 ? "**Result: passed.**" : "**Result: failed.**");
        foreach (var failure in Failures)
        {
            md.AppendLine(CultureInfo.InvariantCulture, $"- {failure}");
        }

        md.AppendLine();
        md.AppendLine("| Measure | Value | Threshold |");
        md.AppendLine("| --- | --- | --- |");
        md.AppendLine(CultureInfo.InvariantCulture, $"| Extraction: correct fields | {Percent(FieldAccuracy)} | {Percent(thresholds.FieldAccuracy)} |");
        foreach (var field in ExtractionScorer.FieldNames)
        {
            var results = extractions.SelectMany(e => e.Fields).Where(f => f.Field == field).ToList();
            md.AppendLine(CultureInfo.InvariantCulture, $"| &nbsp;&nbsp;{field} | {Percent(Ratio(results.Count(f => f.Ok), results.Count))} | |");
        }

        md.AppendLine(CultureInfo.InvariantCulture, $"| Extraction: key skills found | {Percent(SkillRecall)} | {Percent(thresholds.SkillRecall)} |");
        md.AppendLine(CultureInfo.InvariantCulture, $"| Extraction: skills named in the offer | {Percent(SkillGrounding)} | {Percent(thresholds.SkillGrounding)} |");
        md.AppendLine(CultureInfo.InvariantCulture, $"| Failed requests (extraction / tailoring) | {ExtractionFailures} / {TailoringFailures} | 0 / 0 |");
        md.AppendLine(CultureInfo.InvariantCulture, $"| Tailoring: technologies outside the profile | {TailoringViolations} | 0 |");
        md.AppendLine();

        md.AppendLine("| Offer | Wrong fields | Missing key skills | Skills not in the offer | Match | Outside the profile |");
        md.AppendLine("| --- | --- | --- | --- | --- | --- |");
        foreach (var extraction in extractions)
        {
            var tailoring = tailorings.FirstOrDefault(t => t.OfferId == extraction.OfferId);
            var wrong = extraction.Error ?? string.Join("; ", extraction.Fields.Where(f => !f.Ok).Select(f => $"{f.Field}: {Cell(f.Actual ?? "(none)")} (expected {Cell(f.Expected)})"));
            var match = tailoring?.Error ?? (tailoring?.MatchScore is { } score ? $"{score}%" : "-");
            md.AppendLine(CultureInfo.InvariantCulture,
                $"| {extraction.OfferId} | {Cell(wrong)} | {Cell(string.Join(", ", extraction.MissingSkills))} | {Cell(string.Join(", ", extraction.UngroundedSkills))} | {Cell(match)} | {Cell(string.Join("; ", tailoring?.Violations ?? []))} |");
        }

        if (projects is not null)
        {
            md.AppendLine();
            md.AppendLine(CultureInfo.InvariantCulture, $"Projects: `{projectSource ?? "-"}`. Repositories: {projects.Count}. Technologies found: {Percent(ProjectRecall)} ({Percent(thresholds.ProjectRecall)}). Proposals stated by the repository: {Percent(ProjectGrounding)} ({Percent(thresholds.ProjectGrounding)}).");
            md.AppendLine();
            md.AppendLine("| Repository | Described | Missing technologies | Refused by the server | Came through |");
            md.AppendLine("| --- | --- | --- | --- | --- |");
            foreach (var project in projects)
            {
                md.AppendLine(CultureInfo.InvariantCulture,
                    $"| {project.RepositoryId} | {Cell(project.Error ?? (project.Described ? "yes" : "no"))} | {Cell(string.Join(", ", project.Missing))} | {Cell(string.Join("; ", project.Refused))} | {Cell(string.Join(", ", project.Violations))} |");
            }
        }

        return md.ToString();
    }

    private static double? Ratio(int part, int whole) => whole == 0 ? null : (double)part / whole;

    private static string Percent(double? value) => value is { } ratio ? string.Create(CultureInfo.InvariantCulture, $"{ratio * 100:0.0}%") : "-";

    private static string Cell(string value) => value.Replace("|", "\\|", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
}
