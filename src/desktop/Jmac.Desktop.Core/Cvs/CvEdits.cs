using System.Text.Json;

namespace Jmac.Desktop.Core.Cvs;

/// <summary>What an edit does with one place of a CV.</summary>
public enum CvEditOperation
{
    Set = 1,
    ReplaceText = 2,
    Add = 3,
    Remove = 4,
    Move = 5,
}

/// <summary>One change of one place of a CV (e.g. <c>summary</c>, <c>experience[0].description</c>), as the API takes it.</summary>
public sealed record CvEdit(
    CvEditOperation Op, string Place, JsonElement? Value = null, JsonElement? Expected = null, string? Find = null, int? To = null);

/// <summary>A change that was made: what was at the place before and after it (null: nothing).</summary>
public sealed record CvChange(CvEditOperation Op, string Place, JsonElement? Before, JsonElement? After, string? MovedTo);

/// <summary>A place that names technologies the profile does not have.</summary>
public sealed record CvTechnologyWarning(string Place, IReadOnlyList<string> Technologies);

/// <summary>A CV as it is now and the mark of that state (ETag): a change is made only while the CV still has it.</summary>
public sealed record EditableCv(CvDocument Cv, string ETag, bool CanUndo, bool CanRedo);

/// <summary>The CV after the edits, what they changed, and what the user should be warned about.</summary>
public sealed record EditedCv(EditableCv Cv, IReadOnlyList<CvChange> Changes, IReadOnlyList<CvTechnologyWarning> Warnings);

/// <summary>The server refused a change of a CV and saved nothing. The message names places, never what they hold.</summary>
public sealed class CvEditRefusedException(string code, string message, int? edit, Exception? inner = null) : Exception(message, inner)
{
    public string Code { get; } = code;

    /// <summary>The position of the refused edit in the list, from 0; null when it is not about one of them.</summary>
    public int? Edit { get; } = edit;
}

/// <summary>Changes of chosen places of the user's CVs, through the API. Each one is a new version of the CV.</summary>
/// <remarks>Throws <see cref="CvEditRefusedException"/>, or the same exceptions as <see cref="ICvClient"/>.</remarks>
public interface ICvEditClient
{
    Task<EditableCv> GetAsync(Guid cvId, CancellationToken cancellationToken);

    /// <summary>Makes all the edits, or none.</summary>
    Task<EditedCv> EditAsync(EditableCv cv, IReadOnlyList<CvEdit> edits, CancellationToken cancellationToken);

    /// <summary>Takes back the last change.</summary>
    Task<EditableCv> UndoAsync(EditableCv cv, CancellationToken cancellationToken);

    /// <summary>Makes the change taken back last again.</summary>
    Task<EditableCv> RedoAsync(EditableCv cv, CancellationToken cancellationToken);
}
