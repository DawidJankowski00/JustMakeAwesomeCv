using System.Text.Json;
using Jmac.SharedKernel.Results;

namespace Jmac.SharedKernel.Contracts;

/// <summary>A CV that was saved as generated.</summary>
public sealed record SavedGeneratedCv(Guid Id, string Name, string Language, DateTimeOffset CreatedAt);

/// <summary>
/// Public contract between modules: saves a CV made of chosen profile facts. It always makes a new CV, never a main one,
/// and changes no other. Implemented by the CV module.
/// </summary>
public interface IGeneratedCvs
{
    Task<Result<SavedGeneratedCv>> SaveAsync(string name, JsonElement content, Guid? sourceOfferId, CancellationToken cancellationToken);

    /// <summary>How many generated CVs the current user has made since then, deleted ones included.</summary>
    Task<int> CountSinceAsync(DateTimeOffset since, CancellationToken cancellationToken);
}
