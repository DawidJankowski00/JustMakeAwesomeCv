using Jmac.SharedKernel.Results;

namespace Jmac.Modules.Cv.Features;

/// <summary>Prints CV content (CVMaker JSON) to PDF.</summary>
public interface IPdfRenderer
{
    Task<Result<byte[]>> RenderAsync(string content, CancellationToken cancellationToken);
}
