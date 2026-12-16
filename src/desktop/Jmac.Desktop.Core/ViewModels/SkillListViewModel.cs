using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Users;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>A skill being edited; numbers stay as typed until they are saved.</summary>
public sealed partial class SkillRowModel : ObservableObject
{
    private readonly Action _changed;

    public SkillRowModel(Guid? skillId, string name, string category, bool isApproved, EditableSkill? values, Action changed)
    {
        SkillId = skillId;
        Name = name;
        Category = category;
        Details = isApproved ? ProfileForms.CategoryName(category) : $"{ProfileForms.CategoryName(category)} · {Texts.Get("mySkills.unlisted")}";
        Levels = [new(null, "—"), .. Enumerable.Range(1, 5).Select(level => new Choice<byte?>((byte)level, Texts.Get($"mySkills.level.{level}")))];
        Level = Levels.First(level => level.Value == values?.Level);
        Years = values?.YearsOfExperience?.ToString("0.#", CultureInfo.CurrentCulture) ?? string.Empty;
        LastUsedYear = values?.LastUsedYear?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        IsHighlighted = values?.IsHighlighted ?? false;
        Note = values?.Note ?? string.Empty;
        _changed = changed;
    }

    /// <summary>The catalogue's ID; null for a name the catalogue does not know yet (the API adds it).</summary>
    public Guid? SkillId { get; }

    public string Name { get; }

    public string Category { get; }

    public string Details { get; }

    public IReadOnlyList<Choice<byte?>> Levels { get; }

    [ObservableProperty]
    public partial Choice<byte?>? Level { get; set; }

    [ObservableProperty]
    public partial string Years { get; set; }

    [ObservableProperty]
    public partial string LastUsedYear { get; set; }

    [ObservableProperty]
    public partial bool IsHighlighted { get; set; }

    [ObservableProperty]
    public partial string Note { get; set; }

    [ObservableProperty]
    public partial string? Error { get; set; }

    /// <summary>The fields of this skill are shown (one skill at a time).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsClosed))]
    public partial bool IsOpen { get; set; }

    public bool IsClosed => !IsOpen;

    /// <summary>The year of the last use and the note are shown too.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MoreText))]
    public partial bool IsMoreOpen { get; set; }

    public string MoreText => MoreLabel(new[] { LastUsedYear, Note }.Count(text => !string.IsNullOrWhiteSpace(text)), IsMoreOpen);

    /// <summary>"More details (2 filled in)" with the arrow of its state, for every form of the page.</summary>
    internal static string MoreLabel(int filled, bool isOpen) =>
        $"{(filled > 0 ? Texts.Format("mySkills.moreFilled", filled) : Texts.Get("mySkills.moreDetails"))} {(isOpen ? "▴" : "▾")}";

    /// <summary>The category and the values that are set, as the list shows them.</summary>
    public string ListText
    {
        get
        {
            var values = SummaryOf(Level?.Value, ProfileForms.Number(Years), (short?)ProfileForms.Number(LastUsedYear), highlighted: false, Note);
            return values == Texts.Get("mySkills.noDetails") ? Details : $"{Details} · {values}";
        }
    }

    public string EditTitle => Texts.Format("mySkills.editTitle", Name);

    public string EditName => Texts.Format("mySkills.editNamed", Name);

    public string LevelName => Texts.Format("mySkills.levelOf", Name);

    public string YearsName => Texts.Format("mySkills.yearsOf", Name);

    public string LastUsedName => Texts.Format("mySkills.lastUsedOf", Name);

    public string HighlightName => Texts.Format("mySkills.highlightOf", Name);

    public string NoteName => Texts.Format("mySkills.noteOf", Name);

    public string RemoveName => Texts.Format("mySkills.removeNamed", Name);

    public bool Validate()
    {
        Error = Labelled("mySkills.col.years", ProfileForms.YearsError(Years))
            ?? Labelled("mySkills.col.lastUsed", ProfileForms.LastUsedError(LastUsedYear))
            ?? (Note.Trim().Length > ProfileForms.SkillNoteMaxLength
                ? Labelled("mySkills.col.note", Texts.Format("mySkills.error.tooLong", ProfileForms.SkillNoteMaxLength))
                : null);

        // A folded field to correct is shown.
        IsMoreOpen |= Error is not null && ProfileForms.YearsError(Years) is null;
        return Error is null;
    }

    public SkillChange ToChange() => new(
        SkillId,
        SkillId is null ? Name : null,
        SkillId is null ? Category : null,
        Level?.Value,
        ProfileForms.Number(Years),
        (short?)ProfileForms.Number(LastUsedYear),
        IsHighlighted,
        string.IsNullOrWhiteSpace(Note) ? null : Note.Trim());

    /// <summary>The values in one line, as a conflict shows them.</summary>
    public string Summary => SummaryOf(Level?.Value, ProfileForms.Number(Years), (short?)ProfileForms.Number(LastUsedYear), IsHighlighted, Note);

    public static string SummaryOf(byte? level, decimal? years, short? lastUsed, bool highlighted, string? note) =>
        string.Join(
            " · ",
            new[]
            {
                level is null ? null : Texts.Get($"mySkills.level.{level}"),
                years is null ? null : Texts.Format("mySkills.yearsShort", years),
                lastUsed?.ToString(CultureInfo.InvariantCulture),
                highlighted ? Texts.Get("mySkills.col.highlight") : null,
                note?.Trim(),
            }.Where(part => !string.IsNullOrEmpty(part)).DefaultIfEmpty(Texts.Get("mySkills.noDetails")));

    partial void OnLevelChanged(Choice<byte?>? value) => _changed?.Invoke();

    partial void OnYearsChanged(string value) => _changed?.Invoke();

    partial void OnLastUsedYearChanged(string value) => _changed?.Invoke();

    partial void OnIsHighlightedChanged(bool value) => _changed?.Invoke();

    partial void OnNoteChanged(string value) => _changed?.Invoke();

    private static string? Labelled(string label, string? error) => error is null ? null : $"{Texts.Get(label)}: {error}";
}

/// <summary>A skill found in the catalogue, to add with one click.</summary>
public sealed record SkillSuggestion(CatalogSkill Skill, string Text);

/// <summary>
/// The user's skills: a list with the fields of one skill open at a time. The API replaces the whole list, so every change
/// sends all of it. A name is looked up in the catalogue while it is typed, so "k8s" adds Kubernetes instead of a second
/// name for it.
/// </summary>
public sealed partial class SkillListViewModel : ObservableObject, IDisposable
{
    /// <summary>The pause after the last keystroke before the catalogue is searched.</summary>
    public static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(250);

    private readonly ProfileEditor _editor;
    private readonly TimeProvider _time;
    private CancellationTokenSource? _search;

    /// <summary>The list the user's changes are made from.</summary>
    private IReadOnlyList<EditableSkill> _original = [];

    public SkillListViewModel(ProfileEditor editor, TimeProvider time)
    {
        _editor = editor;
        _time = time;
        NewCategories = [.. ProfileForms.SkillCategories.Select(category => new Choice<string>(category, ProfileForms.CategoryName(category)))];
        NewCategory = NewCategories[^1];
    }

    public ObservableCollection<SkillRowModel> Rows { get; } = [];

    public bool IsEmpty => Rows.Count == 0;

    /// <summary>The list has changes that are not saved.</summary>
    [ObservableProperty]
    public partial bool IsDirty { get; set; }

    /// <summary>The fields of a skill are open.</summary>
    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    public ObservableCollection<SkillSuggestion> Suggestions { get; } = [];

    [ObservableProperty]
    public partial bool HasSuggestions { get; set; }

    /// <summary>"Already on your list: Kubernetes.", or null.</summary>
    [ObservableProperty]
    public partial string? AlreadyListed { get; set; }

    /// <summary>The name is not in the catalogue and not on the list: it can be added as a new skill.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddNewCommand))]
    public partial bool CanAddNew { get; set; }

    [ObservableProperty]
    public partial string? AddNewText { get; set; }

    public IReadOnlyList<Choice<string>> NewCategories { get; }

    [ObservableProperty]
    public partial Choice<string>? NewCategory { get; set; }

    /// <summary>The catalogue search running in the background (tests wait for it).</summary>
    internal Task SearchTask { get; private set; } = Task.CompletedTask;

    internal IReadOnlyList<EditableSkill> Original => _original;

    /// <summary>Shows a list read from the server; the user's unsaved changes and open fields are never replaced.</summary>
    public void Show(IReadOnlyList<EditableSkill> skills)
    {
        if (IsDirty || IsEditing)
        {
            return;
        }

        Replace(skills);
    }

    /// <summary>Forgets the user's changes and shows this list.</summary>
    public void Replace(IReadOnlyList<EditableSkill> skills)
    {
        ArgumentNullException.ThrowIfNull(skills);
        _original = skills;
        Rows.Clear();
        foreach (var skill in skills)
        {
            Rows.Add(new SkillRowModel(skill.Skill.Id, skill.Skill.Name, skill.Skill.Category, skill.Skill.IsApproved, skill, Changed));
        }

        IsDirty = false;
        IsEditing = false;
        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>Shows the fields of this skill, and of no other.</summary>
    public void Open(SkillRowModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        foreach (var other in Rows)
        {
            other.IsOpen = other == row;
        }

        IsEditing = true;
    }

    /// <summary>The user keeps their list after a conflict: it is now made from what the server has.</summary>
    public void Rebase(IReadOnlyList<EditableSkill> theirs) => _original = theirs;

    [RelayCommand]
    private void Discard() => Replace(_original);

    [RelayCommand]
    private void Add(SkillSuggestion? suggestion)
    {
        if (suggestion is null || Rows.Any(row => row.SkillId == suggestion.Skill.Id))
        {
            return;
        }

        AddRow(new SkillRowModel(suggestion.Skill.Id, suggestion.Skill.Name, suggestion.Skill.Category, suggestion.Skill.IsApproved, null, Changed));
    }

    /// <summary>
    /// Enter: adds the skill with exactly the typed name, or the only one the catalogue finds for it ("k8s"). With more of
    /// them, or none, the user chooses from what the page shows. Returns the name of the added skill, or null.
    /// </summary>
    public async Task<string?> AddTypedAsync(CancellationToken cancellationToken)
    {
        var name = Query.Trim();
        if (name.Length == 0)
        {
            return null;
        }

        IReadOnlyList<CatalogSkill> found;
        try
        {
            found = await _editor.SearchSkillsAsync(name, cancellationToken);
        }
        catch (Exception failure) when (failure is ApiUnavailableException or ApiRejectedException or SessionExpiredException)
        {
            // Nothing can be recognised without the catalogue; a new skill can still be added with its button.
            return null;
        }

        var skill = found.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) ?? (found.Count == 1 ? found[0] : null);

        // Something else was typed while the catalogue answered, or the skill is already listed.
        if (skill is null || Query.Trim() != name || Rows.Any(row => row.SkillId == skill.Id))
        {
            return null;
        }

        AddRow(new SkillRowModel(skill.Id, skill.Name, skill.Category, skill.IsApproved, null, Changed));
        return skill.Name;
    }

    [RelayCommand(CanExecute = nameof(CanAddNew))]
    private void AddNew()
    {
        var name = Query.Trim();
        if (name.Length > 0)
        {
            AddRow(new SkillRowModel(null, name, NewCategory?.Value ?? "other", isApproved: false, null, Changed));
        }
    }

    [RelayCommand]
    private void Remove(SkillRowModel? row)
    {
        if (row is not null && Rows.Remove(row))
        {
            IsEditing = Rows.Any(other => other.IsOpen);
            Changed();
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    /// <summary>Why the list cannot be saved, or null.</summary>
    public string? Validate()
    {
        var valid = true;
        foreach (var row in Rows)
        {
            valid &= row.Validate();
        }

        if (Rows.Count > ProfileForms.MaxSkills)
        {
            return Texts.Format("mySkills.error.tooMany", ProfileForms.MaxSkills);
        }

        return valid ? null : Texts.Get("mySkills.invalid");
    }

    /// <summary>Saves the list. Names the API merged into a skill already listed are returned in the text to show.</summary>
    public async Task<(SkillsOutcome Outcome, string Message)> SaveAsync(CancellationToken cancellationToken)
    {
        var sent = Rows.ToList();
        var outcome = await _editor.SaveSkillsAsync([.. sent.Select(row => row.ToChange())], _original, cancellationToken);
        if (outcome.Saved is not { } saved)
        {
            return (outcome, string.Empty);
        }

        Replace(saved);
        var kept = saved.Select(skill => skill.Skill.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var merged = saved.Count < sent.Count ? sent.Where(row => row.SkillId is null && !kept.Contains(row.Name)).Select(row => row.Name).ToList() : [];
        return (outcome, merged.Count > 0 ? Texts.Format("mySkills.merged", string.Join(", ", merged)) : Texts.Get("mySkills.skillsSaved"));
    }

    public void Dispose()
    {
        _search?.Cancel();
        _search?.Dispose();
        _search = null;
    }

    partial void OnQueryChanged(string value)
    {
        _search?.Cancel();
        _search?.Dispose();
        _search = new CancellationTokenSource();
        SearchTask = SearchAsync(value.Trim(), _search.Token);
    }

    private async Task SearchAsync(string name, CancellationToken cancellationToken)
    {
        // Until the catalogue answered for exactly this name, a known one could be added as new.
        ShowFound([], name, settled: false);
        if (name.Length == 0)
        {
            return;
        }

        try
        {
            await Task.Delay(SearchDelay, _time, cancellationToken);
            IReadOnlyList<CatalogSkill> found;
            try
            {
                found = await _editor.SearchSkillsAsync(name, cancellationToken);
            }
            catch (Exception failure) when (failure is ApiUnavailableException or ApiRejectedException or SessionExpiredException)
            {
                // Counts as "no matches": skills can still be added, and saving reports any merge (and an ended session).
                found = [];
            }

            cancellationToken.ThrowIfCancellationRequested();
            ShowFound(found, name, settled: true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A newer search replaced this one.
        }
    }

    private void ShowFound(IReadOnlyList<CatalogSkill> found, string name, bool settled)
    {
        bool Taken(CatalogSkill skill) => Rows.Any(row => row.SkillId == skill.Id);
        Suggestions.Clear();
        foreach (var skill in found.Where(skill => !Taken(skill)))
        {
            Suggestions.Add(new SkillSuggestion(skill, Texts.Format("mySkills.addNamed", skill.Name, ProfileForms.CategoryName(skill.Category))));
        }

        HasSuggestions = Suggestions.Count > 0;

        // A match by name or alias that is already listed ("k8s" while Kubernetes is on the list): the API would resolve a
        // new "k8s" to the same skill and keep only one of the two.
        var listed = found.Where(Taken).Select(skill => skill.Name).ToList();
        AlreadyListed = listed.Count > 0 ? Texts.Format("mySkills.alreadyListed", string.Join(", ", listed)) : null;
        AddNewText = Texts.Format("mySkills.addNew", name);
        CanAddNew = settled && listed.Count == 0
            && !found.Any(skill => string.Equals(skill.Name, name, StringComparison.OrdinalIgnoreCase))
            && !Rows.Any(row => string.Equals(row.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private void AddRow(SkillRowModel row)
    {
        Rows.Add(row);
        Changed();
        OnPropertyChanged(nameof(IsEmpty));
        Query = string.Empty;
    }

    private void Changed() => IsDirty = true;
}
