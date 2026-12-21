using Jmac.Modules.Cv.Domain;
using Jmac.Modules.Cv.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Cv.Features;

/// <summary>Whether the last change of a CV can be undone, and whether an undone one can be made again.</summary>
internal sealed record CvSteps(bool CanUndo, bool CanRedo)
{
    /// <summary>A CV with its first version only.</summary>
    public static readonly CvSteps None = new(false, false);
}

/// <summary>
/// The steps back and forward through the versions of a CV. A version made by an undo or a redo stands for an earlier one
/// (<see cref="CvDocumentVersion.StandsForVersionNo"/>); every other version is a change of the version before it, so the
/// numbers alone tell where each change began, also in a history written before there was an undo.
/// </summary>
internal static class CvHistory
{
    public static async Task<CvSteps> StepsAsync(CvDbContext db, CvDocumentVersion current, CancellationToken cancellationToken) =>
        new(current.Position > 1, await RedoTargetAsync(db, current, cancellationToken) is not null);

    /// <summary>The version whose content comes back when the last change is undone; none before the first version.</summary>
    public static async Task<CvDocumentVersion?> UndoTargetAsync(CvDbContext db, CvDocumentVersion current, CancellationToken cancellationToken)
    {
        if (current.Position <= 1)
        {
            return null;
        }

        var before = await VersionAsync(db, current.CvDocumentId, current.Position - 1, cancellationToken);
        return before.Position == before.VersionNo ? before : await VersionAsync(db, current.CvDocumentId, before.Position, cancellationToken);
    }

    /// <summary>
    /// The undone change that follows the current position; none after a new change. When a position was changed more than
    /// once (undo, then something else), the last change counts: the earlier ones ended with it.
    /// </summary>
    public static Task<CvDocumentVersion?> RedoTargetAsync(CvDbContext db, CvDocumentVersion current, CancellationToken cancellationToken)
    {
        if (current.StandsForVersionNo is not { } position)
        {
            return Task.FromResult<CvDocumentVersion?>(null);
        }

        var versions = db.Versions.AsNoTracking().Where(v => v.CvDocumentId == current.CvDocumentId);
        return versions
            .Where(change => change.StandsForVersionNo == null
                && versions.Any(before => before.VersionNo == change.VersionNo - 1 && (before.StandsForVersionNo ?? before.VersionNo) == position))
            .OrderByDescending(change => change.VersionNo)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static Task<CvDocumentVersion> VersionAsync(CvDbContext db, Guid documentId, int versionNo, CancellationToken cancellationToken) =>
        db.Versions.AsNoTracking().FirstAsync(v => v.CvDocumentId == documentId && v.VersionNo == versionNo, cancellationToken);
}
