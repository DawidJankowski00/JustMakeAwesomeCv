namespace Jmac.SharedKernel.Contracts;

/// <summary>
/// Public contract between modules: the folder names a new offer starts with. Implemented by the users
/// module (settings), consumed by the offers module. Modules never reference each other directly.
/// </summary>
public interface IFolderTemplateProvider
{
    Task<IReadOnlyList<string>> GetFolderTemplateAsync(CancellationToken cancellationToken);
}
