using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Local;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Users;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>A section of the page: the skills (no <see cref="Kind"/>), a kind of entries, or the Proposals inbox.</summary>
public sealed record ProfileSectionTab(EntryKind? Kind, string Title, int Count, bool IsSelected, bool IsProposals = false)
{
    public string Text => $"{Title} ({Count})";

    public string AccessibleName => IsSelected ? Texts.Format("mySkills.sectionSelected", Text) : Text;
}

/// <summary>An entry of the selected section as the list shows it.</summary>
public sealed record EntryRow(ProfileEntry Entry, string Heading, string Details, string? Rows, bool IsFirst, bool IsLast)
{
    public string EditName => Texts.Format("mySkills.editNamed", Heading);

    public string DeleteName => Texts.Format("mySkills.deleteNamed", Heading);

    public string MoveUpName => Texts.Format("mySkills.moveUp", Heading);

    public string MoveDownName => Texts.Format("mySkills.moveDown", Heading);

    public bool CanMoveUp => !IsFirst;

    public bool CanMoveDown => !IsLast;
}

/// <summary>A difference between the user's version and the one saved elsewhere meanwhile.</summary>
public sealed record ConflictLine(string Label, string Mine, string Theirs)
{
    public string AccessibleName => $"{Label}. {Texts.Get("mySkills.conflict.mine")}: {Mine}. {Texts.Get("mySkills.conflict.theirs")}: {Theirs}";
}

/// <summary>
/// My skills: the whole profile library (skills, certificates, education, languages, projects, experience), the only facts the
/// AI chooses from for an offer. It is the same data as in the web app and is not kept on this computer: the page needs the
/// local API. A change made elsewhere meanwhile is never overwritten unasked: both versions are shown.
/// </summary>
public sealed partial class MySkillsViewModel : ObservableObject, IDisposable
{
    private static readonly EntryKind?[] Order =
        [null, EntryKind.Certifications, EntryKind.Educations, EntryKind.Languages, EntryKind.Projects, EntryKind.Experiences];

    private readonly ProfileEditor _editor;
    private readonly IUserConfirmation _confirmation;
    private readonly IAuthService _auth;
    private readonly INavigator _navigator;
    private readonly TimeProvider _time;
    private readonly IProfileTranslator? _translator;
    private EditableProfile _profile = new([], []);

    /// <summary>The account the page shows (the page lives as long as the app, across sign-ins).</summary>
    private string? _shownFor;

    private int _busy;

    /// <summary>What "keep mine" saves and "use theirs" shows; set while a conflict is shown.</summary>
    private Func<Task>? _keepMine;

    private Action? _useTheirs;

    public MySkillsViewModel(
        ProfileEditor editor, IUserConfirmation confirmation, IAuthService auth, INavigator navigator, TimeProvider time,
        IGitHubProjects? github = null, IProfileProposalsClient? proposals = null, IProfileTranslator? translator = null,
        IProfileDocuments? documents = null, Platform.IFileChooser? files = null)
    {
        _translator = translator;
        if (translator is not null)
        {
            MissingLanguages = new MissingLanguagesViewModel(editor, translator);
            MissingLanguages.Saved += (_, _) => LoadCommand.Execute(null);
        }

        _editor = editor;
        _confirmation = confirmation;
        _auth = auth;
        _navigator = navigator;
        _time = time;
        Skills = new SkillListViewModel(editor, time);
        if (github is not null)
        {
            GitHub = new GitHubImportViewModel(github, auth, navigator) { Open = OpenProposalAsync };
        }

        if (proposals is not null)
        {
            Proposals = new ProposalsInboxViewModel(proposals, documents, files)
            {
                OnProfileChanged = async ct =>
                {
                    await RunAsync(async () => Show(await _editor.GetAsync(ct)));
                    ShowSections();
                },
            };
        }

        ShowSections();
    }

    public SkillListViewModel Skills { get; }

    /// <summary>Projects from GitHub (shown in the projects section).</summary>
    public GitHubImportViewModel? GitHub { get; }

    /// <summary>Profile proposals inbox (shown in the Proposals tab).</summary>
    public ProposalsInboxViewModel? Proposals { get; }

    /// <summary>Texts of positions and projects in one language only (shown in those sections); null without AI.</summary>
    public MissingLanguagesViewModel? MissingLanguages { get; }

    public bool ShowsMissingLanguages => MissingLanguages is not null && !IsProposals && Section is EntryKind.Experiences or EntryKind.Projects && Editor is null;

    public bool CanImportProjects => !IsProposals && GitHub is not null && Section == EntryKind.Projects && Editor is null;

    [ObservableProperty]
    public partial IReadOnlyList<ProfileSectionTab> Sections { get; set; } = [];

    /// <summary>True when the Proposals inbox tab is active.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSkills), nameof(IsEntryList), nameof(CanImportProjects), nameof(SectionTitle), nameof(ShowsMissingLanguages))]
    public partial bool IsProposals { get; set; }

    /// <summary>The selected section's kind of entries; null: the skills.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSkills), nameof(IsEntryList), nameof(CanImportProjects), nameof(SectionTitle), nameof(AddText), nameof(EmptyText), nameof(ShowsMissingLanguages))]
    public partial EntryKind? Section { get; set; }

    public bool IsSkills => !IsProposals && Section is null;

    public bool IsEntryList => !IsProposals && Section is not null && Editor is null;

    public string SectionTitle => IsProposals ? Texts.Get("proposals.title") : SectionName(Section);

    public string AddText => Section is { } kind ? Texts.Get($"mySkills.add.{kind}") : string.Empty;

    public string EmptyText => Section is { } kind ? Texts.Get($"mySkills.empty.{kind}") : Texts.Get("mySkills.empty.skills");

    public ObservableCollection<EntryRow> Entries { get; } = [];

    [ObservableProperty]
    public partial bool HasNoEntries { get; set; }

    /// <summary>The form of the entry being added or changed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEntryList), nameof(IsEditing), nameof(CanImportProjects), nameof(ShowsMissingLanguages))]
    public partial EntryEditorViewModel? Editor { get; set; }

    public bool IsEditing => Editor is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(SaveEntryCommand), nameof(SaveSkillsCommand), nameof(KeepMineCommand), nameof(UseTheirsCommand))]
    public partial bool IsBusy { get; set; }

    public bool IsIdle => !IsBusy;

    /// <summary>What was done or what went wrong.</summary>
    [ObservableProperty]
    public partial string? Status { get; set; }

    /// <summary>Set while the user has to choose between two versions.</summary>
    [ObservableProperty]
    public partial string? Conflict { get; set; }

    public ObservableCollection<ConflictLine> ConflictLines { get; } = [];

    public void Dispose() => Skills.Dispose();

    /// <summary>Reads the library; changes not saved yet stay.</summary>
    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        // Another account on this computer: nothing of the previous one stays on screen.
        var account = _auth.Current is { } current ? LocalAccountData.Key(current) : null;
        if (account != _shownFor)
        {
            CloseConflict();
            Editor = null;
            Section = null;
            Status = null;
            GitHub?.Clear();
            Skills.Replace([]);
            Show(new EditableProfile([], []));
            _shownFor = account;
        }

        await RunAsync(async () =>
        {
            Show(await _editor.GetAsync(cancellationToken));
            if (Proposals is not null)
            {
                await Proposals.LoadAsync(cancellationToken);
                ShowSections();
            }
        });
    }

    /// <summary>Shows another section; an open form with changes asks first (unsaved skills stay).</summary>
    [RelayCommand]
    private async Task SelectSectionAsync(ProfileSectionTab? tab)
    {
        if (tab is null || (tab.IsProposals == IsProposals && tab.Kind == Section) || !await LeaveFormAsync())
        {
            return;
        }

        Status = null;
        IsProposals = tab.IsProposals;
        Section = tab.IsProposals ? null : tab.Kind;
        ShowSections();
        ShowEntries();
    }

    [RelayCommand]
    private void AddEntry()
    {
        if (Section is { } kind)
        {
            Status = null;
            Editor = new EntryEditorViewModel(kind, null, translator: _translator);
        }
    }

    [RelayCommand]
    private void EditEntry(EntryRow? row)
    {
        if (row is not null)
        {
            Status = null;
            Editor = new EntryEditorViewModel(row.Entry.Kind, row.Entry, translator: _translator);
        }
    }

    [RelayCommand]
    private async Task CancelEntryAsync() => await LeaveFormAsync();

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task SaveEntryAsync()
    {
        if (Editor is not { } form)
        {
            return;
        }

        if (!form.Validate())
        {
            Status = Texts.Get("mySkills.invalid");
            return;
        }

        await RunAsync(async () =>
        {
            var entry = form.ToEntry();
            var outcome = await _editor.SaveAsync(entry, form.Original, CancellationToken.None);
            if (outcome.Saved is { } saved)
            {
                CloseConflict();
                Editor = null;
                Show(await _editor.GetAsync(CancellationToken.None));
                Status = Texts.Format("mySkills.saved", ProfileForms.Heading(saved));
                if (form.HasNotes && GitHub is not null)
                {
                    await GitHub.RefreshAsync(CancellationToken.None);
                }

                return;
            }

            ShowConflict(form, entry, outcome.Theirs);
        });
    }

    [RelayCommand]
    private async Task DeleteEntryAsync(EntryRow? row)
    {
        if (row is null || IsBusy
            || !await _confirmation.ConfirmAsync(
                Texts.Get("mySkills.delete"), Texts.Format("mySkills.confirmDelete", row.Heading), Texts.Get("mySkills.delete"), Texts.Get("mySkills.cancel")))
        {
            return;
        }

        await RunAsync(async () =>
        {
            var deleted = await _editor.DeleteAsync(row.Entry, CancellationToken.None);
            Show(await _editor.GetAsync(CancellationToken.None));
            Status = Texts.Format(deleted ? "mySkills.deleted" : "mySkills.changedBeforeDelete", row.Heading);
        });
    }

    [RelayCommand]
    private Task MoveUpAsync(EntryRow? row) => MoveAsync(row, -1);

    [RelayCommand]
    private Task MoveDownAsync(EntryRow? row) => MoveAsync(row, 1);

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task SaveSkillsAsync()
    {
        if (Skills.Validate() is { } invalid)
        {
            Status = invalid;
            return;
        }

        await RunAsync(async () =>
        {
            var (outcome, message) = await Skills.SaveAsync(CancellationToken.None);
            if (outcome.Theirs is { } theirs)
            {
                ShowConflict(theirs);
                return;
            }

            CloseConflict();
            Show(await _editor.GetAsync(CancellationToken.None));
            Status = message;
        });
    }

    [RelayCommand]
    private void DiscardSkills()
    {
        CloseConflict();
        Skills.DiscardCommand.Execute(null);
        Skills.Show(_profile.Skills);
        Status = null;
    }

    /// <summary>After a conflict: the user's version replaces the one saved elsewhere.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task KeepMineAsync()
    {
        if (_keepMine is { } keep)
        {
            CloseConflict();
            await keep();
        }
    }

    /// <summary>After a conflict: the version saved elsewhere stays and the user's changes are dropped.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task UseTheirsAsync()
    {
        if (_useTheirs is { } use)
        {
            CloseConflict();
            use();
            Status = null;
            await LoadAsync(CancellationToken.None);
        }
    }

    /// <summary>Opens a proposed project as a form, made from the project as it is now when the repository has one already.</summary>
    private async Task OpenProposalAsync(ProjectProposal proposal)
    {
        Show(await _editor.GetAsync(CancellationToken.None));
        var existing = _profile.Of(EntryKind.Projects).FirstOrDefault(project => project.Id is not null && project.Id == proposal.Repository.ProjectId);
        Status = null;
        Editor = new EntryEditorViewModel(EntryKind.Projects, existing, GitHubDrafts.Merge(existing, proposal), Notes(proposal, existing), _translator);
    }

    private static List<string> Notes(ProjectProposal proposal, ProfileEntry? existing)
    {
        List<string> notes = [Texts.Format(existing is null ? "github.newTitle" : "github.updateTitle", proposal.Repository.Name)];
        if (proposal.Provider is { } provider)
        {
            var who = Texts.Get(provider == Ai.AiProvider.ClaudeCode ? "fill.provider.claudeCode" : "fill.provider.server");
            notes.Add($"{Texts.Get("github.checkAi")} {Texts.Format("github.provider", who)}");
        }
        else
        {
            notes.Add(Texts.Get("github.checkPlain"));
        }

        if (proposal.Technologies.Count > 0)
        {
            notes.Add(Texts.Format("github.technologies", string.Join(", ", proposal.Technologies.Select(t => $"{t.Name} ({Source(t.Source)})"))));
        }

        notes.AddRange(proposal.Elements.Select(e => $"{e.TextEn ?? e.TextPl} — {Source(e.Source)}: “{e.Evidence}”"));
        if (GitHubDrafts.KeepsOwnDescription(existing, proposal))
        {
            notes.Add($"{Texts.Get("github.otherDescription")}: {string.Join(" / ", new[] { proposal.DescriptionPl, proposal.DescriptionEn }.Where(text => text is not null))}");
        }

        notes.AddRange(proposal.Warnings.Select(w => $"{Texts.Get("github.leftOut")}: {w.Text} — {Reason(w.Code)}"));
        if (proposal.ReadmeTruncated)
        {
            notes.Add(Texts.Get("github.truncatedReadme"));
        }

        return notes;
    }

    private static string Source(RepositorySource source) => Texts.Get($"github.source.{source}");

    private static string Reason(string code)
    {
        var key = $"github.warning.{code}";
        var text = Texts.Get(key);
        return text == key ? code : text;
    }

    private async Task MoveAsync(EntryRow? row, int step)
    {
        if (row?.Entry.Id is not { } id || IsBusy)
        {
            return;
        }

        await RunAsync(async () =>
        {
            try
            {
                await _editor.MoveAsync(row.Entry.Kind, id, step, CancellationToken.None);
            }
            finally
            {
                // Also after a failure in the middle: the list shows what the server holds.
                Show(await _editor.GetAsync(CancellationToken.None));
            }
        });
    }

    /// <summary>Closes the form; with changes only after the user confirms.</summary>
    private async Task<bool> LeaveFormAsync()
    {
        if (Editor is { IsChanged: true }
            && !await _confirmation.ConfirmAsync(
                Texts.Get("mySkills.discard"), Texts.Get("mySkills.confirmDiscard"), Texts.Get("mySkills.discard"), Texts.Get("mySkills.keepEditing")))
        {
            return false;
        }

        if (Editor is not null)
        {
            CloseConflict();
            Editor = null;
        }

        return true;
    }

    private void ShowConflict(EntryEditorViewModel form, ProfileEntry mine, ProfileEntry? theirs)
    {
        ConflictLines.Clear();
        if (theirs is not null)
        {
            foreach (var field in ProfileForms.Form(form.Kind).Fields.Where(field => mine.Field(field.Name) != theirs.Field(field.Name)))
            {
                ConflictLines.Add(new ConflictLine(Texts.Get(field.Label), Shown(field, mine), Shown(field, theirs)));
            }

            if (mine.IsPublic != theirs.IsPublic)
            {
                ConflictLines.Add(new ConflictLine(Texts.Get("mySkills.field.isPublic"), YesNo(mine.IsPublic), YesNo(theirs.IsPublic)));
            }

            if (!mine.Items.SequenceEqual(theirs.Items))
            {
                ConflictLines.Add(new ConflictLine(form.ItemsTitle, Lines(mine), Lines(theirs)));
            }
        }

        Conflict = Texts.Format(theirs is null ? "mySkills.conflict.deleted" : "mySkills.conflict.entry", ProfileForms.Heading(theirs ?? mine));
        _keepMine = async () =>
        {
            form.Rebase(theirs);
            await SaveEntryAsync();
        };
        _useTheirs = () => Editor = null;
    }

    private void ShowConflict(IReadOnlyList<EditableSkill> theirs)
    {
        ConflictLines.Clear();
        var none = Texts.Get("mySkills.conflict.notListed");
        foreach (var skill in theirs)
        {
            var row = Skills.Rows.FirstOrDefault(r => r.SkillId == skill.Skill.Id);
            var mine = row?.Summary ?? none;
            var other = SkillRowModel.SummaryOf(skill.Level, skill.YearsOfExperience, skill.LastUsedYear, skill.IsHighlighted, skill.Note);
            if (mine != other)
            {
                ConflictLines.Add(new ConflictLine(skill.Skill.Name, mine, other));
            }
        }

        foreach (var row in Skills.Rows.Where(r => theirs.All(skill => skill.Skill.Id != r.SkillId)))
        {
            ConflictLines.Add(new ConflictLine(row.Name, row.Summary, none));
        }

        Conflict = Texts.Get("mySkills.conflict.skills");
        _keepMine = async () =>
        {
            Skills.Rebase(theirs);
            await SaveSkillsAsync();
        };
        _useTheirs = () => Skills.Replace(theirs);
    }

    private void CloseConflict()
    {
        Conflict = null;
        ConflictLines.Clear();
        _keepMine = null;
        _useTheirs = null;
    }

    private void Show(EditableProfile profile)
    {
        _profile = profile;
        Skills.Show(profile.Skills);
        MissingLanguages?.Show(profile);
        ShowSections();
        ShowEntries();
    }

    private void ShowSections()
    {
        var tabs = Order
            .Select(kind => new ProfileSectionTab(
                kind,
                SectionName(kind),
                kind is { } entries ? _profile.Of(entries).Count : _profile.Skills.Count,
                !IsProposals && kind == Section))
            .ToList();
        if (Proposals is not null)
        {
            tabs.Add(new ProfileSectionTab(null, Texts.Get("proposals.tab"), Proposals.PendingCount, IsProposals, IsProposals: true));
        }

        Sections = tabs;
    }

    private void ShowEntries()
    {
        Entries.Clear();
        if (Section is not { } kind)
        {
            HasNoEntries = false;
            return;
        }

        var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
        var list = _profile.Of(kind);
        var rows = ProfileForms.Form(kind).ItemsHaveKind ? "mySkills.elementCount" : "mySkills.bulletCount";
        for (var i = 0; i < list.Count; i++)
        {
            var entry = list[i];
            Entries.Add(new EntryRow(
                entry,
                ProfileForms.Heading(entry),
                ProfileForms.Details(entry, today),
                entry.Items.Count > 0 ? Texts.Format(rows, entry.Items.Count) : null,
                IsFirst: i == 0,
                IsLast: i == list.Count - 1));
        }

        HasNoEntries = list.Count == 0;
    }

    private static string SectionName(EntryKind? kind) => Texts.Get(kind is { } entries ? $"mySkills.section.{entries}" : "mySkills.section.skills");

    private static string Shown(FieldSpec field, ProfileEntry entry) =>
        (field.Type == FieldType.Level ? ProfileForms.LevelName(entry.Field(field.Name)) : entry.Field(field.Name)) ?? "—";

    private static string YesNo(bool value) => Texts.Get(value ? "mySkills.yes" : "mySkills.no");

    private static string Lines(ProfileEntry entry) =>
        entry.Items.Count == 0 ? "—" : string.Join('\n', entry.Items.Select(item => $"• {string.Join(" / ", new[] { item.TextPl, item.TextEn }.Where(text => text is not null))}"));

    /// <summary>Runs a call to the server and says what went wrong.</summary>
    private async Task RunAsync(Func<Task> call)
    {
        IsBusy = ++_busy > 0;
        try
        {
            await call();
        }
        catch (ApiUnavailableException)
        {
            Status = Texts.Get("mySkills.unavailable");
        }
        catch (ApiRejectedException refused)
        {
            Status = Texts.Get(refused.Code == "skill_not_found" ? "mySkills.skillNotFound" : "mySkills.refused");
        }
        catch (SessionExpiredException)
        {
            await _auth.SignOutAsync(CancellationToken.None);
            await _navigator.ShowSignInAsync();
        }
        finally
        {
            IsBusy = --_busy > 0;
        }
    }
}
