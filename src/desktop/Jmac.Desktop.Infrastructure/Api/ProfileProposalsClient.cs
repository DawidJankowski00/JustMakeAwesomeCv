using Jmac.Desktop.Core.Profile;
using Refit;

namespace Jmac.Desktop.Infrastructure.Api;

public sealed record UpdateProposalSettingsDto(bool AutoSaveNew, string? GitHubAccount);

public sealed record ProposeFromGitHubDto(string Account, IReadOnlyList<string>? Repositories, bool UseAi);

public interface IProfileProposalsApi
{
    [Get("/api/v1/profile/proposals")]
    Task<ProposalsInbox> GetInboxAsync(CancellationToken cancellationToken);

    [Get("/api/v1/profile/proposals/settings")]
    Task<ProposalSettingsModel> GetSettingsAsync(CancellationToken cancellationToken);

    [Put("/api/v1/profile/proposals/settings")]
    Task<ProposalSettingsModel> UpdateSettingsAsync([Body] UpdateProposalSettingsDto request, CancellationToken cancellationToken);

    [Post("/api/v1/profile/proposals/from-github")]
    Task<ProposeFromGitHubResult> ProposeFromGitHubAsync([Body] ProposeFromGitHubDto request, CancellationToken cancellationToken);

    [Post("/api/v1/profile/proposals/{id}/approve")]
    Task<ProfileProposalItem> ApproveAsync(Guid id, [Body] ApproveProposalInput? edit, CancellationToken cancellationToken);

    [Post("/api/v1/profile/proposals/{id}/merge")]
    Task<ProfileProposalItem> MergeAsync(Guid id, CancellationToken cancellationToken);

    [Post("/api/v1/profile/proposals/{id}/drop")]
    Task<ProfileProposalItem> DropAsync(Guid id, CancellationToken cancellationToken);

    [Post("/api/v1/profile/proposals/approve-new")]
    Task<ApproveAllNewResult> ApproveAllNewAsync(CancellationToken cancellationToken);
}

internal sealed class ProfileProposalsClient(IProfileProposalsApi api) : IProfileProposalsClient
{
    public Task<ProposalsInbox> GetInboxAsync(CancellationToken cancellationToken = default) =>
        FilesClient.CallAsync(() => api.GetInboxAsync(cancellationToken), cancellationToken);

    public Task<ProposalSettingsModel> GetSettingsAsync(CancellationToken cancellationToken = default) =>
        FilesClient.CallAsync(() => api.GetSettingsAsync(cancellationToken), cancellationToken);

    public Task<ProposalSettingsModel> UpdateSettingsAsync(bool autoSaveNew, string? gitHubAccount = null, CancellationToken cancellationToken = default) =>
        FilesClient.CallAsync(() => api.UpdateSettingsAsync(new UpdateProposalSettingsDto(autoSaveNew, gitHubAccount), cancellationToken), cancellationToken);

    public Task<ProposeFromGitHubResult> ProposeFromGitHubAsync(
        string account,
        IReadOnlyList<string>? repositories = null,
        bool useAi = true,
        CancellationToken cancellationToken = default) =>
        FilesClient.CallAsync(() => api.ProposeFromGitHubAsync(new ProposeFromGitHubDto(account, repositories, useAi), cancellationToken), cancellationToken);

    public Task<ProfileProposalItem> ApproveAsync(
        Guid id,
        ApproveProposalInput? edit = null,
        CancellationToken cancellationToken = default) =>
        FilesClient.CallAsync(() => api.ApproveAsync(id, edit ?? new ApproveProposalInput(), cancellationToken), cancellationToken);

    public Task<ProfileProposalItem> MergeAsync(Guid id, CancellationToken cancellationToken = default) =>
        FilesClient.CallAsync(() => api.MergeAsync(id, cancellationToken), cancellationToken);

    public Task<ProfileProposalItem> DropAsync(Guid id, CancellationToken cancellationToken = default) =>
        FilesClient.CallAsync(() => api.DropAsync(id, cancellationToken), cancellationToken);

    public Task<ApproveAllNewResult> ApproveAllNewAsync(CancellationToken cancellationToken = default) =>
        FilesClient.CallAsync(() => api.ApproveAllNewAsync(cancellationToken), cancellationToken);
}
