using Jmac.SharedKernel.Results;

namespace Jmac.SharedKernel.Contracts;

/// <summary>A saved version of one of the current user's CVs.</summary>
public sealed record CvVersionInfo(Guid VersionId, Guid CvId, string Name, int VersionNo, string Language);

/// <summary>Public contract between modules: the current user's CV versions and their PDFs. Implemented by the CV module.</summary>
public interface ICvVersions
{
    /// <summary>The version with <paramref name="versionNo"/> (the current one when null), or null.</summary>
    Task<CvVersionInfo?> FindAsync(Guid cvId, int? versionNo, CancellationToken cancellationToken);

    /// <summary>The versions among <paramref name="versionIds"/> that still exist (those of deleted CVs do not).</summary>
    Task<IReadOnlyList<CvVersionInfo>> FindAllAsync(IReadOnlyCollection<Guid> versionIds, CancellationToken cancellationToken);

    /// <summary>The PDF of a version (printed once, then kept), or why it cannot be made; null when the version no longer exists.</summary>
    Task<Result<byte[]>?> GetPdfAsync(Guid versionId, CancellationToken cancellationToken);
}
