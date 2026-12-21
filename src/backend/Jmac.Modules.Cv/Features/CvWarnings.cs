using Jmac.Modules.Cv.Domain;
using Jmac.SharedKernel.Contracts;

namespace Jmac.Modules.Cv.Features;

/// <summary>A place of the CV that names technologies the profile does not have, and that the CV did not name before the change.</summary>
public sealed record CvTechnologyWarning(string Place, IReadOnlyList<string> Technologies);

/// <summary>The warnings of a change: it is saved anyway, because the words are the user's own.</summary>
internal sealed class CvWarnings(IProfileTechnologies technologies)
{
    public async Task<IReadOnlyList<CvTechnologyWarning>> OfChangeAsync(string beforeJson, string afterJson, CancellationToken cancellationToken)
    {
        var after = CvTexts.Read(afterJson);
        var found = await technologies.FindAddedOutsideProfileAsync(
            [.. CvTexts.Read(beforeJson).Select(t => t.Text)], [.. after.Select(t => t.Text)], cancellationToken);
        return [.. after.Zip(found, (text, names) => new CvTechnologyWarning(text.Place, names)).Where(w => w.Technologies.Count > 0)];
    }
}
