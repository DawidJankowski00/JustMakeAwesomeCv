using System.Net;
using System.Text;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Users;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>Editing the profile library from the desktop app against the real API (in-process, SQLite files).</summary>
public sealed class ProfileEditTests(ApiFactory factory) : IAsyncLifetime
{
    private readonly string _token = TestTokens.For($"desktop-profile-{Guid.NewGuid():N}", "Ada", "ada@example.com");
    private DesktopApp _app = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _app = await DesktopApp.StartAsync(factory, _token, null, Ct);

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        Directory.Delete(_app.Folder, recursive: true);
    }

    private IProfileEditClient Client => _app.Services.GetRequiredService<IProfileEditClient>();

    private ProfileEditor Editor => _app.Services.GetRequiredService<ProfileEditor>();

    private static ProfileEntry New(EntryKind kind, params (string Name, string Value)[] fields) =>
        new(kind, null, 0, fields.ToDictionary(f => f.Name, f => f.Value), IsPublic: false, Items: []);

    /// <summary>Every field the form has, with a value the API takes.</summary>
    private static ProfileEntry Full(EntryKind kind)
    {
        var form = ProfileForms.Form(kind);
        var entry = New(kind, [.. form.Fields.Select(field => (field.Name, field.Type switch
        {
            FieldType.Date => "2027-05-31",
            FieldType.Level => "Fluent",
            _ => $"Zażółć {field.Name}",
        }))]);
        List<EntryItem> items = [];
        if (form.HasItems)
        {
            items.Add(new EntryItem(null, "Po polsku", "In English", form.ItemsHaveKind ? ElementKind.Result : ElementKind.Feature));
            items.Add(new EntryItem(null, null, "Second", ElementKind.Feature));
        }

        return entry with { IsPublic = form.HasPublicFlag, Items = items };
    }

    public static TheoryData<EntryKind> Kinds => new(Enum.GetValues<EntryKind>());

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Every_kind_is_created_read_changed_and_deleted_with_all_its_fields(EntryKind kind)
    {
        var entry = Full(kind);

        var created = await Client.SaveAsync(entry with { SortOrder = 3 }, Ct);
        var read = Assert.Single((await Client.GetAsync(Ct)).Of(kind));

        Assert.NotNull(created.Id);
        Assert.Equal(3, created.SortOrder);
        Assert.True(read.SameContent(created));
        Assert.True((created with { Id = null, Items = [.. created.Items.Select(item => item with { Id = null })] }).SameContent(entry));
        Assert.All(created.Items, item => Assert.NotNull(item.Id));

        // Changed: the rows that stay keep their IDs, in the new order.
        var changed = await Client.SaveAsync(
            created with
            {
                Fields = new Dictionary<string, string>(created.Fields) { [ProfileForms.Form(kind).Fields[0].Name] = "Changed" },
                Items = [.. created.Items.Reverse()],
            },
            Ct);
        Assert.Equal(created.Id, changed.Id);
        Assert.Equal("Changed", changed.Field(ProfileForms.Form(kind).Fields[0].Name));
        Assert.Equal(created.Items.Reverse(), changed.Items);

        // An empty field clears it (the first field is required, so the last is cleared).
        var last = ProfileForms.Form(kind).Fields[^1].Name;
        if (!ProfileForms.Form(kind).Fields[^1].Required)
        {
            var cleared = await Client.SaveAsync(changed with { Fields = changed.Fields.Where(f => f.Key != last).ToDictionary(f => f.Key, f => f.Value) }, Ct);
            Assert.Null(cleared.Field(last));
        }

        await Client.DeleteAsync(kind, created.Id.Value, Ct);
        Assert.Empty((await Client.GetAsync(Ct)).Of(kind));
        await Assert.ThrowsAsync<ProfileEntryGoneException>(() => Client.DeleteAsync(kind, created.Id.Value, Ct));
        await Assert.ThrowsAsync<ProfileEntryGoneException>(() => Client.SaveAsync(changed, Ct));
    }

    [Fact]
    public async Task The_dates_of_a_position_the_form_does_not_show_are_kept()
    {
        var created = await Client.SaveAsync(
            New(EntryKind.Experiences, ("role", "Developer"), ("company", "Acme"), (ProfileForms.StartDate, "2021-03-01"), (ProfileForms.EndDate, "2023-06-30")), Ct);

        Assert.Equal(("2021-03-01", "2023-06-30"), (created.Field(ProfileForms.StartDate), created.Field(ProfileForms.EndDate)));
        var read = Assert.Single((await Client.GetAsync(Ct)).Of(EntryKind.Experiences));
        Assert.True(read.SameContent(created));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task The_forms_limits_are_the_apis(EntryKind kind)
    {
        // Accepted at the limit, refused one character over it.
        foreach (var field in ProfileForms.Form(kind).Fields.Where(f => f.Type is FieldType.Text or FieldType.Multiline))
        {
            var entry = Full(kind);
            ProfileEntry With(int length) => entry with { Fields = new Dictionary<string, string>(entry.Fields) { [field.Name] = new string('x', length) } };

            Assert.Equal(field.Max, (await Client.SaveAsync(With(field.Max), Ct)).Field(field.Name)!.Length);
            await Assert.ThrowsAsync<ApiRejectedException>(() => Client.SaveAsync(With(field.Max + 1), Ct));
        }

        var form = ProfileForms.Form(kind);
        if (form.HasItems)
        {
            var entry = Full(kind);
            ProfileEntry Rows(int count, int length) => entry with { Items = [.. Enumerable.Range(0, count).Select(_ => new EntryItem(null, new string('x', length), null, ElementKind.Feature))] };
            Assert.Equal(form.MaxItems, (await Client.SaveAsync(Rows(form.MaxItems, ProfileForms.ItemMaxLength), Ct)).Items.Count);
            await Assert.ThrowsAsync<ApiRejectedException>(() => Client.SaveAsync(Rows(form.MaxItems + 1, 1), Ct));
            await Assert.ThrowsAsync<ApiRejectedException>(() => Client.SaveAsync(Rows(1, ProfileForms.ItemMaxLength + 1), Ct));
        }
    }

    [Fact]
    public async Task Skills_are_found_by_alias_saved_and_merged()
    {
        var found = (await Client.SearchSkillsAsync("k8s", Ct))[0];
        Assert.Equal("Kubernetes", found.Name);

        var saved = await Client.ReplaceSkillsAsync(
            [
                new SkillChange(found.Id, null, null, 4, 2.5m, 2026, true, "Helm"),
                new SkillChange(null, "Własne narzędzie", "tools", null, null, null, false, null),
                new SkillChange(null, "k8s", "devops", null, null, null, false, null),
            ],
            Ct);

        Assert.Equal(["Kubernetes", "Własne narzędzie"], saved.Select(s => s.Skill.Name).Order(StringComparer.Ordinal));
        Assert.Equal(new EditableSkill(found, 4, 2.5m, 2026, true, "Helm"), saved.Single(s => s.Skill.Id == found.Id));
        Assert.Equal(("tools", false), (saved.Single(s => s.Skill.Id != found.Id).Skill.Category, saved.Single(s => s.Skill.Id != found.Id).Skill.IsApproved));
        Assert.True(ProfileEditor.SameSkills(saved, (await Client.GetAsync(Ct)).Skills));

        var refused = await Assert.ThrowsAsync<ApiRejectedException>(() => Client.ReplaceSkillsAsync([new SkillChange(Guid.NewGuid(), null, null, null, null, null, false, null)], Ct));
        Assert.Equal("skill_not_found", refused.Code);
        Assert.Equal(2, (await Client.GetAsync(Ct)).Skills.Count);
    }

    [Fact]
    public async Task A_change_made_on_another_computer_is_a_conflict_and_stays()
    {
        var created = (await Editor.SaveAsync(New(EntryKind.Certifications, ("name", "AZ-204")), null, Ct)).Saved!;
        var elsewhere = await Client.SaveAsync(created with { Fields = new Dictionary<string, string> { ["name"] = "AZ-204", ["issuer"] = "Microsoft" } }, Ct);
        var mine = created with { Fields = new Dictionary<string, string> { ["name"] = "AZ-204", ["date"] = "2024" } };

        var refused = await Editor.SaveAsync(mine, created, Ct);

        Assert.True(refused.IsConflict);
        Assert.True(refused.Theirs!.SameContent(elsewhere));
        Assert.Equal("Microsoft", Assert.Single((await Client.GetAsync(Ct)).Of(EntryKind.Certifications)).Field("issuer"));

        // Based on the other version, the user's choice is saved.
        var kept = await Editor.SaveAsync(mine, refused.Theirs, Ct);
        Assert.Equal(("2024", null), (kept.Saved!.Field("date"), kept.Saved.Field("issuer")));
    }

    [Fact]
    public async Task Skills_changed_on_another_computer_are_a_conflict_and_stay()
    {
        var docker = (await Client.SearchSkillsAsync("Docker", Ct)).First(s => s.Name == "Docker");
        var change = new SkillChange(docker.Id, null, null, 3, null, null, false, null);
        var mine = await Client.ReplaceSkillsAsync([change], Ct);
        await Client.ReplaceSkillsAsync([change with { Level = 5 }], Ct);

        var refused = await Editor.SaveSkillsAsync([], mine, Ct);

        Assert.True(refused.IsConflict);
        Assert.Equal((byte)5, Assert.Single(refused.Theirs!).Level);
        Assert.Equal((byte)5, Assert.Single((await Client.GetAsync(Ct)).Skills).Level);
        Assert.Empty((await Editor.SaveSkillsAsync([], refused.Theirs!, Ct)).Saved!);
    }

    [Fact]
    public async Task Entries_are_moved_and_keep_their_content()
    {
        foreach (var name in new[] { "A", "B", "C" })
        {
            await Editor.SaveAsync(New(EntryKind.Languages, ("name", name), ("level", "Basic")), null, Ct);
        }

        var last = (await Client.GetAsync(Ct)).Of(EntryKind.Languages)[2];
        await Editor.MoveAsync(EntryKind.Languages, last.Id!.Value, -1, Ct);

        var moved = (await Client.GetAsync(Ct)).Of(EntryKind.Languages);
        Assert.Equal(["A", "C", "B"], moved.Select(e => e.Field("name")));
        Assert.All(moved, e => Assert.Equal("Basic", e.Field("level")));
    }

    [Fact]
    public async Task Another_users_library_is_never_seen_or_changed()
    {
        var mine = (await Editor.SaveAsync(New(EntryKind.Projects, ("name", "Secret")), null, Ct)).Saved!;
        await using var stranger = await DesktopApp.StartAsync(factory, TestTokens.For($"stranger-{Guid.NewGuid():N}", "Eve", "eve@example.com"), null, Ct);
        var theirs = stranger.Services.GetRequiredService<IProfileEditClient>();

        Assert.Empty((await theirs.GetAsync(Ct)).Entries);
        await Assert.ThrowsAsync<ProfileEntryGoneException>(() => theirs.SaveAsync(mine, Ct));
        await Assert.ThrowsAsync<ProfileEntryGoneException>(() => theirs.DeleteAsync(EntryKind.Projects, mine.Id!.Value, Ct));
        Assert.Single((await Client.GetAsync(Ct)).Entries);
        await stranger.DisposeAsync();
        Directory.Delete(stranger.Folder, recursive: true);
    }

    /// <summary>The API has no idempotency keys here: a change whose answer is an error is never sent twice.</summary>
    [Fact]
    public async Task Only_reading_is_tried_again_after_a_server_error()
    {
        var requests = new List<string>();
        await using var app = await DesktopApp.StartAsync(factory, _token, null, Ct, services =>
            services.AddSingleton<IConfigureOptions<HttpClientFactoryOptions>>(new FailingHandlers(requests)));
        var client = app.Services.GetRequiredService<IProfileEditClient>();

        await Assert.ThrowsAsync<ApiUnavailableException>(() => client.SaveAsync(New(EntryKind.Languages, ("name", "English")), Ct));
        await Assert.ThrowsAsync<ApiUnavailableException>(() => client.ReplaceSkillsAsync([], Ct));
        Assert.Equal(["POST /api/v1/profile/languages", "PUT /api/v1/profile/skills"], requests);

        requests.Clear();
        await Assert.ThrowsAsync<ApiUnavailableException>(() => client.GetAsync(Ct));
        Assert.True(requests.Count > 1, $"Read once only ({requests.Count}).");
        await app.DisposeAsync();
        Directory.Delete(app.Folder, recursive: true);
    }

    private sealed class FailingHandlers(List<string> requests) : IConfigureNamedOptions<HttpClientFactoryOptions>
    {
        public void Configure(string? name, HttpClientFactoryOptions options) =>
            options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = new Failing(requests));

        public void Configure(HttpClientFactoryOptions options) => Configure(Options.DefaultName, options);
    }

    private sealed class Failing(List<string> requests) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            requests.Add($"{request.Method} {request.RequestUri!.AbsolutePath}");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                RequestMessage = request,
                Content = new StringContent("""{"code":"unexpected"}""", Encoding.UTF8, "application/problem+json"),
            });
        }
    }
}
