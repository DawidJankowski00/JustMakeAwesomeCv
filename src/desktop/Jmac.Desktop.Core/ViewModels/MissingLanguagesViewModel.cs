using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Users;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>A text of an entry with one language only, and the AI's proposal for the other one.</summary>
public sealed partial class MissingTextRow : ObservableObject
{
    public MissingTextRow(ProfileEntry entry, string key, string name, string from, string text, TextProposal? proposal)
    {
        Entry = entry;
        Key = key;
        Name = name;
        From = from;
        Source = Texts.Format("translate.source", Texts.Get($"translate.lang.{from}"), text);
        Proposal = proposal?.Text ?? string.Empty;
        HasProposal = proposal?.Text is not null;
        if (!HasProposal)
        {
            Reason = proposal is null ? Texts.Get("translate.none") : ProfileTranslation.Reason(proposal);
        }

        IsChosen = HasProposal;
        ProposalName = Texts.Format("translate.proposal", Texts.Get($"translate.lang.{(from == "pl" ? "en" : "pl")}"), name);
        UseName = Texts.Format("translate.use", name);
    }

    public ProfileEntry Entry { get; }

    /// <summary>Where the text is in the entry: <c>f:&lt;field&gt;</c> or <c>i:&lt;row ID&gt;:pl|en</c> (the language it has).</summary>
    public string Key { get; }

    /// <summary>"Developer — Acme — Bullet 2".</summary>
    public string Name { get; }

    public string From { get; }

    public string Source { get; }

    public bool HasProposal { get; }

    public string? Reason { get; }

    public string ProposalName { get; }

    public string UseName { get; }

    [ObservableProperty]
    public partial string Proposal { get; set; }

    [ObservableProperty]
    public partial bool IsChosen { get; set; }
}

/// <summary>
/// The texts of positions and projects in one language only: the AI proposes the other language for all of them at once, the
/// user checks, edits or leaves out each proposal, and only the chosen ones are saved, into fields that are still empty.
/// </summary>
public sealed partial class MissingLanguagesViewModel(ProfileEditor editor, IProfileTranslator translator) : ObservableObject
{
    private static readonly EntryKind[] Kinds = [EntryKind.Experiences, EntryKind.Projects];

    /// <summary>Raised after saving, so the page reads the library again.</summary>
    public event EventHandler? Saved;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IntroText), nameof(CanStart), nameof(IsVisible))]
    public partial int MissingCount { get; set; }

    public string IntroText => Texts.Format("translate.intro", MissingCount);

    public ObservableCollection<MissingTextRow> Rows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStart), nameof(IsVisible))]
    public partial bool IsReviewing { get; set; }

    /// <summary>The panel shows: something to fill in, a list to review or what happened.</summary>
    public bool IsVisible => MissingCount > 0 || IsReviewing || Status is not null;

    public bool CanStart => MissingCount > 0 && !IsReviewing;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(SaveCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVisible))]
    public partial string? Status { get; set; }

    private bool IsIdle => !IsBusy;

    /// <summary>Counts what is missing in the library as the page shows it.</summary>
    public void Show(EditableProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        MissingCount = Gaps(profile).Count;
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task StartAsync()
    {
        IsBusy = true;
        Status = Texts.Get("translate.asking");
        try
        {
            var missing = Gaps(await editor.GetAsync(CancellationToken.None));
            var proposals = (await translator.TranslateAsync([.. missing.Select(m => m.Text)], CancellationToken.None))
                .ToDictionary(p => p.Key, StringComparer.Ordinal);
            Rows.Clear();
            foreach (var m in missing)
            {
                Rows.Add(new MissingTextRow(m.Entry, m.Place, m.Name, m.Text.From, m.Text.Text, proposals.GetValueOrDefault(m.Text.Key)));
            }

            IsReviewing = Rows.Count > 0;
            Status = Texts.Format("translate.done", Rows.Count(row => row.HasProposal), Rows.Count);
        }
        catch (Exception failure) when (failure is ApiUnavailableException or ApiRejectedException or SessionExpiredException or LocalAiException)
        {
            Status = ProfileTranslation.Failure(failure);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Saves the chosen proposals entry by entry. Each entry is read again first and only its still empty texts are filled; one
    /// changed since (another device, the web app) is left as it is.
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task SaveAsync()
    {
        var chosen = Rows.Where(row => row.IsChosen && row.HasProposal && !string.IsNullOrWhiteSpace(row.Proposal)).ToList();
        IsBusy = true;
        try
        {
            var current = await editor.GetAsync(CancellationToken.None);
            var (saved, skipped) = (0, 0);
            foreach (var group in chosen.GroupBy(row => (row.Entry.Kind, row.Entry.Id)))
            {
                var theirs = current.Of(group.Key.Kind).FirstOrDefault(entry => entry.Id == group.Key.Id);
                if (theirs is null)
                {
                    skipped++;
                    continue;
                }

                var updated = group.Aggregate(theirs, (entry, row) => Apply(entry, row.Key, row.Proposal.Trim()));
                if (updated.SameContent(theirs))
                {
                    continue;
                }

                var outcome = await editor.SaveAsync(updated, theirs, CancellationToken.None);
                (saved, skipped) = outcome.IsConflict ? (saved, skipped + 1) : (saved + 1, skipped);
            }

            Rows.Clear();
            IsReviewing = false;
            Status = skipped > 0 ? Texts.Format("translate.skipped", saved, skipped) : Texts.Format("translate.saved", saved);
            Saved?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception failure) when (failure is ApiUnavailableException or ApiRejectedException or SessionExpiredException)
        {
            Status = failure is SessionExpiredException ? Texts.Get("error.sessionExpired") : Texts.Get("mySkills.unavailable");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        Rows.Clear();
        IsReviewing = false;
        Status = null;
    }

    /// <summary>The entry with the proposal in the text it is for, unless that text has been written meanwhile.</summary>
    internal static ProfileEntry Apply(ProfileEntry entry, string place, string text)
    {
        var parts = place.Split(':');
        if (parts[0] == "f")
        {
            var target = parts[1] == "descriptionPl" ? "descriptionEn" : "descriptionPl";
            if (entry.Field(target) is not null)
            {
                return entry;
            }

            return entry with { Fields = new Dictionary<string, string>(entry.Fields, StringComparer.Ordinal) { [target] = text } };
        }

        var rowId = Guid.Parse(parts[1]);
        var toEnglish = parts[2] == "pl";
        return entry with { Items = [.. entry.Items.Select(item => item.Id == rowId ? Filled(item, toEnglish, text) : item)] };
    }

    private static EntryItem Filled(EntryItem item, bool toEnglish, string text)
    {
        if (toEnglish)
        {
            return item.TextEn is null ? item with { TextEn = text } : item;
        }

        return item.TextPl is null ? item with { TextPl = text } : item;
    }

    private sealed record Gap(ProfileEntry Entry, string Place, string Name, TextToTranslate Text);

    private static List<Gap> Gaps(EditableProfile profile)
    {
        var missing = new List<Gap>();
        foreach (var entry in Kinds.SelectMany(profile.Of).Where(entry => entry.Id is not null))
        {
            var heading = ProfileForms.Heading(entry);
            void Add(string place, string name, string from, string text) =>
                missing.Add(new Gap(entry, place, $"{heading} — {name}", new TextToTranslate($"{entry.Id}|{place}", from, text)));

            var (pl, en) = (entry.Field("descriptionPl"), entry.Field("descriptionEn"));
            if (pl is not null && en is null)
            {
                Add("f:descriptionPl", Texts.Get("mySkills.field.descriptionPl"), "pl", pl);
            }
            else if (en is not null && pl is null)
            {
                Add("f:descriptionEn", Texts.Get("mySkills.field.descriptionEn"), "en", en);
            }

            var rowName = entry.Kind == EntryKind.Projects ? "mySkills.element" : "mySkills.bullet";
            for (var i = 0; i < entry.Items.Count; i++)
            {
                var item = entry.Items[i];
                if (item.Id is not { } id)
                {
                    continue;
                }

                if (item.TextPl is not null && item.TextEn is null)
                {
                    Add($"i:{id}:pl", Texts.Format(rowName, i + 1), "pl", item.TextPl);
                }
                else if (item.TextEn is not null && item.TextPl is null)
                {
                    Add($"i:{id}:en", Texts.Format(rowName, i + 1), "en", item.TextEn);
                }
            }
        }

        return missing;
    }
}
