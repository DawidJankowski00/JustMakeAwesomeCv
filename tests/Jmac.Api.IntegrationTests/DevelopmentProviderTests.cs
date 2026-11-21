using System.Text.Json;
using Jmac.Modules.Ai.Features;
using Jmac.Modules.Ai.Providers;
using Jmac.Modules.Ai.Quotas;
using Jmac.SharedKernel.Contracts;
using Microsoft.Extensions.AI;

namespace Jmac.Api.IntegrationTests;

/// <summary>The local stand-in model (Development and browser tests) answers tailoring with valid library IDs only.</summary>
public sealed class DevelopmentProviderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Tailors_with_facts_of_the_library_only()
    {
        var experience = new LibraryExperience(Guid.NewGuid(), "Developer", "Acme", null, "2023", "now", null, "C#",
            [new LibraryText(Guid.NewGuid(), "Punkt 1", null), new LibraryText(Guid.NewGuid(), "Punkt 2", null)]);
        var project = new LibraryProject(Guid.NewGuid(), "App", null, "Opis", null, "React", true, [new LibraryText(Guid.NewGuid(), "Element", null)]);
        var library = new ProfileLibrarySnapshot(
            [new LibrarySkill(Guid.NewGuid(), "C#", "lang", 4, 5, true), new LibrarySkill(Guid.NewGuid(), "Docker", "devops", null, null, false)],
            [experience],
            [project],
            [new LibraryCertification(Guid.NewGuid(), "AZ-204", "Microsoft", "2024")],
            [],
            []);
        var tailoring = TailoringLibrary.Create(library, "pl");
        var prompt = $"CV language: pl\n<library>\n{tailoring.Json}\n</library>\n<offer>\nDeveloper\n</offer>";

        using var client = new DevelopmentChatClient();
        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, prompt)],
            new ChatOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(JsonDocument.Parse("{}").RootElement, CvTailor.SchemaName) },
            Ct);

        var output = JsonSerializer.Deserialize<TailoringOutput>(response.Text, AiRunner.Json)!;
        var (mapped, unknown) = TailoringRules.FromOutput(output, tailoring);
        var (selection, invalid) = TailoringRules.Normalize(mapped, library);
        Assert.Empty(unknown);
        Assert.Empty(invalid);
        Assert.Equal([experience.Bullets[0].Id, experience.Bullets[1].Id], Assert.Single(selection.Experiences).BulletIds);
        Assert.Equal(project.Id, Assert.Single(selection.Projects).ProjectId);
        Assert.Equal(2, selection.SkillGroups.Sum(group => group.SkillIds.Count));
        Assert.Equal("Developer", selection.Title);
    }
}
