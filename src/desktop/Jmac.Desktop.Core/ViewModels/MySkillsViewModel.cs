using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Local;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Users;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>A section of the page: the skills (no <see cref="Kind"/>), a kind of entries, or the Proposals inbox.</summary>
public sealed record ProfileSectionTab(EntryKind? Kind, string Title, int Count, bool IsSelected, bool IsProposals = false)
{
    public string Text => $"{Title} ({Count})";

    public string AccessibleName => IsSelected ? Texts.Format("mySkills.sectionSelected", Text) : Text;
}

/// <summary>An entry of the selected section as the list shows it.</summary>
public sealed partial class EntryRow(ProfileEntry entry, string heading, string details, string? rows, bool isFirst, bool isLast) : ObservableObject
{
    public ProfileEntry Entry { get; } = entry;

    public string Heading { get; } = heading;

    public string Details { get; } = details;

    public string? Rows { get; } = rows;

    /// <summary>Moving and deleting are shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MoreText), nameof(MoreName))]
    public partial bool IsMoreOpen { get; set; }

    private string More => Texts.Get(IsMoreOpen ? "mySkills.less" : "mySkills.more");

    public string MoreText => $"{More} {(IsMoreOpen ? "▴" : "▾")}";

    public string MoreName => $"{More}: {Heading}";

    public string EditName => Texts.Format("mySkills.editNamed", Heading);

    public string DeleteName => Texts.Format("mySkills.deleteNamed", Heading);

    public string MoveUpName => Texts.Format("mySkills.moveUp", Heading);

    public string MoveDownName => Texts.Format("mySkills.moveDown", Heading);

    public bool CanMoveUp { get; } = !isFirst;

    public bool CanMoveDown { get; } = !isLast;

    [RelayCommand]
    private void ToggleMore() => IsMoreOpen = !IsMoreOpen;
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
    /// <summary>Whether the optional fields of the forms stay open (kept on this computer).</summary>
    private const string MoreOpenKey = "profile.moreDetails";

    /// <summary>The same order as in the web app.</summary>
    private static readonly EntryKind?[] Order =
        [null, EntryKind.Experiences, EntryKind.Projects, EntryKind.Certifications, EntryKind.Educations, EntryKind.Languages];

    private readonly ProfileEditor _editor;
    private readonly IUserConfirmation _confirmation;
    private readonly IAuthService _auth;
    private readonly INavigator _navigator;
    private readonly TimeProvider _time;
    private readonly IProfileTranslator? _translator;
    private readonly ISettingsStore? _settings;
    private bool _moreOpen;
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
        IProfileDocuments? documents = null, Platform.IFileChooser? files = null, ISettingsStore? settings = null)
    {
        _settings = settings;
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
        Skills.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SkillListViewModel.IsEditing) or nameof(SkillListViewModel.IsDirty))
            {
                OnPropertyChanged(nameof(CanAddSkills));
                OnPropertyChanged(nameof(HasUnsavedSkills));
                EditSkillCommand.NotifyCanExecuteChanged();
            }
        };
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

            // The tab is there only while something waits.
            Proposals.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ProposalsInboxViewModel.PendingCount))
                {
                    ShowSections();
                }
            };
        }

        ShowSections();
    }

    public SkillListViewModel Skills { get; }

    /// <summary>Projects from GitHub (shown on "Add from a file or GitHub").</summary>
    public GitHubImportViewModel? GitHub { get; }

    /// <summary>Profile proposals inbox (shown in the Proposals tab, its PDF on "Add from a file or GitHub").</summary>
    public ProposalsInboxViewModel? Proposals { get; }

    /// <summary>Texts of positions and projects in one language only (shown in those sections); null without AI.</summary>
    public MissingLanguagesViewModel? MissingLanguages { get; }

    public bool ShowsMissingLanguages => MissingLanguages is not null && !IsProposals && !IsImport && Section is EntryKind.Experiences or EntryKind.Projects && Editor is null;

    public bool CanImportProjects => ShowsImport && GitHub is not null;

    /// <summary>There is something to add from: a file or GitHub.</summary>
    public bool CanAddFrom => GitHub is not null || Proposals is { CanAddFromPdf: true };

    [ObservableProperty]
    public partial IReadOnlyList<ProfileSectionTab> Sections { get; set; } = [];

    /// <summary>True when the Proposals inbox tab is active.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSkills), nameof(IsEntryList), nameof(CanImportProjects), nameof(SectionTitle), nameof(ShowsMissingLanguages))]
    public partial bool IsProposals { get; set; }

    /// <summary>True on "Add from a file or GitHub", the one place to fill the library from outside.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSkills), nameof(IsEntryList), nameof(ShowsImport), nameof(CanImportProjects), nameof(ShowsMissingLanguages))]
    public partial bool IsImport { get; set; }

    /// <summary>The page's content while no proposed project is open as a form.</summary>
    public bool ShowsImport => IsImport && Editor is null;

    /// <summary>The way to the inbox when nothing waits too: what was saved automatically is listed there.</summary>
    public string ProposalsText => Texts.Format("mySkills.reviewProposals", Proposals?.PendingCount ?? 0);

    /// <summary>The selected section's kind of entries; null: the skills.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSkills), nameof(IsEntryList), nameof(CanImportProjects), nameof(SectionTitle), nameof(AddText), nameof(EmptyText), nameof(ShowsMissingLanguages))]
    public partial EntryKind? Section { get; set; }

    public bool IsSkills => !IsProposals && !IsImport && Section is null;

    public bool IsEntryList => !IsProposals && !IsImport && Section is not null && Editor is null;

    public string SectionTitle => IsProposals ? Texts.Get("proposals.title") : SectionName(Section);

    public string AddText => Section is { } kind ? Texts.Get($"mySkills.add.{kind}") : string.Empty;

    public string EmptyText => Section is { } kind ? Texts.Get($"mySkills.empty.{kind}") : Texts.Get("mySkills.empty.skills");

    public ObservableCollection<EntryRow> Entries { get; } = [];

    [ObservableProperty]
    public partial bool HasNoEntries { get; set; }

    /// <summary>The form of the entry being added or changed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEntryList), nameof(IsEditing), nameof(ShowsImport), nameof(CanImportProjects), nameof(ShowsMissingLanguages))]
    public partial EntryEditorViewModel? Editor { get; set; }

    public bool IsEditing => Editor is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(SaveEntryCommand), nameof(SaveSkillsCommand), nameof(EditSkillCommand), nameof(KeepMineCommand), nameof(UseTheirsCommand))]
    public partial bool IsBusy { get; set; }

    public bool IsIdle => !IsBusy;

    /// <summary>Skills are added while no skill's fields are open: each change is saved on its own.</summary>
    public bool CanAddSkills => !Skills.IsEditing;

    public bool CanEditSkill => IsIdle && !Skills.IsEditing && !Skills.IsDirty;

    /// <summary>A change of the list that could not be saved: saved again or discarded.</summary>
    public bool HasUnsavedSkills => Skills.IsDirty && !Skills.IsEditing;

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
            IsImport = false;
            Status = null;
            GitHub?.Clear();
            Skills.Replace([]);
            Show(new EditableProfile([], []));
            _shownFor = account;
        }

        if (_settings is not null)
        {
            _moreOpen = await _settings.GetAsync(MoreOpenKey, cancellationToken) == "true";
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

    /// <summary>Shows another section; an open form with changes asks first.</summary>
    [RelayCommand]
    private async Task SelectSectionAsync(ProfileSectionTab? tab)
    {
        if (tab is null || (!IsImport && tab.IsProposals == IsProposals && tab.Kind == Section) || !await LeaveFormAsync())
        {
            return;
        }

        ShowPlace(tab.Kind, tab.IsProposals);
    }

    /// <summary>"Add from a file or GitHub".</summary>
    [RelayCommand]
    private async Task OpenImportAsync()
    {
        if (!IsImport && await LeaveFormAsync())
        {
            ShowPlace(null, isImport: true);
        }
    }

    [RelayCommand]
    private async Task OpenProposalsAsync()
    {
        if (!IsProposals && await LeaveFormAsync())
        {
            ShowPlace(null, isProposals: true);
        }
    }

    private void ShowPlace(EntryKind? section, bool isProposals = false, bool isImport = false)
    {
        Status = null;
        IsProposals = isProposals;
        IsImport = isImport;
        Section = section;
        ShowSections();
        ShowEntries();
    }

    /// <summary>Folds or shows the optional fields of the open form (a skill's when given); the next form opens the same way.</summary>
    [RelayCommand]
    private async Task ToggleMoreAsync(SkillRowModel? row)
    {
        _moreOpen = !(row?.IsMoreOpen ?? Editor?.IsMoreOpen ?? _moreOpen);
        if (row is not null)
        {
            row.IsMoreOpen = _moreOpen;
        }
        else if (Editor is { } form)
        {
            form.IsMoreOpen = _moreOpen;
        }

        if (_settings is not null)
        {
            await _settings.SetAsync(MoreOpenKey, _moreOpen ? "true" : null, CancellationToken.None);
        }
    }

    [RelayCommand]
    private void AddEntry()
    {
        if (Section is { } kind)
        {
            Status = null;
            Editor = new EntryEditorViewModel(kind, null, translator: _translator) { IsMoreOpen = _moreOpen };
        }
    }

    [RelayCommand]
    private void EditEntry(EntryRow? row)
    {
        if (row is not null)
        {
            Status = null;
            Editor = new EntryEditorViewModel(row.Entry.Kind, row.Entry, translator: _translator) { IsMoreOpen = _moreOpen };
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

    /// <summary>Enter in the field that adds a skill: a known one is added and saved at once.</summary>
    [RelayCommand]
    private async Task AddTypedSkillAsync(CancellationToken cancellationToken)
    {
        if (CanAddSkills && IsIdle && await Skills.AddTypedAsync(cancellationToken) is { } name)
        {
            await SaveSkillsAsync(Texts.Format("mySkills.saved", name));
        }
    }

    [RelayCommand]
    private async Task AddSkillAsync(SkillSuggestion? suggestion)
    {
        if (CanAddSkills && IsIdle && suggestion is not null)
        {
            Skills.AddCommand.Execute(suggestion);
            await SaveSkillsAsync(Texts.Format("mySkills.saved", suggestion.Skill.Name));
        }
    }

    [RelayCommand]
    private async Task AddNewSkillAsync()
    {
        if (CanAddSkills && IsIdle && Skills.CanAddNew)
        {
            var name = Skills.Query.Trim();
            Skills.AddNewCommand.Execute(null);
            await SaveSkillsAsync(Texts.Format("mySkills.saved", name));
        }
    }

    [RelayCommand(CanExecute = nameof(CanEditSkill))]
    private void EditSkill(SkillRowModel? row)
    {
        if (row is not null)
        {
            Status = null;
            row.IsMoreOpen = _moreOpen;
            Skills.Open(row);
        }
    }

    [RelayCommand]
    private async Task RemoveSkillAsync(SkillRowModel? row)
    {
        if (row is null || IsBusy
            || !await _confirmation.ConfirmAsync(
                Texts.Get("mySkills.remove"), Texts.Format("mySkills.confirmDelete", row.Name), Texts.Get("mySkills.remove"), Texts.Get("mySkills.cancel")))
        {
            return;
        }

        Skills.RemoveCommand.Execute(row);
        await SaveSkillsAsync(Texts.Format("mySkills.deleted", row.Name));
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task SaveSkillsAsync()
    {
        if (Skills.IsEditing && !Skills.IsDirty)
        {
            DiscardSkills();
            return;
        }

        var open = Skills.Rows.FirstOrDefault(row => row.IsOpen);
        await SaveSkillsAsync(open is null ? null : Texts.Format("mySkills.saved", open.Name));
    }

    /// <param name="done">What was done, said once it is saved; null: "Skills saved."</param>
    private async Task SaveSkillsAsync(string? done)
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

            // A name merged into another one is always said.
            Status = done is not null && message == Texts.Get("mySkills.skillsSaved") ? done : message;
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
        Editor = new EntryEditorViewModel(EntryKind.Projects, existing, GitHubDrafts.Merge(existing, proposal), Notes(proposal, existing), _translator) { IsMoreOpen = _moreOpen };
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

                // The moved entry can be moved on without opening its menu again.
                if (Entries.FirstOrDefault(other => other.Entry.Id == id) is { } moved)
                {
                    moved.IsMoreOpen = row.IsMoreOpen;
                }
            }
        });
    }

    /// <summary>Closes the form; with changes only after the user confirms.</summary>
    private async Task<bool> LeaveFormAsync()
    {
        if ((Editor is { IsChanged: true } || Skills is { IsEditing: true, IsDirty: true })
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

        if (Skills.IsEditing)
        {
            DiscardSkills();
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
                !IsProposals && !IsImport && kind == Section))
            .ToList();
        if (Proposals is not null && (Proposals.PendingCount > 0 || IsProposals))
        {
            tabs.Add(new ProfileSectionTab(null, Texts.Get("proposals.tab"), Proposals.PendingCount, IsProposals, IsProposals: true));
        }

        Sections = tabs;
        OnPropertyChanged(nameof(ProposalsText));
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
                isFirst: i == 0,
                isLast: i == list.Count - 1));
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
