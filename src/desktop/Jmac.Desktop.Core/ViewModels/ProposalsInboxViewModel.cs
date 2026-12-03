using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Core.Resources;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>One proposal row displayed in the Proposals inbox.</summary>
public sealed record ProposalRow(
    ProfileProposalItem Item,
    string KindLabel,
    string MatchBadge,
    string? Details,
    string? WarningsSummary)
{
    public Guid Id => Item.Id;

    public string Title => Item.Title;

    public string SourceLabel => Item.SourceLabel;

    public string Evidence => Item.Evidence;

    public bool IsNew => Item.Match == ProposalMatch.New;

    public bool CanMerge => Item.Match != ProposalMatch.New && Item.MatchedEntryId is not null;

    /// <summary>Only skills and projects have an edit form; other entries are approved as read (and edited in their section).</summary>
    public bool CanEdit => Item.Kind is ProposalKind.Skill or ProposalKind.Project;

    public string AccessibleName => $"{KindLabel}: {Title}. {MatchBadge}. {Evidence}";

    public static ProposalRow From(ProfileProposalItem item)
    {
        var kind = Texts.Get($"proposals.kind.{item.Kind}");
        var badge = item.Match switch
        {
            ProposalMatch.Duplicate => Texts.Get("proposals.match.Duplicate"),
            ProposalMatch.Similar => Texts.Format("proposals.match.Similar", item.MatchedEntryName ?? string.Empty),
            _ => Texts.Get("proposals.match.New"),
        };

        string? details = null;
        if (item.Project is { } project)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(project.DescriptionEn ?? project.DescriptionPl))
            {
                parts.Add((project.DescriptionEn ?? project.DescriptionPl)!);
            }

            if (!string.IsNullOrWhiteSpace(project.Tech))
            {
                parts.Add(project.Tech);
            }

            if (project.Elements.Count > 0)
            {
                parts.Add(Texts.Format("mySkills.elementCount", project.Elements.Count));
            }

            details = parts.Count > 0 ? string.Join(" · ", parts) : null;
        }
        else if (item.Skill is { Note: { Length: > 0 } note })
        {
            details = note;
        }
        else
        {
            details = DocumentDetails(item);
        }

        var warnings = item.Warnings.Count > 0
            ? string.Join(", ", item.Warnings.Select(w => w.Value))
            : null;

        return new ProposalRow(item, kind, badge, details, warnings);
    }

    /// <summary>The facts of a position, school, certificate or language, in one line.</summary>
    private static string? DocumentDetails(ProfileProposalItem item)
    {
        string?[] parts = item switch
        {
            { Experience: { } e } => [e.Location, Period(e.Start, e.End), e.Tech, e.Bullets.Count > 0 ? Texts.Format("proposals.bulletCount", e.Bullets.Count) : null],
            { Education: { } e } => [Period(e.Start, e.End), e.Location, e.Description],
            { Certification: { } c } => [c.Issuer, c.Date],
            { Language: { } l } => [l.Level],
            _ => [],
        };
        var shown = parts.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        return shown.Count > 0 ? string.Join(" · ", shown) : null;
    }

    private static string? Period(string? start, string? end) =>
        start is null && end is null ? null : $"{start} – {end}".Trim(' ', '–');
}

/// <summary>Inline edit form for approving a proposal with user adjustments.</summary>
public sealed partial class ProposalEditorModel : ObservableObject
{
    private readonly ProfileProposalItem _item;

    public ProposalEditorModel(ProfileProposalItem item)
    {
        _item = item;
        Title = Texts.Format("proposals.editTitle", item.Title);
        IsProject = item.Kind == ProposalKind.Project;
        IsSkill = item.Kind == ProposalKind.Skill;

        if (item.Project is { } p)
        {
            Name = p.Name;
            Link = p.Link ?? string.Empty;
            Tech = p.Tech ?? string.Empty;
            DescriptionEn = p.DescriptionEn ?? string.Empty;
            DescriptionPl = p.DescriptionPl ?? string.Empty;
        }
        else if (item.Skill is { } s)
        {
            Name = s.Name;
            Note = s.Note ?? string.Empty;
        }
        else
        {
            Name = item.Title;
        }
    }

    public Guid Id => _item.Id;

    public string Title { get; }

    public bool IsProject { get; }

    public bool IsSkill { get; }

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial string Note { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Link { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Tech { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DescriptionEn { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DescriptionPl { get; set; } = string.Empty;

    public ApproveProposalInput ToInput()
    {
        if (IsProject && _item.Project is { } p)
        {
            return new ApproveProposalInput(
                Project: p with
                {
                    Name = Name.Trim(),
                    Link = string.IsNullOrWhiteSpace(Link) ? null : Link.Trim(),
                    Tech = string.IsNullOrWhiteSpace(Tech) ? null : Tech.Trim(),
                    DescriptionEn = string.IsNullOrWhiteSpace(DescriptionEn) ? null : DescriptionEn.Trim(),
                    DescriptionPl = string.IsNullOrWhiteSpace(DescriptionPl) ? null : DescriptionPl.Trim(),
                });
        }

        if (IsSkill && _item.Skill is { } s)
        {
            return new ApproveProposalInput(
                Skill: s with
                {
                    Name = Name.Trim(),
                    Note = string.IsNullOrWhiteSpace(Note) ? null : Note.Trim(),
                });
        }

        return new ApproveProposalInput();
    }
}

/// <summary>Proposals inbox inside My skills: pending items to approve/edit/merge/drop and recent auto-saved entries.</summary>
public sealed partial class ProposalsInboxViewModel(IProfileProposalsClient client, IProfileDocuments? documents = null, IFileChooser? files = null)
    : ObservableObject
{
    /// <summary>"Add from a PDF" needs the documents client and a file dialog (both absent in some tests).</summary>
    public bool CanAddFromPdf => documents is not null && files is not null;

    [ObservableProperty]
    public partial bool IsReading { get; set; }

    public ObservableCollection<ProposalRow> Pending { get; } = [];

    public ObservableCollection<ProposalRow> AutoSaved { get; } = [];

    [ObservableProperty]
    public partial int PendingCount { get; set; }

    [ObservableProperty]
    public partial bool HasPending { get; set; }

    [ObservableProperty]
    public partial bool HasNoPending { get; set; } = true;

    [ObservableProperty]
    public partial bool HasAutoSaved { get; set; }

    [ObservableProperty]
    public partial bool CanApproveAllNew { get; set; }

    [ObservableProperty]
    public partial ProposalEditorModel? Editing { get; set; }

    [ObservableProperty]
    public partial string? Status { get; set; }

    /// <summary>Called after a proposal changes the profile library so the parent view can refresh sections.</summary>
    public Func<CancellationToken, Task>? OnProfileChanged { get; set; }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        var inbox = await client.GetInboxAsync(cancellationToken);
        Pending.Clear();
        foreach (var item in inbox.Pending)
        {
            Pending.Add(ProposalRow.From(item));
        }

        AutoSaved.Clear();
        foreach (var item in inbox.AutoSaved)
        {
            AutoSaved.Add(ProposalRow.From(item));
        }

        UpdateFlags();
    }

    [RelayCommand]
    private async Task ApproveAsync(ProposalRow? row, CancellationToken cancellationToken)
    {
        if (row is null)
        {
            return;
        }

        await client.ApproveAsync(row.Id, null, cancellationToken);
        Status = Texts.Format("proposals.approved", row.Title);
        await RefreshAfterChangeAsync(cancellationToken);
    }

    [RelayCommand]
    private void Edit(ProposalRow? row)
    {
        if (row is null)
        {
            return;
        }

        Editing = new ProposalEditorModel(row.Item);
    }

    [RelayCommand]
    private async Task SaveEditAndApproveAsync(CancellationToken cancellationToken)
    {
        if (Editing is null || string.IsNullOrWhiteSpace(Editing.Name))
        {
            return;
        }

        var title = Editing.Name.Trim();
        await client.ApproveAsync(Editing.Id, Editing.ToInput(), cancellationToken);
        Editing = null;
        Status = Texts.Format("proposals.approved", title);
        await RefreshAfterChangeAsync(cancellationToken);
    }

    [RelayCommand]
    private void CancelEdit() => Editing = null;

    /// <summary>The user chooses a CV or LinkedIn PDF; its entries arrive as proposals (or are saved, if the user chose so).</summary>
    [RelayCommand]
    private async Task AddFromPdfAsync(CancellationToken cancellationToken)
    {
        if (documents is null || files is null || IsReading || await files.ChoosePdfAsync() is not { } path)
        {
            return;
        }

        IsReading = true;
        Status = Texts.Get("proposals.pdf.reading");
        try
        {
            var result = await documents.ProposeFromPdfAsync(path, cancellationToken);
            Status = Texts.Format("proposals.pdf.done", result.Created.Count, result.AutoSaved.Count, result.SkippedIdentical + result.SkippedPending, result.Refused.Count);
            if (result.UnknownSkills.Count > 0)
            {
                Status += " " + Texts.Format("proposals.pdf.unknownSkills", string.Join(", ", result.UnknownSkills));
            }

            await RefreshAfterChangeAsync(cancellationToken);
        }
        catch (Exception failure) when (failure is ApiRejectedException or ApiUnavailableException or SessionExpiredException or Ai.LocalAiException or IOException or UnauthorizedAccessException)
        {
            Status = ProfileDocuments.Failure(failure);
        }
        finally
        {
            IsReading = false;
        }
    }

    [RelayCommand]
    private async Task MergeAsync(ProposalRow? row, CancellationToken cancellationToken)
    {
        if (row is null || !row.CanMerge)
        {
            return;
        }

        await client.MergeAsync(row.Id, cancellationToken);
        Status = Texts.Format("proposals.merged", row.Title);
        await RefreshAfterChangeAsync(cancellationToken);
    }

    [RelayCommand]
    private async Task DropAsync(ProposalRow? row, CancellationToken cancellationToken)
    {
        if (row is null)
        {
            return;
        }

        await client.DropAsync(row.Id, cancellationToken);
        Status = Texts.Format("proposals.dropped", row.Title);
        await LoadAsync(cancellationToken);
    }

    [RelayCommand]
    private async Task ApproveAllNewAsync(CancellationToken cancellationToken)
    {
        var result = await client.ApproveAllNewAsync(cancellationToken);
        Status = Texts.Format("proposals.approvedAllNew", result.Approved);
        await RefreshAfterChangeAsync(cancellationToken);
    }

    private async Task RefreshAfterChangeAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        if (OnProfileChanged is not null)
        {
            await OnProfileChanged(cancellationToken);
        }
    }

    private void UpdateFlags()
    {
        PendingCount = Pending.Count;
        HasPending = Pending.Count > 0;
        HasNoPending = Pending.Count == 0;
        HasAutoSaved = AutoSaved.Count > 0;
        CanApproveAllNew = Pending.Any(p => p.IsNew);
    }
}
