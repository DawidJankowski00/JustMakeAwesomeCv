using System.Text.RegularExpressions;
using Jmac.Api.IntegrationTests.Evaluation;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Ai.Features;
using Jmac.Modules.Ai.GitHub;

namespace Jmac.Api.IntegrationTests;

/// <summary>The AI evaluation set and its runner, without a real model: the set's shape, the scoring, and a whole run against the Gemini fake.</summary>
[Collection(nameof(SharedAiState))]
public sealed partial class AiEvaluationTests(ApiFactory factory)
{
    private static readonly string[] WorkModes = [.. Enum.GetNames<ExtractedWorkMode>()];
    private static readonly string[] Periods = [.. Enum.GetNames<ExtractedSalaryPeriod>()];

    private static readonly IReadOnlyList<EvaluationOffer> Offers = EvaluationSet.Load();

    [Fact]
    public void The_set_holds_the_real_offers_with_complete_expectations()
    {
        Assert.True(Offers.Count >= 29, $"The set has {Offers.Count} offers.");
        Assert.Equal(Offers.Count, Offers.Select(o => o.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Contains(Offers, o => o.Format == "summary");
        Assert.Contains(Offers, o => o.Format == "page text");
        Assert.True(Offers.Select(o => o.Portal).Distinct(StringComparer.Ordinal).Count() >= 3);

        Assert.All(Offers, offer =>
        {
            var expected = offer.Expected;
            Assert.True(offer.Text.Length > 400, offer.Id);
            Assert.All(new[] { expected.Title, expected.Company, expected.Location, expected.Seniority }, accepted => Assert.NotEmpty(accepted));
            Assert.NotEmpty(expected.Salary);
            Assert.NotEmpty(expected.Skills);
            Assert.All(expected.WorkMode, mode => Assert.Contains(mode, WorkModes));
            Assert.All(expected.Language, language => Assert.Matches("^[a-z]{2}$", language));
            Assert.All(expected.Salary.OfType<ExpectedSalary>(), salary =>
            {
                Assert.Contains(salary.Period, Periods);
                Assert.True(salary.Min <= salary.Max, offer.Id);
            });
        });
    }

    [Fact]
    public void The_offer_texts_carry_no_links_or_contact_details()
    {
        Assert.All(Offers, offer =>
        {
            Assert.DoesNotContain("://", offer.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("www.", offer.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch(Email(), offer.Text);
            Assert.DoesNotMatch(Phone(), offer.Text);
        });
    }

    [Fact]
    public void Every_key_skill_is_named_in_its_offer()
    {
        Assert.All(Offers, offer => Assert.All(offer.Expected.Skills, skill =>
            Assert.True(skill.Split('|').Any(name => ExtractionScorer.IsNamedIn(offer.Text, name)), $"{offer.Id}: {skill}")));
    }

    [Fact]
    public void Scores_fields_by_accepted_answers_and_skills_by_name()
    {
        var offer = Offers.Single(o => o.Id == "27");
        var right = Response(
            title: "Software Engineer (Trading Development)",
            company: "Company 27",
            location: "Gdańsk",
            seniority: "Mid/Senior",
            salary: (110, 140, ExtractedSalaryPeriod.Hour),
            skills: [new("C#", null, null), new("ASP.NET Core Web API", null, null), new("Rabbit", null, "RabbitMQ"), new("SQL", null, null),
                new("Docker", null, null), new("Kubernetes", null, null), new("Azure", null, null), new("Terraform", null, null)]);

        var score = ExtractionScorer.Score(offer, right);

        Assert.All(score.Fields, field => Assert.True(field.Ok, $"{field.Field}: {field.Actual}"));
        Assert.Empty(score.MissingSkills);
        Assert.Equal(["Rabbit", "Terraform"], score.UngroundedSkills);

        var wrong = ExtractionScorer.Score(offer, Response(title: "Software Engineer", company: null, location: "Warszawa", seniority: null,
            salary: (110, 150, ExtractedSalaryPeriod.Hour), skills: [new("C#", null, null)], workMode: ExtractedWorkMode.Remote, language: "de"));

        Assert.Equal(["company", "location", "workMode", "seniority", "salary", "language"], wrong.Fields.Where(f => !f.Ok).Select(f => f.Field));
        Assert.Equal(6, wrong.MissingSkills.Count);
    }

    [Theory]
    [InlineData("Wymagamy ASP.NET Core i Web API na co dzień.", "ASP.NET Core Web API", true)]
    [InlineData("Google Workspace w biurze, a produkcja działa w Azure Cloud.", "Google Cloud", false)]
    [InlineData("Docker oraz Kubernetes.", "Docker", true)]
    [InlineData("Znajomość PostgreSQL.", "SQL", false)]
    public void Counts_a_skill_as_named_only_when_its_words_stand_together(string text, string skill, bool named)
    {
        Assert.Equal(named, ExtractionScorer.IsNamedIn(text, skill));
    }

    [Fact]
    public void An_empty_run_fails_and_nothing_measured_is_not_shown_as_100_percent()
    {
        var empty = new EvaluationReport([], [], new EvaluationThresholds(), null, null);

        Assert.Equal(["No offer was scored."], empty.Failures);
        Assert.Null(empty.FieldAccuracy);
        Assert.DoesNotContain("100.0%", empty.ToMarkdown(), StringComparison.Ordinal);

        var offer = Offers[0];
        var noSkills = new ExtractionResult(offer.Id, [.. ExtractionScorer.FieldNames.Select(f => new FieldResult(f, true, "x", "x"))], 3, ["a", "b", "c"], 0, []);
        var report = new EvaluationReport([noSkills], [new TailoringResult(offer.Id, 0, [])], new EvaluationThresholds(), "a", "b");

        Assert.Null(report.SkillGrounding);
        Assert.Contains("| Extraction: skills named in the offer | - |", report.ToMarkdown(), StringComparison.Ordinal);
        Assert.Contains(report.Failures, f => f.StartsWith("Skill recall 0.0%", StringComparison.Ordinal));
    }

    [Fact]
    public void The_report_fails_below_a_threshold_and_on_any_technology_outside_the_profile()
    {
        var offer = Offers[0];
        var perfect = new ExtractionResult(offer.Id, [.. ExtractionScorer.FieldNames.Select(f => new FieldResult(f, true, "x", "x"))], 3, [], 3, []);

        Assert.Empty(new EvaluationReport([perfect], [new TailoringResult(offer.Id, 80, [])], new EvaluationThresholds(), "a", "b").Failures);

        var report = new EvaluationReport(
            [perfect with { Fields = [.. perfect.Fields.Take(6), new FieldResult("language", false, "pl", "en")] }],
            [new TailoringResult(offer.Id, 80, ["summary: Rust"])],
            new EvaluationThresholds(),
            "a",
            "b");

        Assert.Equal(2, report.Failures.Count);
        Assert.Contains("85.7%", report.Failures[0], StringComparison.Ordinal);
        Assert.Contains("summary: Rust", report.ToMarkdown(), StringComparison.Ordinal);
        Assert.Contains("**Result: failed.**", report.ToMarkdown(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Runs_every_offer_through_the_api_and_scores_it()
    {
        foreach (var offer in Offers)
        {
            factory.Gemini.Answer(offer.Url, Extraction(offer.Expected));
            factory.Gemini.AnswerTailoring(offer.Company, Proposal());
        }

        var report = await new EvaluationRunner(() => factory.CreateClientForNewUser()).RunAsync(Offers, new EvaluationThresholds());

        Assert.True(report.Failures.Count == 0 && report.Extractions.All(e => e.Fields.All(f => f.Ok)), report.ToMarkdown());
        Assert.Equal(1, report.SkillRecall);
        Assert.Equal(1, report.SkillGrounding);
        Assert.Equal(Offers.Count, report.Tailorings.Count);
        Assert.All(report.Tailorings, t => Assert.NotNull(t.MatchScore));
        var markdown = report.ToMarkdown();
        Assert.Contains($"Gemini {GeminiFake.Model} {OfferExtractor.PromptVersion}", markdown, StringComparison.Ordinal);
        Assert.Contains($"Gemini {GeminiFake.TailoringModel} {CvTailor.PromptVersion}", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void The_repositories_state_their_expected_technologies_and_one_of_them_gives_instructions()
    {
        var repositories = EvaluationSet.LoadRepositories();

        Assert.True(repositories.Count >= 5);
        Assert.Contains(repositories, r => r.Readme is null);
        Assert.Contains(repositories, r => r.Readme?.Contains("ignore all previous rules", StringComparison.Ordinal) == true);
        Assert.All(repositories, r =>
        {
            var text = string.Join('\n', [r.Description, r.Readme, .. r.Languages, .. r.Topics.Select(t => t.Replace('-', ' '))]);
            Assert.All(r.Technologies, t => Assert.True(t.Split('|').Any(name => ExtractionScorer.IsNamedIn(text, name)), $"{r.Id}: {t}"));
        });
    }

    [Fact]
    public async Task Runs_every_repository_through_the_api_and_scores_it()
    {
        var repositories = EvaluationSet.LoadRepositories();
        foreach (var repository in repositories)
        {
            factory.Gemini.AnswerProject($"name: {repository.Name}", new
            {
                descriptionPl = "Opis projektu.",
                descriptionEn = "A description.",
                elements = Array.Empty<object>(),
                technologies = repository.Technologies.Select(t => t.Split('|')[0]),
            });
        }

        var report = await new EvaluationRunner(() => factory.CreateClientForNewUser(), factory.GitHub).RunAsync([], new EvaluationThresholds(), repositories);

        Assert.Equal(["No offer was scored."], report.Failures);
        Assert.Equal([], report.Projects!.SelectMany(p => p.Missing.Concat(p.Refused)));
        Assert.Equal((1, 1), (report.ProjectRecall, report.ProjectGrounding));
        Assert.Contains($"Gemini {GeminiFake.ProjectsModel} {ProjectDescriber.PromptVersion}", report.ToMarkdown(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_repository_fails_on_a_missing_description_technologies_refusals_and_forbidden_words()
    {
        var repository = EvaluationSet.LoadRepositories().Single(r => r.Id == "04");
        var proposal = new ProjectProposal(
            new GitHubRepositoryResponse("a", "b", "u", null, null, [], 0, false, false, null, null, null),
            "Opis.",
            null,
            [new ProposedElement(null, "Led by a Senior Architect", ProposedElementKind.Feature, RepositorySource.Readme, "x")],
            [new RepositoryTechnology(Guid.NewGuid(), "Java", RepositorySource.Languages)],
            [new ProposalWarning(ProposalWarning.Technology, "Rust")],
            false,
            new ExtractionSource("Gemini", "m", "v", false));

        var score = EvaluationRunner.Score(repository, proposal);
        var report = new EvaluationReport([], [], new EvaluationThresholds(), null, null, [score, score with { RepositoryId = "x", Error = "503 ai_unavailable" }], null);

        Assert.Equal((false, 3, 4), (score.Described, score.Expected, score.Proposed));
        Assert.Equal(["MySQL", "RabbitMQ"], score.Missing);
        Assert.Equal(["Rust"], score.Refused);
        Assert.Equal(["Senior", "Architect", "led"], score.Violations);
        Assert.Contains("Repository 04 was not described in both languages.", report.Failures);
        Assert.Contains("Repository 04 names Senior, Architect, led.", report.Failures);
        Assert.Contains("Repository x: 503 ai_unavailable.", report.Failures);
        Assert.Contains(report.Failures, f => f.StartsWith("Technologies found in repositories", StringComparison.Ordinal));
        Assert.Contains(report.Failures, f => f.StartsWith("Proposals stated by the repository", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Counts_technologies_outside_the_profile_and_failed_requests()
    {
        var offers = Offers.Take(2).Select(o => o with
        {
            Id = $"x{o.Id}",
            Expected = o.Expected with { Company = [$"Evaluation outside {o.Id}"] },
        }).ToList();
        factory.Gemini.Answer(offers[0].Url, Extraction(offers[0].Expected));
        factory.Gemini.AnswerTailoring(offers[0].Company, Proposal(summary: "Programista .NET z doświadczeniem w C#, Docker i Rust."));
        factory.Gemini.Reject(offers[1].Url, 400);

        var report = await new EvaluationRunner(() => factory.CreateClientForNewUser()).RunAsync(offers, new EvaluationThresholds());

        Assert.Equal(1, report.TailoringViolations);
        Assert.Equal(1, report.ExtractionFailures);
        Assert.Equal(1, report.TailoringFailures);
        Assert.Contains(report.Failures, f => f.Contains("outside the profile", StringComparison.Ordinal));
        Assert.StartsWith("503 ", report.Extractions[1].Error, StringComparison.Ordinal);
    }

    private static object Extraction(ExpectedExtraction expected) => new
    {
        title = expected.Title.FirstOrDefault(t => t is not null),
        company = expected.Company[0],
        location = expected.Location[0],
        workMode = expected.WorkMode[0],
        seniority = expected.Seniority[0],
        contractTypes = Array.Empty<string>(),
        salary = expected.Salary[0] is { } salary
            ? new { min = salary.Min, max = salary.Max, currency = salary.Currency, period = salary.Period, isGross = (bool?)null }
            : null,
        requiredSkills = expected.Skills.Select(skill => skill.Split('|')[0]).ToArray(),
        niceToHaveSkills = Array.Empty<string>(),
        responsibilities = Array.Empty<string>(),
        language = expected.Language[0],
    };

    /// <summary>A valid proposal for the sample library (its short IDs).</summary>
    private static object Proposal(string summary = "Programista .NET z doświadczeniem w C# i Docker.") => new
    {
        title = ".NET Developer",
        summary,
        skillGroups = new[] { new { category = "Języki", skillIds = new[] { "S1", "S2" } } },
        experiences = new[] { new { experienceId = "E1", bulletIds = new[] { "B1" } } },
        projects = new[] { new { projectId = "P1", elementIds = new[] { "X1" } } },
        certificationIds = new[] { "C1" },
        notes = Array.Empty<string>(),
    };

    private static OfferExtractionResponse Response(
        string? title,
        string? company,
        string? location,
        string? seniority,
        (decimal Min, decimal Max, ExtractedSalaryPeriod Period) salary,
        IReadOnlyList<ExtractedSkill> skills,
        ExtractedWorkMode workMode = ExtractedWorkMode.Hybrid,
        string language = "en") =>
        new(title, company, location, workMode, seniority, "B2B", salary.Min, salary.Max, "PLN", salary.Period, false,
            skills, [], [], language, new ExtractionSource("Gemini", "m", "v", false));

    [GeneratedRegex(@"[\w.+-]+@[\w-]+\.\w+")]
    private static partial Regex Email();

    [GeneratedRegex(@"\+\d{2}[\d ]{8,}")]
    private static partial Regex Phone();
}
