using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Resources;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>A field of the entry being edited.</summary>
public sealed partial class EntryFieldModel : ObservableObject
{
    public EntryFieldModel(FieldSpec spec, string value)
    {
        ArgumentNullException.ThrowIfNull(spec);
        Spec = spec;
        Text = value;
        Label = Texts.Get(spec.Label) + (spec.Required ? " *" : string.Empty);
        if (spec.Type == FieldType.Level)
        {
            // A level outside the list (from an imported CV) stays selectable.
            List<Choice<string>> levels = [new(string.Empty, "—"), .. ProfileForms.LanguageLevels.Select(level => new Choice<string>(level, ProfileForms.LevelName(level)!))];
            if (value.Length > 0 && !ProfileForms.LanguageLevels.Contains(value))
            {
                levels.Add(new Choice<string>(value, value));
            }

            Levels = levels;
            Level = levels.First(level => level.Value == value);
        }
    }

    public FieldSpec Spec { get; }

    public string Label { get; }

    public bool IsLine => Spec.Type is FieldType.Text or FieldType.Date;

    public bool IsMultiline => Spec.Type == FieldType.Multiline;

    public bool IsLevel => Spec.Type == FieldType.Level;

    public string? Placeholder => Spec.Type == FieldType.Date ? Texts.Get("mySkills.dateHint") : null;

    public IReadOnlyList<Choice<string>> Levels { get; } = [];

    [ObservableProperty]
    public partial string Text { get; set; }

    [ObservableProperty]
    public partial Choice<string>? Level { get; set; }

    [ObservableProperty]
    public partial string? Error { get; set; }

    partial void OnLevelChanged(Choice<string>? value)
    {
        if (value is not null)
        {
            Text = value.Value;
        }
    }

    public bool Validate()
    {
        Error = ProfileForms.FieldError(Spec, Text);
        return Error is null;
    }
}

/// <summary>A bullet or a project element being edited.</summary>
public sealed partial class EntryItemModel : ObservableObject
{
    public EntryItemModel(EntryItem item, bool hasKind)
    {
        ArgumentNullException.ThrowIfNull(item);
        Id = item.Id;
        HasKind = hasKind;
        TextPl = item.TextPl ?? string.Empty;
        TextEn = item.TextEn ?? string.Empty;
        Kind = Kinds.First(kind => kind.Value == item.Kind);
    }

    /// <summary>The ID the row keeps (tailored CVs refer to it); null for a new row.</summary>
    public Guid? Id { get; }

    public bool HasKind { get; }

    public IReadOnlyList<Choice<ElementKind>> Kinds { get; } =
        [.. Enum.GetValues<ElementKind>().Select(kind => new Choice<ElementKind>(kind, Texts.Get($"mySkills.kind.{kind}")))];

    [ObservableProperty]
    public partial string TextPl { get; set; }

    [ObservableProperty]
    public partial string TextEn { get; set; }

    [ObservableProperty]
    public partial Choice<ElementKind>? Kind { get; set; }

    [ObservableProperty]
    public partial string? ErrorPl { get; set; }

    [ObservableProperty]
    public partial string? ErrorEn { get; set; }

    /// <summary>"Bullet 2", also in the names of the row's controls for a screen reader.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LabelPl), nameof(LabelEn), nameof(KindName), nameof(MoveUpName), nameof(MoveDownName), nameof(RemoveName))]
    public partial string Name { get; set; } = string.Empty;

    public string LabelPl => Texts.Format("mySkills.itemPl", Name);

    public string LabelEn => Texts.Format("mySkills.itemEn", Name);

    public string KindName => Texts.Format("mySkills.elementKind", Name);

    public string MoveUpName => Texts.Format("mySkills.moveUp", Name);

    public string MoveDownName => Texts.Format("mySkills.moveDown", Name);

    public string RemoveName => Texts.Format("mySkills.removeNamed", Name);

    public bool IsEmpty => string.IsNullOrWhiteSpace(TextPl) && string.IsNullOrWhiteSpace(TextEn);

    public EntryItem ToItem() => new(Id, Clean(TextPl), Clean(TextEn), Kind?.Value ?? ElementKind.Feature);

    public bool Validate()
    {
        ErrorPl = ProfileForms.ItemError(TextPl);
        ErrorEn = ProfileForms.ItemError(TextEn);
        return ErrorPl is null && ErrorEn is null;
    }

    private static string? Clean(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>The form of one profile entry: a new one or a change of <see cref="Original"/>.</summary>
public sealed partial class EntryEditorViewModel : ObservableObject
{
    private readonly EntryForm _form;
    private readonly ProfileEntry _start;

    /// <param name="kind">What is edited.</param>
    /// <param name="original">The entry as it was read; null for a new one.</param>
    /// <param name="draft">What the form starts with instead (a proposal made from the original).</param>
    /// <param name="notes">Where the draft comes from, for the user to check.</param>
    public EntryEditorViewModel(EntryKind kind, ProfileEntry? original, ProfileEntry? draft = null, IReadOnlyList<string>? notes = null)
    {
        _form = ProfileForms.Form(kind);
        Original = original;
        _start = original ?? new ProfileEntry(kind, null, 0, new Dictionary<string, string>(), IsPublic: false, Items: []);
        var shown = draft ?? _start;
        Notes = notes ?? [];
        Title = original is null ? Texts.Get($"mySkills.new.{kind}") : Texts.Format("mySkills.editTitle", ProfileForms.Heading(original));
        Fields = [.. _form.Fields.Select(field => new EntryFieldModel(field, shown.Field(field.Name) ?? string.Empty))];
        IsPublic = shown.IsPublic;
        foreach (var item in shown.Items)
        {
            Items.Add(new EntryItemModel(item, _form.ItemsHaveKind));
        }

        Number();
    }

    public EntryKind Kind => _form.Kind;

    /// <summary>The version the changes are made from.</summary>
    public ProfileEntry? Original { get; private set; }

    public string Title { get; }

    public IReadOnlyList<string> Notes { get; }

    public bool HasNotes => Notes.Count > 0;

    public IReadOnlyList<EntryFieldModel> Fields { get; }

    public bool HasPublicFlag => _form.HasPublicFlag;

    [ObservableProperty]
    public partial bool IsPublic { get; set; }

    public bool HasItems => _form.HasItems;

    public string ItemsTitle => Texts.Get(_form.ItemsHaveKind ? "mySkills.elements" : "mySkills.bullets");

    public string AddItemText => Texts.Get(_form.ItemsHaveKind ? "mySkills.addElement" : "mySkills.addBullet");

    public ObservableCollection<EntryItemModel> Items { get; } = [];

    /// <summary>Too many rows.</summary>
    [ObservableProperty]
    public partial string? ItemsError { get; set; }

    /// <summary>Whether anything differs from what the form started with.</summary>
    public bool IsChanged => !ToEntry().SameContent(_start);

    [RelayCommand]
    private void AddItem()
    {
        Items.Add(new EntryItemModel(new EntryItem(null, null, null, ElementKind.Feature), _form.ItemsHaveKind));
        Number();
    }

    [RelayCommand]
    private void RemoveItem(EntryItemModel? item)
    {
        if (item is not null && Items.Remove(item))
        {
            Number();
        }
    }

    [RelayCommand]
    private void MoveItemUp(EntryItemModel? item) => Move(item, -1);

    [RelayCommand]
    private void MoveItemDown(EntryItemModel? item) => Move(item, 1);

    /// <summary>The rules of the API, checked before sending; every refused value says why.</summary>
    public bool Validate()
    {
        var valid = true;
        foreach (var field in Fields)
        {
            valid &= field.Validate();
        }

        foreach (var item in Items)
        {
            valid &= item.Validate();
        }

        ItemsError = Items.Count(item => !item.IsEmpty) > _form.MaxItems && HasItems ? Texts.Format("mySkills.error.tooMany", _form.MaxItems) : null;
        return valid && ItemsError is null;
    }

    /// <summary>The entry as the form has it; rows without a text in any language are left out.</summary>
    public ProfileEntry ToEntry()
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);

        // What the form does not show (the dates of a position) is kept.
        foreach (var (name, value) in (Original ?? _start).Fields.Where(field => _form.Fields.All(spec => spec.Name != field.Key)))
        {
            fields[name] = value;
        }

        foreach (var field in Fields.Where(field => !string.IsNullOrWhiteSpace(field.Text)))
        {
            fields[field.Spec.Name] = field.Text.Trim();
        }

        return _start with { Id = Original?.Id, Fields = fields, IsPublic = IsPublic, Items = [.. Items.Where(item => !item.IsEmpty).Select(item => item.ToItem())] };
    }

    /// <summary>
    /// The user keeps their version after a conflict: it is now based on what the server has, or it becomes a new entry when
    /// it was deleted there.
    /// </summary>
    public void Rebase(ProfileEntry? theirs) => Original = theirs;

    private void Move(EntryItemModel? item, int step)
    {
        var from = item is null ? -1 : Items.IndexOf(item);
        var to = from + step;
        if (from >= 0 && to >= 0 && to < Items.Count)
        {
            Items.Move(from, to);
            Number();
        }
    }

    private void Number()
    {
        for (var i = 0; i < Items.Count; i++)
        {
            Items[i].Name = Texts.Format(_form.ItemsHaveKind ? "mySkills.element" : "mySkills.bullet", i + 1);
        }
    }
}
