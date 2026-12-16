using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Local;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Core.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace Jmac.Desktop.Core.Tests;

/// <summary>The profile library in memory, with the API's rules the page relies on (IDs, the catalogue, whole lists).</summary>
internal sealed class FakeProfileServer : IProfileEditClient
{
    private readonly Dictionary<string, CatalogSkill> _catalogue = new(StringComparer.OrdinalIgnoreCase);

    public List<EditableSkill> Skills { get; } = [];

    public List<ProfileEntry> Entries { get; } = [];

    public List<string> Calls { get; } = [];

    /// <summary>Thrown by every call when set.</summary>
    public Exception? Failure { get; set; }

    /// <summary>Runs right before a save reaches the server (another device in the same moment).</summary>
    public Action? BeforeSave { get; set; }

    public CatalogSkill Know(string name, string category = "devops", params string[] aliases)
    {
        var skill = new CatalogSkill(Guid.CreateVersion7(), name, category, IsApproved: true);
        foreach (var alias in aliases.Append(name))
        {
            _catalogue[alias] = skill;
        }

        return skill;
    }

    public ProfileEntry Add(EntryKind kind, params (string Name, string Value)[] fields)
    {
        var entry = new ProfileEntry(
            kind, Guid.CreateVersion7(), Entries.Count(e => e.Kind == kind), fields.ToDictionary(f => f.Name, f => f.Value), IsPublic: false, Items: []);
        Entries.Add(entry);
        return entry;
    }

    public void Change(Guid id, Func<ProfileEntry, ProfileEntry> change) => Entries[Entries.FindIndex(e => e.Id == id)] = change(Entries.Single(e => e.Id == id));

    public ProfileEntry Get(Guid id) => Entries.Single(e => e.Id == id);

    public Task<EditableProfile> GetAsync(CancellationToken cancellationToken) => Run("get", () => new EditableProfile([.. Skills], [.. Entries]));

    public Task<IReadOnlyList<CatalogSkill>> SearchSkillsAsync(string query, CancellationToken cancellationToken) =>
        Run<IReadOnlyList<CatalogSkill>>($"search:{query}", () => [.. _catalogue.Where(s => s.Key.StartsWith(query, StringComparison.OrdinalIgnoreCase)).Select(s => s.Value).Distinct()]);

    public Task<IReadOnlyList<EditableSkill>> ReplaceSkillsAsync(IReadOnlyList<SkillChange> skills, CancellationToken cancellationToken) =>
        Run<IReadOnlyList<EditableSkill>>("skills", () =>
        {
            var saved = new List<EditableSkill>();
            foreach (var change in skills)
            {
                var skill = change.SkillId is { } id
                    ? Skills.Select(s => s.Skill).Concat(_catalogue.Values).First(s => s.Id == id)
                    : _catalogue.GetValueOrDefault(change.Name!) ?? new CatalogSkill(Guid.CreateVersion7(), change.Name!, change.Category!, IsApproved: false);
                if (saved.All(s => s.Skill.Id != skill.Id))
                {
                    saved.Add(new EditableSkill(skill, change.Level, change.YearsOfExperience, change.LastUsedYear, change.IsHighlighted, change.Note));
                }
            }

            Skills.Clear();
            Skills.AddRange(saved);
            return [.. saved];
        });

    public Task<ProfileEntry> SaveAsync(ProfileEntry entry, CancellationToken cancellationToken)
    {
        BeforeSave?.Invoke();
        return Run($"save:{entry.Id}:{entry.SortOrder}", () =>
        {
            var saved = entry with
            {
                Id = entry.Id ?? Guid.CreateVersion7(),
                Items = [.. entry.Items.Select(item => item with { Id = item.Id ?? Guid.CreateVersion7() })],
            };
            if (entry.Id is null)
            {
                Entries.Add(saved);
            }
            else if (Entries.FindIndex(e => e.Id == entry.Id) is var index and >= 0)
            {
                Entries[index] = saved;
            }
            else
            {
                throw new ProfileEntryGoneException();
            }

            return saved;
        });
    }

    public Task DeleteAsync(EntryKind kind, Guid id, CancellationToken cancellationToken)
    {
        BeforeSave?.Invoke();
        return Run($"delete:{kind}:{id}", () => Entries.RemoveAll(e => e.Id == id) > 0 ? true : throw new ProfileEntryGoneException());
    }

    private Task<T> Run<T>(string call, Func<T> answer)
    {
        Calls.Add(call);
        return Failure is { } failure ? Task.FromException<T>(failure) : Answer(answer);
    }

    private static async Task<T> Answer<T>(Func<T> answer)
    {
        await Task.Yield();
        return answer();
    }
}

internal sealed class ScriptedConfirmation : IUserConfirmation
{
    public bool Answer { get; set; } = true;

    public List<string> Asked { get; } = [];

    public Task<bool> ConfirmAsync(string title, string message, string accept, string cancel)
    {
        Asked.Add(message);
        return Task.FromResult(Answer);
    }
}

public sealed class MySkillsTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly FakeProfileServer _server = new();
    private readonly ScriptedConfirmation _confirmation = new();
    private readonly FakeAuth _auth = new() { Current = new Account("ada@example.com", "Ada", SignInMethod.Local) };
    private readonly FakeNavigator _navigator = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
    private readonly MySkillsViewModel _model;

    public MySkillsTests() => _model = new MySkillsViewModel(new ProfileEditor(_server), _confirmation, _auth, _navigator, _time);

    public void Dispose()
    {
        _model.Dispose();
        _culture.Dispose();
    }

    private Task LoadAsync() => _model.LoadCommand.ExecuteAsync(null);

    private Task SelectAsync(EntryKind? kind) => _model.SelectSectionCommand.ExecuteAsync(_model.Sections.Single(s => s.Kind == kind));

    private async Task OpenAsync(EntryKind kind)
    {
        await LoadAsync();
        await SelectAsync(kind);
    }

    private EntryFieldModel Field(string name) => _model.Editor!.Fields.Single(f => f.Spec.Name == name);

    private int Saves => _server.Calls.Count(c => c.StartsWith("save:", StringComparison.Ordinal));

    private static readonly string[] SectionTexts = ["section", "add", "new", "empty"];

    // The page

    [Fact]
    public async Task Shows_every_section_with_its_count()
    {
        _server.Skills.Add(new EditableSkill(_server.Know("Docker"), 4, 3, 2026, false, null));
        _server.Add(EntryKind.Certifications, ("name", "AZ-204"));
        _server.Add(EntryKind.Certifications, ("name", "AZ-900"));
        _server.Add(EntryKind.Experiences, ("role", "Developer"), ("company", "Acme"));

        await LoadAsync();

        Assert.Equal(
            ["Skills (1)", "Experience (1)", "Projects (0)", "Certificates (2)", "Education (0)", "Languages (0)"],
            _model.Sections.Select(s => s.Text));
        Assert.True(_model.IsSkills);
        Assert.Equal("Docker", Assert.Single(_model.Skills.Rows).Name);
        Assert.Null(_model.Status);
    }

    [Fact]
    public async Task Lists_the_entries_of_a_section_in_their_order_with_details()
    {
        _server.Add(EntryKind.Certifications, ("name", "AZ-204"), ("issuer", "Microsoft"), ("date", "05.2024"), ("expiresAt", "2027-05-31"));
        _server.Add(EntryKind.Certifications, ("name", "CKA"), ("expiresAt", "2026-11-24"));
        _server.Add(EntryKind.Certifications, ("name", "Last day"), ("expiresAt", "2026-11-25"));

        await OpenAsync(EntryKind.Certifications);

        Assert.Equal(["AZ-204", "CKA", "Last day"], _model.Entries.Select(e => e.Heading));
        Assert.Equal(["Microsoft · 05.2024 · valid until 2027-05-31", "expired 2026-11-24", "valid until 2026-11-25"], _model.Entries.Select(e => e.Details));
        Assert.Equal([false, true, true], _model.Entries.Select(e => e.CanMoveUp));
        Assert.Equal([true, true, false], _model.Entries.Select(e => e.CanMoveDown));
        Assert.True(_model.IsEntryList);
        Assert.Equal("Certificates (3), selected", _model.Sections.Single(s => s.IsSelected).AccessibleName);
    }

    [Fact]
    public async Task Details_name_the_period_the_level_and_the_rows()
    {
        var job = _server.Add(EntryKind.Experiences, ("role", "Developer"), ("company", "Acme"), ("start", "2021"), ("end", "present"), ("tech", "C#"));
        _server.Change(job.Id!.Value, e => e with { Items = [new EntryItem(Guid.CreateVersion7(), "Zrobione", null, ElementKind.Feature)] });
        _server.Add(EntryKind.Languages, ("name", "English"), ("level", "Fluent"));
        _server.Add(EntryKind.Languages, ("name", "German"), ("level", "B2+"));

        await OpenAsync(EntryKind.Experiences);
        Assert.Equal(("Developer — Acme", "2021–present · C#", "Bullets: 1"), (_model.Entries[0].Heading, _model.Entries[0].Details, _model.Entries[0].Rows));

        await SelectAsync(EntryKind.Languages);
        Assert.Equal("B2+", _model.Entries[1].Details);
        Assert.Equal(ProfileForms.LevelName("Fluent"), _model.Entries[0].Details);
    }

    [Fact]
    public async Task Says_when_the_server_cannot_be_reached_and_signs_out_an_ended_session()
    {
        _server.Failure = new ApiUnavailableException("down");
        await LoadAsync();
        Assert.StartsWith("The server cannot be reached.", _model.Status, StringComparison.Ordinal);
        Assert.False(_model.IsBusy);

        _server.Failure = new SessionExpiredException("401");
        await LoadAsync();
        Assert.Equal(["sign-in"], _navigator.Visits);
    }

    [Fact]
    public async Task Another_account_sees_nothing_of_the_previous_one()
    {
        _server.Skills.Add(new EditableSkill(_server.Know("Docker"), null, null, null, false, null));
        _server.Add(EntryKind.Certifications, ("name", "AZ-204"));
        await OpenAsync(EntryKind.Certifications);
        await SelectAsync(null);
        _model.Skills.Rows[0].Note = "unsaved";
        await SelectAsync(EntryKind.Certifications);
        _model.EditEntryCommand.Execute(_model.Entries[0]);

        _auth.Current = new Account("bob@example.com", "Bob", SignInMethod.Local);
        _server.Failure = new ApiUnavailableException("down");
        await LoadAsync();

        Assert.Empty(_model.Skills.Rows);
        Assert.False(_model.Skills.IsDirty);
        Assert.Empty(_model.Entries);
        Assert.Null(_model.Editor);
        Assert.All(_model.Sections, s => Assert.Equal(0, s.Count));
    }

    // Entries

    [Fact]
    public async Task Adds_an_entry_at_the_end_of_its_list()
    {
        _server.Add(EntryKind.Certifications, ("name", "AZ-204"));
        var last = _server.Add(EntryKind.Certifications, ("name", "AZ-900"));
        _server.Change(last.Id!.Value, e => e with { SortOrder = 7 });
        await OpenAsync(EntryKind.Certifications);

        _model.AddEntryCommand.Execute(null);
        Assert.Equal("New certificate", _model.Editor!.Title);
        Assert.False(_model.IsEntryList);
        Field("name").Text = "  CKA ";
        Field("expiresAt").Text = "2027-05-31";
        await _model.SaveEntryCommand.ExecuteAsync(null);

        var saved = _server.Entries[^1];
        Assert.Equal(("CKA", "2027-05-31", 8), (saved.Field("name"), saved.Field("expiresAt"), saved.SortOrder));
        Assert.False(saved.Fields.ContainsKey("issuer"));
        Assert.Null(_model.Editor);
        Assert.Equal("\"CKA\" saved.", _model.Status);
        Assert.Equal(["AZ-204", "AZ-900", "CKA"], _model.Entries.Select(e => e.Heading));
    }

    [Fact]
    public async Task Changes_an_entry_and_keeps_its_rows_ids_and_what_the_form_does_not_show()
    {
        var job = _server.Add(EntryKind.Experiences, ("role", "Developer"), ("company", "Acme"), ("startDate", "2021-03-01"), ("location", "Gdańsk"));
        var kept = new EntryItem(Guid.CreateVersion7(), "Pierwszy", "First", ElementKind.Feature);
        var removed = new EntryItem(Guid.CreateVersion7(), "Drugi", null, ElementKind.Feature);
        _server.Change(job.Id!.Value, e => e with { Items = [kept, removed] });
        await OpenAsync(EntryKind.Experiences);

        _model.EditEntryCommand.Execute(_model.Entries[0]);
        Assert.Equal("Edit: Developer — Acme", _model.Editor!.Title);
        Field("role").Text = "Senior Developer";
        Field("location").Text = " ";
        _model.Editor.RemoveItemCommand.Execute(_model.Editor.Items[1]);
        _model.Editor.AddItemCommand.Execute(null);
        _model.Editor.AddItemCommand.Execute(null);
        _model.Editor.Items[1].TextEn = " New one ";
        _model.Editor.MoveItemUpCommand.Execute(_model.Editor.Items[1]);
        Assert.Equal(["Bullet 1", "Bullet 2", "Bullet 3"], _model.Editor.Items.Select(i => i.Name));
        await _model.SaveEntryCommand.ExecuteAsync(null);

        var saved = _server.Get(job.Id.Value);
        Assert.Equal(("Senior Developer", "2021-03-01", null), (saved.Field("role"), saved.Field("startDate"), saved.Field("location")));
        Assert.Equal(["New one", "First"], saved.Items.Select(i => i.TextEn));
        Assert.Equal(kept.Id, saved.Items[1].Id);
        Assert.NotEqual(removed.Id, saved.Items[0].Id);
    }

    [Fact]
    public async Task A_projects_flag_and_the_kinds_of_its_elements_are_saved()
    {
        await OpenAsync(EntryKind.Projects);
        _model.AddEntryCommand.Execute(null);
        Field("name").Text = "Tool";
        Assert.True(_model.Editor!.HasPublicFlag);
        _model.Editor.IsPublic = true;
        _model.Editor.AddItemCommand.Execute(null);
        Assert.Equal("Element 1 (Polish)", _model.Editor.Items[0].LabelPl);
        _model.Editor.Items[0].TextPl = "Szybki";
        _model.Editor.Items[0].Kind = _model.Editor.Items[0].Kinds.Single(k => k.Value == ElementKind.Result);

        await _model.SaveEntryCommand.ExecuteAsync(null);

        var saved = Assert.Single(_server.Entries);
        Assert.True(saved.IsPublic);
        Assert.Equal(("Szybki", ElementKind.Result), (saved.Items[0].TextPl, saved.Items[0].Kind));
    }

    [Fact]
    public async Task Refuses_what_the_api_would_refuse_and_says_why()
    {
        await OpenAsync(EntryKind.Certifications);
        _model.AddEntryCommand.Execute(null);
        Field("name").Text = " ";
        Field("issuer").Text = new string('i', 201);
        Field("expiresAt").Text = "31.05.2027";

        await _model.SaveEntryCommand.ExecuteAsync(null);

        Assert.Equal("Required.", Field("name").Error);
        Assert.Equal("At most 200 characters.", Field("issuer").Error);
        Assert.Equal("A date as year-month-day, e.g. 2027-05-31.", Field("expiresAt").Error);
        Assert.Equal("Some values are not valid. Correct the marked fields.", _model.Status);
        Assert.Equal(0, Saves);

        Field("name").Text = "CKA";
        Field("issuer").Text = "CNCF";
        Field("expiresAt").Text = string.Empty;
        await _model.SaveEntryCommand.ExecuteAsync(null);
        Assert.Equal(1, Saves);
    }

    [Fact]
    public async Task Refuses_rows_that_are_too_long_or_too_many()
    {
        await OpenAsync(EntryKind.Experiences);
        _model.AddEntryCommand.Execute(null);
        Field("role").Text = "Developer";
        Field("company").Text = "Acme";
        for (var i = 0; i < 31; i++)
        {
            _model.Editor!.AddItemCommand.Execute(null);
            _model.Editor.Items[i].TextEn = $"Row {i}";
        }

        _model.Editor!.Items[0].TextPl = new string('x', 1001);
        await _model.SaveEntryCommand.ExecuteAsync(null);

        Assert.Equal("At most 1000 characters.", _model.Editor.Items[0].ErrorPl);
        Assert.Null(_model.Editor.Items[0].ErrorEn);
        Assert.Equal("At most 30.", _model.Editor.ItemsError);
        Assert.Equal(0, Saves);

        // Empty rows do not count: they are left out.
        _model.Editor.Items[0].TextPl = _model.Editor.Items[0].TextEn = " ";
        await _model.SaveEntryCommand.ExecuteAsync(null);
        Assert.Equal(30, Assert.Single(_server.Entries).Items.Count);
    }

    [Fact]
    public async Task A_level_outside_the_list_stays()
    {
        var german = _server.Add(EntryKind.Languages, ("name", "German"), ("level", "B2+"));
        await OpenAsync(EntryKind.Languages);
        _model.EditEntryCommand.Execute(_model.Entries[0]);
        Assert.Equal("B2+", Field("level").Level!.Label);
        Field("name").Text = "German (Austria)";

        await _model.SaveEntryCommand.ExecuteAsync(null);
        Assert.Equal("B2+", _server.Get(german.Id!.Value).Field("level"));

        _model.EditEntryCommand.Execute(_model.Entries[0]);
        Field("level").Level = Field("level").Levels.Single(l => l.Value == "Basic");
        await _model.SaveEntryCommand.ExecuteAsync(null);
        Assert.Equal("Basic", _server.Get(german.Id.Value).Field("level"));
    }

    [Fact]
    public async Task Deletes_an_entry_only_after_the_user_confirms()
    {
        var entry = _server.Add(EntryKind.Educations, ("degree", "BSc"));
        await OpenAsync(EntryKind.Educations);

        _confirmation.Answer = false;
        await _model.DeleteEntryCommand.ExecuteAsync(_model.Entries[0]);
        Assert.Single(_server.Entries);

        _confirmation.Answer = true;
        await _model.DeleteEntryCommand.ExecuteAsync(_model.Entries[0]);

        Assert.Empty(_server.Entries);
        Assert.Equal("\"BSc\" deleted.", _model.Status);
        Assert.True(_model.HasNoEntries);
        Assert.Contains(entry.Field("degree")!, _confirmation.Asked[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_entry_changed_elsewhere_is_not_deleted_unseen_and_a_deleted_one_is_no_error()
    {
        var entry = _server.Add(EntryKind.Educations, ("degree", "BSc"));
        await OpenAsync(EntryKind.Educations);
        _server.Change(entry.Id!.Value, e => e with { Fields = new Dictionary<string, string> { ["degree"] = "MSc" } });

        await _model.DeleteEntryCommand.ExecuteAsync(_model.Entries[0]);

        Assert.Equal("MSc", Assert.Single(_server.Entries).Field("degree"));
        Assert.Contains("was changed elsewhere", _model.Status, StringComparison.Ordinal);
        Assert.Equal("MSc", _model.Entries[0].Heading);

        _server.Entries.Clear();
        await _model.DeleteEntryCommand.ExecuteAsync(_model.Entries[0]);
        Assert.Equal("\"MSc\" deleted.", _model.Status);
        Assert.Empty(_model.Entries);
    }

    [Fact]
    public async Task Moves_an_entry_in_the_list_as_it_is_on_the_server()
    {
        var a = _server.Add(EntryKind.Languages, ("name", "A"));
        var b = _server.Add(EntryKind.Languages, ("name", "B"));
        var c = _server.Add(EntryKind.Languages, ("name", "C"));
        await OpenAsync(EntryKind.Languages);

        // Changed in the web app meanwhile: the new name is kept, only the places change.
        _server.Change(c.Id!.Value, e => e with { Fields = new Dictionary<string, string> { ["name"] = "C2" } });
        await _model.MoveUpCommand.ExecuteAsync(_model.Entries[2]);

        Assert.Equal(["A", "C2", "B"], _model.Entries.Select(e => e.Heading));
        Assert.Equal((0, 2, 1), (_server.Get(a.Id!.Value).SortOrder, _server.Get(b.Id!.Value).SortOrder, _server.Get(c.Id.Value).SortOrder));
        Assert.Equal(2, Saves);

        await _model.MoveDownCommand.ExecuteAsync(_model.Entries[0]);
        Assert.Equal(["C2", "A", "B"], _model.Entries.Select(e => e.Heading));

        // The first cannot go up, the last not down.
        var saves = Saves;
        await _model.MoveUpCommand.ExecuteAsync(_model.Entries[0]);
        await _model.MoveDownCommand.ExecuteAsync(_model.Entries[2]);
        Assert.Equal(saves, Saves);
    }

    [Fact]
    public async Task Moving_and_deleting_are_folded_and_stay_open_for_the_moved_entry()
    {
        _server.Add(EntryKind.Languages, ("name", "A"));
        _server.Add(EntryKind.Languages, ("name", "B"));
        await OpenAsync(EntryKind.Languages);
        Assert.All(_model.Entries, row => Assert.False(row.IsMoreOpen));
        Assert.Equal(("More ▾", "More: B"), (_model.Entries[1].MoreText, _model.Entries[1].MoreName));

        _model.Entries[1].ToggleMoreCommand.Execute(null);
        Assert.Equal("Less: B", _model.Entries[1].MoreName);
        await _model.MoveUpCommand.ExecuteAsync(_model.Entries[1]);

        Assert.Equal([("B", true), ("A", false)], _model.Entries.Select(row => (row.Heading, row.IsMoreOpen)));
    }

    [Fact]
    public async Task The_optional_fields_are_folded_with_their_number_and_the_choice_is_kept()
    {
        var settings = new MemorySettingsStore();
        _server.Add(EntryKind.Certifications, ("name", "AZ-204"), ("expiresAt", "2027-05-31"));
        using (var model = new MySkillsViewModel(new ProfileEditor(_server), _confirmation, _auth, _navigator, _time, settings: settings))
        {
            await model.LoadCommand.ExecuteAsync(null);
            await model.SelectSectionCommand.ExecuteAsync(model.Sections.Single(s => s.Kind == EntryKind.Certifications));
            model.EditEntryCommand.Execute(model.Entries[0]);

            Assert.Equal(["name", "issuer", "date"], model.Editor!.MainFields.Select(f => f.Spec.Name));
            Assert.Equal(["expiresAt", "credentialUrl"], model.Editor.MoreFields.Select(f => f.Spec.Name));
            Assert.Equal((false, "More details (1 filled in) ▾"), (model.Editor.IsMoreOpen, model.Editor.MoreText));
            await model.ToggleMoreCommand.ExecuteAsync(null);
            Assert.True(model.Editor.IsMoreOpen);
        }

        // The app started again.
        using var next = new MySkillsViewModel(new ProfileEditor(_server), _confirmation, _auth, _navigator, _time, settings: settings);
        await next.LoadCommand.ExecuteAsync(null);
        await next.SelectSectionCommand.ExecuteAsync(next.Sections.Single(s => s.Kind == EntryKind.Projects));
        next.AddEntryCommand.Execute(null);
        Assert.True(next.Editor!.IsMoreOpen);
        next.Editor.IsPublic = true;
        Assert.Equal("More details (1 filled in) ▴", next.Editor.MoreText);
    }

    [Fact]
    public async Task A_folded_field_with_an_error_is_shown()
    {
        await OpenAsync(EntryKind.Certifications);
        _model.AddEntryCommand.Execute(null);
        Field("expiresAt").Text = "2027-05-31";
        await _model.SaveEntryCommand.ExecuteAsync(null);
        Assert.False(_model.Editor!.IsMoreOpen);

        Field("expiresAt").Text = "soon";
        await _model.SaveEntryCommand.ExecuteAsync(null);
        Assert.True(_model.Editor.IsMoreOpen);
    }

    [Fact]
    public async Task Leaving_a_changed_form_asks_first()
    {
        _server.Add(EntryKind.Educations, ("degree", "BSc"));
        await OpenAsync(EntryKind.Educations);
        _model.EditEntryCommand.Execute(_model.Entries[0]);

        // Nothing changed: no question.
        await _model.CancelEntryCommand.ExecuteAsync(null);
        Assert.Null(_model.Editor);
        Assert.Empty(_confirmation.Asked);

        _model.EditEntryCommand.Execute(_model.Entries[0]);
        Field("degree").Text = "MSc";
        _confirmation.Answer = false;
        await SelectAsync(EntryKind.Languages);
        Assert.NotNull(_model.Editor);
        Assert.Equal(EntryKind.Educations, _model.Section);

        _confirmation.Answer = true;
        await SelectAsync(EntryKind.Languages);
        Assert.Null(_model.Editor);
        Assert.Equal(EntryKind.Languages, _model.Section);
        Assert.Equal("BSc", Assert.Single(_server.Entries).Field("degree"));
    }

    // Conflicts

    [Fact]
    public async Task A_change_made_elsewhere_is_shown_with_both_versions_and_not_overwritten()
    {
        var entry = _server.Add(EntryKind.Certifications, ("name", "AZ-204"), ("issuer", "MS"));
        await OpenAsync(EntryKind.Certifications);
        _model.EditEntryCommand.Execute(_model.Entries[0]);
        Field("issuer").Text = "Microsoft";
        Field("date").Text = "2024";
        _server.Change(entry.Id!.Value, e => e with { Fields = new Dictionary<string, string> { ["name"] = "AZ-204", ["issuer"] = "Microsoft Corp." } });

        await _model.SaveEntryCommand.ExecuteAsync(null);

        Assert.Equal("\"AZ-204\" was changed elsewhere meanwhile. Which version should stay?", _model.Conflict);
        Assert.Equal(
            [new ConflictLine("Issuer", "Microsoft", "Microsoft Corp."), new ConflictLine("Date (e.g. 05.2024)", "2024", "—")],
            _model.ConflictLines);
        Assert.Equal(0, Saves);
        Assert.NotNull(_model.Editor);

        await _model.KeepMineCommand.ExecuteAsync(null);

        Assert.Equal(("Microsoft", "2024"), (_server.Get(entry.Id.Value).Field("issuer"), _server.Get(entry.Id.Value).Field("date")));
        Assert.Null(_model.Conflict);
        Assert.Null(_model.Editor);
    }

    [Fact]
    public async Task The_version_saved_elsewhere_can_stay()
    {
        var entry = _server.Add(EntryKind.Certifications, ("name", "AZ-204"));
        await OpenAsync(EntryKind.Certifications);
        _model.EditEntryCommand.Execute(_model.Entries[0]);
        Field("name").Text = "Mine";
        _server.Change(entry.Id!.Value, e => e with { Fields = new Dictionary<string, string> { ["name"] = "Theirs" } });
        await _model.SaveEntryCommand.ExecuteAsync(null);

        await _model.UseTheirsCommand.ExecuteAsync(null);

        Assert.Equal("Theirs", _server.Get(entry.Id.Value).Field("name"));
        Assert.Equal("Theirs", Assert.Single(_model.Entries).Heading);
        Assert.Null(_model.Editor);
        Assert.Null(_model.Conflict);
    }

    [Fact]
    public async Task A_second_change_elsewhere_asks_again()
    {
        var entry = _server.Add(EntryKind.Certifications, ("name", "AZ-204"));
        await OpenAsync(EntryKind.Certifications);
        _model.EditEntryCommand.Execute(_model.Entries[0]);
        Field("name").Text = "Mine";
        _server.Change(entry.Id!.Value, e => e with { Fields = new Dictionary<string, string> { ["name"] = "Theirs" } });
        await _model.SaveEntryCommand.ExecuteAsync(null);
        _server.Change(entry.Id.Value, e => e with { Fields = new Dictionary<string, string> { ["name"] = "Theirs again" } });

        await _model.KeepMineCommand.ExecuteAsync(null);

        Assert.Equal(0, Saves);
        Assert.Equal("Theirs again", Assert.Single(_model.ConflictLines).Theirs);
    }

    [Fact]
    public async Task Rows_and_the_public_flag_changed_elsewhere_are_shown_too()
    {
        var project = _server.Add(EntryKind.Projects, ("name", "Tool"));
        _server.Change(project.Id!.Value, e => e with { Items = [new EntryItem(Guid.CreateVersion7(), "Raz", "One", ElementKind.Feature)] });
        await OpenAsync(EntryKind.Projects);
        _model.EditEntryCommand.Execute(_model.Entries[0]);
        Field("tech").Text = "C#";
        _server.Change(project.Id.Value, e => e with { IsPublic = true, Items = [] });

        await _model.SaveEntryCommand.ExecuteAsync(null);

        Assert.Equal(
            [("Technologies", "C#", "—"), ("Public project (the link can be shown on a CV)", "no", "yes"), ("Project elements", "• Raz / One", "—")],
            _model.ConflictLines.Select(l => (l.Label, l.Mine, l.Theirs)));
    }

    [Fact]
    public async Task The_text_of_one_row_alone_is_a_change()
    {
        var project = _server.Add(EntryKind.Projects, ("name", "Tool"));
        var row = new EntryItem(Guid.CreateVersion7(), "Raz", "One", ElementKind.Feature);
        _server.Change(project.Id!.Value, e => e with { Items = [row] });
        await OpenAsync(EntryKind.Projects);
        _model.EditEntryCommand.Execute(_model.Entries[0]);
        Field("tech").Text = "C#";
        _server.Change(project.Id.Value, e => e with { Items = [row with { TextEn = "Uno" }] });

        await _model.SaveEntryCommand.ExecuteAsync(null);

        Assert.Equal("• Raz / Uno", _model.ConflictLines[^1].Theirs);
        Assert.Equal(0, Saves);
    }

    [Fact]
    public async Task The_public_flag_alone_is_a_change()
    {
        var project = _server.Add(EntryKind.Projects, ("name", "Tool"));
        await OpenAsync(EntryKind.Projects);
        _model.EditEntryCommand.Execute(_model.Entries[0]);
        Field("tech").Text = "C#";
        _server.Change(project.Id!.Value, e => e with { IsPublic = true });

        await _model.SaveEntryCommand.ExecuteAsync(null);

        Assert.Equal(2, _model.ConflictLines.Count);
        Assert.Equal(0, Saves);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_entry_deleted_elsewhere_can_be_kept_as_a_new_one(bool inTheSameMoment)
    {
        var entry = _server.Add(EntryKind.Certifications, ("name", "AZ-204"));
        await OpenAsync(EntryKind.Certifications);
        _model.EditEntryCommand.Execute(_model.Entries[0]);
        Field("issuer").Text = "Microsoft";
        if (inTheSameMoment)
        {
            _server.BeforeSave = () => _server.Entries.RemoveAll(e => e.Id == entry.Id);
        }
        else
        {
            _server.Entries.Clear();
        }

        await _model.SaveEntryCommand.ExecuteAsync(null);
        Assert.Equal("\"AZ-204\" was deleted elsewhere meanwhile. Keep yours as a new entry?", _model.Conflict);
        Assert.Empty(_model.ConflictLines);
        _server.BeforeSave = null;

        await _model.KeepMineCommand.ExecuteAsync(null);

        var saved = Assert.Single(_server.Entries);
        Assert.NotEqual(entry.Id, saved.Id);
        Assert.Equal("Microsoft", saved.Field("issuer"));
    }

    [Fact]
    public async Task An_entry_moved_elsewhere_keeps_its_new_place()
    {
        var entry = _server.Add(EntryKind.Certifications, ("name", "AZ-204"));
        await OpenAsync(EntryKind.Certifications);
        _model.EditEntryCommand.Execute(_model.Entries[0]);
        Field("issuer").Text = "Microsoft";
        _server.Change(entry.Id!.Value, e => e with { SortOrder = 5 });

        await _model.SaveEntryCommand.ExecuteAsync(null);

        Assert.Null(_model.Conflict);
        Assert.Equal(("Microsoft", 5), (_server.Get(entry.Id.Value).Field("issuer"), _server.Get(entry.Id.Value).SortOrder));
    }

    [Fact]
    public async Task A_failed_save_keeps_the_form()
    {
        await OpenAsync(EntryKind.Languages);
        _model.AddEntryCommand.Execute(null);
        Field("name").Text = "English";
        _server.Failure = new ApiRejectedException("validation_failed", "400");
        await _model.SaveEntryCommand.ExecuteAsync(null);
        Assert.Equal("The server refused the change. Check the values and try again.", _model.Status);
        Assert.Equal("English", Field("name").Text);

        _server.Failure = null;
        await _model.SaveEntryCommand.ExecuteAsync(null);
        Assert.Equal("English", Assert.Single(_server.Entries).Field("name"));
    }

    [Fact]
    public async Task Reading_again_never_drops_an_open_form()
    {
        _server.Add(EntryKind.Educations, ("degree", "BSc"));
        await OpenAsync(EntryKind.Educations);
        _model.EditEntryCommand.Execute(_model.Entries[0]);
        Field("degree").Text = "MSc";

        await LoadAsync();

        Assert.Equal("MSc", Field("degree").Text);
    }

    // Skills

    private async Task SearchAsync(string query)
    {
        _model.Skills.Query = query;
        _time.Advance(SkillListViewModel.SearchDelay);
        await _model.Skills.SearchTask;
    }

    [Fact]
    public async Task Finds_a_skill_by_its_alias_and_saves_the_list()
    {
        var kubernetes = _server.Know("Kubernetes", "devops", "k8s");
        await LoadAsync();

        await SearchAsync("k8s");
        var found = Assert.Single(_model.Skills.Suggestions);
        Assert.StartsWith("Add Kubernetes (", found.Text, StringComparison.Ordinal);
        _model.Skills.AddCommand.Execute(found);

        Assert.Equal(string.Empty, _model.Skills.Query);
        Assert.True(_model.Skills.IsDirty);
        var row = Assert.Single(_model.Skills.Rows);
        row.Level = row.Levels.Single(l => l.Value == 4);
        row.Years = "2,5";
        row.LastUsedYear = "2026";
        row.IsHighlighted = true;
        row.Note = " Helm ";
        await _model.SaveSkillsCommand.ExecuteAsync(null);

        Assert.Equal(new EditableSkill(kubernetes, 4, 2.5m, 2026, true, "Helm"), Assert.Single(_server.Skills));
        Assert.Equal("Skills saved.", _model.Status);
        Assert.False(_model.Skills.IsDirty);
        Assert.Equal("Skills (1)", _model.Sections[0].Text);
    }

    [Fact]
    public async Task Enter_adds_the_known_skill_and_saves_it_at_once()
    {
        _server.Know("Kubernetes", "devops", "k8s");
        _server.Know("Docker");
        _server.Know("Docker Compose");
        await LoadAsync();

        // An alias with one match, without waiting for the suggestions.
        _model.Skills.Query = "k8s";
        await _model.AddTypedSkillCommand.ExecuteAsync(null);
        Assert.Equal(("\"Kubernetes\" saved.", string.Empty, false), (_model.Status, _model.Skills.Query, _model.Skills.IsDirty));

        // The exact name wins over longer ones; a beginning of several is not a choice.
        _model.Skills.Query = "Dock";
        await _model.AddTypedSkillCommand.ExecuteAsync(null);
        Assert.Single(_server.Skills);
        _model.Skills.Query = "docker";
        await _model.AddTypedSkillCommand.ExecuteAsync(null);
        Assert.Equal(["Kubernetes", "Docker"], _server.Skills.Select(s => s.Skill.Name));

        // Neither an unknown name nor a listed one is added.
        foreach (var name in new[] { "Own Tool", "k8s", " " })
        {
            _model.Skills.Query = name;
            await _model.AddTypedSkillCommand.ExecuteAsync(null);
        }

        Assert.Equal(2, _server.Skills.Count);
    }

    [Fact]
    public async Task A_suggestion_and_a_new_name_are_saved_at_once()
    {
        _server.Know("Docker");
        await LoadAsync();
        await SearchAsync("Dock");
        await _model.AddSkillCommand.ExecuteAsync(_model.Skills.Suggestions[0]);
        await SearchAsync("Own Tool");
        await _model.AddNewSkillCommand.ExecuteAsync(null);

        Assert.Equal(["Docker", "Own Tool"], _server.Skills.Select(s => s.Skill.Name));
        Assert.Equal("\"Own Tool\" saved.", _model.Status);
        Assert.False(_model.HasUnsavedSkills);
    }

    [Fact]
    public async Task The_fields_of_one_skill_are_open_at_a_time()
    {
        _server.Skills.Add(new EditableSkill(_server.Know("Docker"), 4, 3, 2026, true, null));
        _server.Skills.Add(new EditableSkill(_server.Know("Git", "tools"), null, null, null, false, null));
        await LoadAsync();
        Assert.All(_model.Skills.Rows, row => Assert.False(row.IsOpen));
        Assert.EndsWith(" · 4 — advanced · years: 3 · 2026", _model.Skills.Rows[0].ListText, StringComparison.Ordinal);
        Assert.Equal(ProfileForms.CategoryName("tools"), _model.Skills.Rows[1].ListText);

        _model.EditSkillCommand.Execute(_model.Skills.Rows[0]);
        Assert.Equal([true, false], _model.Skills.Rows.Select(row => row.IsOpen));
        Assert.False(_model.EditSkillCommand.CanExecute(_model.Skills.Rows[1]));
        Assert.False(_model.CanAddSkills);
        Assert.Equal("More details (1 filled in) ▾", _model.Skills.Rows[0].MoreText);

        _model.Skills.Rows[0].Years = "4";
        Assert.False(_model.HasUnsavedSkills);
        await _model.SaveSkillsCommand.ExecuteAsync(null);

        Assert.Equal((4m, "\"Docker\" saved."), (_server.Skills[0].YearsOfExperience, _model.Status));
        Assert.All(_model.Skills.Rows, row => Assert.False(row.IsOpen));
        Assert.True(_model.EditSkillCommand.CanExecute(_model.Skills.Rows[1]));
    }

    [Fact]
    public async Task Leaving_a_changed_skill_asks_first_and_an_unchanged_one_sends_nothing()
    {
        _server.Skills.Add(new EditableSkill(_server.Know("Docker"), null, 3, null, false, null));
        await LoadAsync();
        _model.EditSkillCommand.Execute(_model.Skills.Rows[0]);
        await _model.SaveSkillsCommand.ExecuteAsync(null);
        Assert.False(_model.Skills.IsEditing);
        Assert.DoesNotContain("skills", _server.Calls);

        _model.EditSkillCommand.Execute(_model.Skills.Rows[0]);
        _model.Skills.Rows[0].Years = "9";
        _confirmation.Answer = false;
        await _model.CancelEntryCommand.ExecuteAsync(null);
        await SelectAsync(EntryKind.Projects);
        Assert.Equal(2, _confirmation.Asked.Count);
        Assert.True(_model.IsSkills);
        Assert.Equal("9", _model.Skills.Rows[0].Years);

        _confirmation.Answer = true;
        await SelectAsync(EntryKind.Projects);
        Assert.Equal(EntryKind.Projects, _model.Section);
        Assert.Equal(("3", false), (_model.Skills.Rows[0].Years, _model.Skills.IsDirty));
    }

    [Fact]
    public async Task Open_fields_stay_when_the_page_is_read_again()
    {
        _server.Skills.Add(new EditableSkill(_server.Know("Docker"), null, null, null, false, null));
        await LoadAsync();
        _model.EditSkillCommand.Execute(_model.Skills.Rows[0]);

        await LoadAsync();

        Assert.True(_model.Skills.Rows[0].IsOpen);
    }

    [Fact]
    public async Task A_skill_leaves_the_list_only_after_the_user_confirms()
    {
        _server.Skills.Add(new EditableSkill(_server.Know("Docker"), null, null, null, false, null));
        await LoadAsync();
        _model.EditSkillCommand.Execute(_model.Skills.Rows[0]);
        _confirmation.Answer = false;
        await _model.RemoveSkillCommand.ExecuteAsync(_model.Skills.Rows[0]);
        Assert.Single(_server.Skills);

        _confirmation.Answer = true;
        await _model.RemoveSkillCommand.ExecuteAsync(_model.Skills.Rows[0]);
        Assert.Empty(_server.Skills);
        Assert.Equal("\"Docker\" deleted.", _model.Status);
        Assert.True(_model.CanAddSkills);
    }

    [Fact]
    public async Task An_added_skill_that_could_not_be_saved_can_be_saved_again()
    {
        var docker = _server.Know("Docker");
        await LoadAsync();
        await SearchAsync("Docker");
        _server.Failure = new ApiUnavailableException("down");
        await _model.AddSkillCommand.ExecuteAsync(_model.Skills.Suggestions[0]);
        Assert.True(_model.HasUnsavedSkills);
        Assert.False(_model.EditSkillCommand.CanExecute(_model.Skills.Rows[0]));

        _server.Failure = null;
        await _model.SaveSkillsCommand.ExecuteAsync(null);
        Assert.Equal(docker, Assert.Single(_server.Skills).Skill);
        Assert.False(_model.HasUnsavedSkills);
    }

    [Fact]
    public async Task A_listed_skill_is_not_added_again_under_another_name()
    {
        _server.Skills.Add(new EditableSkill(_server.Know("Kubernetes", "devops", "k8s"), null, null, null, false, null));
        await LoadAsync();

        await SearchAsync("k8s");

        Assert.Empty(_model.Skills.Suggestions);
        Assert.Equal("Already on your list: Kubernetes.", _model.Skills.AlreadyListed);
        Assert.False(_model.Skills.CanAddNew);
        Assert.False(_model.Skills.AddNewCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_name_the_catalogue_does_not_know_is_added_once_the_search_answered()
    {
        await LoadAsync();
        _model.Skills.Query = "Own Tool";
        Assert.False(_model.Skills.CanAddNew);
        _time.Advance(SkillListViewModel.SearchDelay);
        await _model.Skills.SearchTask;
        Assert.True(_model.Skills.CanAddNew);

        _model.Skills.NewCategory = _model.Skills.NewCategories.Single(c => c.Value == "tools");
        _model.Skills.AddNewCommand.Execute(null);
        Assert.Contains("not in the catalogue yet", _model.Skills.Rows[0].Details, StringComparison.Ordinal);
        await _model.SaveSkillsCommand.ExecuteAsync(null);

        Assert.Equal(("Own Tool", "tools"), (_server.Skills[0].Skill.Name, _server.Skills[0].Skill.Category));

        // The same name again is already listed.
        await SearchAsync("own tool");
        Assert.False(_model.Skills.CanAddNew);
    }

    [Fact]
    public async Task Only_the_last_search_counts_and_a_failed_one_still_lets_a_skill_be_added()
    {
        _server.Know("Docker");
        await LoadAsync();
        _model.Skills.Query = "Do";
        var first = _model.Skills.SearchTask;
        _model.Skills.Query = "Docker Compose";
        await first.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        _server.Failure = new ApiUnavailableException("down");
        _time.Advance(SkillListViewModel.SearchDelay);
        await _model.Skills.SearchTask;

        Assert.Equal(["search:Docker Compose"], _server.Calls.Where(c => c.StartsWith("search:", StringComparison.Ordinal)));
        Assert.True(_model.Skills.CanAddNew);
        Assert.Equal("Add \"Docker Compose\" as a new skill", _model.Skills.AddNewText);
    }

    [Fact]
    public async Task Says_which_new_names_were_merged_into_known_skills()
    {
        _server.Know("Kubernetes", "devops", "k8s");
        await LoadAsync();
        await SearchAsync("Kub");
        _model.Skills.AddCommand.Execute(_model.Skills.Suggestions[0]);

        // The catalogue did not answer, so the alias could be typed as a new skill.
        _server.Failure = new ApiUnavailableException("down");
        await SearchAsync("k8s");
        _model.Skills.AddNewCommand.Execute(null);
        _server.Failure = null;
        await _model.SaveSkillsCommand.ExecuteAsync(null);

        Assert.Equal("Skills saved. Already on the list under another name, so merged into it: k8s.", _model.Status);
        Assert.Single(_model.Skills.Rows);
    }

    [Theory]
    [InlineData("61", "", "", "Years: Between 0 and 60.")]
    [InlineData("-1", "", "", "Years: Between 0 and 60.")]
    [InlineData("many", "", "", "Years: Between 0 and 60.")]
    [InlineData("2.25", "", "", "Years: At most one decimal place, e.g. 2.5.")]
    [InlineData("", "1969", "", "Last used: A year between 1970 and 2100.")]
    [InlineData("", "2020.5", "", "Last used: A year between 1970 and 2100.")]
    [InlineData("", "soon", "", "Last used: A year between 1970 and 2100.")]
    [InlineData("", "", "long", "Note: At most 300 characters.")]
    public async Task Refuses_skill_values_the_api_would_refuse(string years, string lastUsed, string note, string error)
    {
        _server.Skills.Add(new EditableSkill(_server.Know("Docker"), null, null, null, false, null));
        await LoadAsync();
        var row = _model.Skills.Rows[0];
        row.Years = years;
        row.LastUsedYear = lastUsed;
        row.Note = note.Length > 0 ? new string('n', 301) : string.Empty;

        await _model.SaveSkillsCommand.ExecuteAsync(null);

        Assert.Equal(error, row.Error);
        Assert.Equal("Some values are not valid. Correct the marked fields.", _model.Status);
        Assert.DoesNotContain("skills", _server.Calls);
    }

    [Fact]
    public async Task Refuses_more_skills_than_the_api_takes()
    {
        for (var i = 0; i < 301; i++)
        {
            _server.Skills.Add(new EditableSkill(new CatalogSkill(Guid.CreateVersion7(), $"Skill {i}", "other", true), null, null, null, false, null));
        }

        await LoadAsync();
        _model.Skills.Rows[0].Note = "x";
        await _model.SaveSkillsCommand.ExecuteAsync(null);

        Assert.Equal("At most 300.", _model.Status);
    }

    [Fact]
    public async Task Unsaved_skills_stay_when_the_page_is_read_again_and_can_be_discarded()
    {
        _server.Skills.Add(new EditableSkill(_server.Know("Docker"), 3, null, null, false, null));
        await LoadAsync();
        _model.Skills.RemoveCommand.Execute(_model.Skills.Rows[0]);
        Assert.True(_model.Skills.IsEmpty);

        await LoadAsync();
        Assert.Empty(_model.Skills.Rows);
        Assert.True(_model.Skills.IsDirty);

        _model.DiscardSkillsCommand.Execute(null);
        Assert.Equal("Docker", Assert.Single(_model.Skills.Rows).Name);
        Assert.False(_model.Skills.IsDirty);
        Assert.Single(_server.Skills);
    }

    [Fact]
    public async Task Skills_changed_elsewhere_are_shown_with_both_lists_and_not_overwritten()
    {
        var docker = _server.Know("Docker");
        var helm = _server.Know("Helm");
        var git = _server.Know("Git");
        _server.Skills.Add(new EditableSkill(docker, 3, null, null, false, null));
        _server.Skills.Add(new EditableSkill(git, 5, null, null, false, null));
        await LoadAsync();
        var row = _model.Skills.Rows.Single(r => r.Name == "Docker");
        row.Level = row.Levels.Single(l => l.Value == 4);
        await SearchAsync("Own");
        _model.Skills.AddNewCommand.Execute(null);
        _server.Skills.Add(new EditableSkill(helm, null, 2, null, true, null));

        await _model.SaveSkillsCommand.ExecuteAsync(null);

        Assert.Equal("The skills were changed elsewhere meanwhile. Which list should stay?", _model.Conflict);
        Assert.Equal(
            [("Docker", "4 — advanced", "3 — regular"), ("Helm", "not on the list", "years: 2 · Highlight"), ("Own", "no details", "not on the list")],
            _model.ConflictLines.Select(l => (l.Label, l.Mine, l.Theirs)));
        Assert.Equal(3, _server.Skills.Count);
        Assert.DoesNotContain("skills", _server.Calls);

        await _model.KeepMineCommand.ExecuteAsync(null);
        Assert.Equal(["Docker", "Git", "Own"], _server.Skills.Select(s => s.Skill.Name));
        Assert.Null(_model.Conflict);
    }

    [Fact]
    public async Task The_skills_saved_elsewhere_can_stay()
    {
        var docker = _server.Know("Docker");
        _server.Skills.Add(new EditableSkill(docker, 3, null, null, false, null));
        await LoadAsync();
        _model.Skills.Rows[0].Note = "mine";
        _server.Skills[0] = _server.Skills[0] with { Note = "theirs" };
        await _model.SaveSkillsCommand.ExecuteAsync(null);

        await _model.UseTheirsCommand.ExecuteAsync(null);

        Assert.Equal("theirs", Assert.Single(_model.Skills.Rows).Note);
        Assert.False(_model.Skills.IsDirty);
        Assert.Null(_model.Conflict);
        Assert.Equal("theirs", _server.Skills[0].Note);
    }

    [Fact]
    public async Task The_same_skills_in_another_order_are_no_conflict()
    {
        _server.Skills.Add(new EditableSkill(_server.Know("Docker"), 3, 2.0m, null, false, null));
        _server.Skills.Add(new EditableSkill(_server.Know("Git"), 5, null, null, false, null));
        await LoadAsync();
        _model.Skills.Rows[0].Note = "mine";
        _server.Skills.Reverse();

        await _model.SaveSkillsCommand.ExecuteAsync(null);

        Assert.Null(_model.Conflict);
        Assert.Contains(_server.Skills, s => s.Note == "mine");
    }

    [Fact]
    public async Task A_skill_that_left_the_catalogue_is_named_as_the_reason()
    {
        _server.Skills.Add(new EditableSkill(_server.Know("Docker"), null, null, null, false, null));
        await LoadAsync();
        _model.Skills.Rows[0].Note = "x";
        _server.Failure = new ApiRejectedException("skill_not_found", "400");

        await _model.SaveSkillsCommand.ExecuteAsync(null);

        Assert.StartsWith("A skill is no longer in the catalogue.", _model.Status, StringComparison.Ordinal);
        Assert.Equal("x", _model.Skills.Rows[0].Note);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("pl-PL")]
    public void Every_text_of_the_forms_exists_in_both_languages(string culture)
    {
        using var ui = new UiCulture(culture);
        string[] keys =
        [
            .. Enum.GetValues<EntryKind>().SelectMany(kind => SectionTexts.Select(text => $"mySkills.{text}.{kind}")),
            .. Enum.GetValues<EntryKind>().SelectMany(kind => ProfileForms.Form(kind).Fields.Select(field => field.Label)),
            .. Enum.GetValues<ElementKind>().Select(kind => $"mySkills.kind.{kind}"),
            .. ProfileForms.SkillCategories.Select(category => $"mySkills.category.{category}"),
            .. ProfileForms.LanguageLevels.Select(level => $"mySkills.languageLevel.{level}"),
            .. Enumerable.Range(1, 5).Select(level => $"mySkills.level.{level}"),
        ];

        Assert.All(keys, key => Assert.NotEqual(key, Resources.Texts.Get(key)));
    }
}
