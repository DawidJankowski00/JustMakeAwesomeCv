using System.Text.Json;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Users;
using Jmac.Mcp.Tools;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;

namespace Jmac.Mcp.IntegrationTests;

/// <summary>The account's profile and CVs failing in every way the API client reports.</summary>
internal sealed class FailingAccount : IProfileClient, ICvClient
{
    public Exception Failure { get; set; } = new ApiUnavailableException("Offline.");

    public Task<ProfileLibrary> GetProfileAsync(CancellationToken cancellationToken) => Task.FromException<ProfileLibrary>(Failure);

    public Task<IReadOnlyList<CvSummary>> GetCvsAsync(CancellationToken cancellationToken) => Task.FromException<IReadOnlyList<CvSummary>>(Failure);

    public Task<CvDocument> GetCvAsync(Guid cvId, CancellationToken cancellationToken) => Task.FromException<CvDocument>(Failure);

    public Task<IReadOnlyList<CvVersion>> GetVersionsAsync(Guid cvId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task SetMainAsync(string language, Guid cvId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task DownloadPdfAsync(Guid cvId, int versionNo, string target, CancellationToken cancellationToken) => throw new NotSupportedException();
}

/// <summary>The account tools' answers when the account cannot be read, and what a CV shares.</summary>
public sealed class AccountToolTests : IAsyncLifetime
{
    private readonly FailingAccount _account = new();
    private McpTestData _data = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private AccountTools Tools => _data.Services.GetRequiredService<AccountTools>();

    public async ValueTask InitializeAsync() =>
        _data = await McpTestData.CreateAsync(
            null,
            services =>
            {
                services.AddSingleton<IAuthService>(new SharedSignIn("token"));
                services.AddSingleton<IProfileClient>(_account);
                services.AddSingleton<ICvClient>(_account);
            },
            Ct);

    public async ValueTask DisposeAsync() => await _data.DisposeAsync();

    [Fact]
    public async Task Every_failure_of_the_account_is_an_answer_the_model_can_read()
    {
        _account.Failure = new ApiUnavailableException("Offline.");
        Assert.Contains("could not be reached", (await Assert.ThrowsAsync<McpException>(() => Tools.GetProfileAsync(cancellationToken: Ct))).Message, StringComparison.Ordinal);

        _account.Failure = new SessionExpiredException("Expired.");
        Assert.Contains("sign in there again", (await Assert.ThrowsAsync<McpException>(() => Tools.ListCvsAsync(Ct))).Message, StringComparison.Ordinal);

        _account.Failure = new ApiRejectedException("forbidden", "The API refused the request (403).");
        var refused = await Assert.ThrowsAsync<McpException>(() => Tools.GetProfileAsync(cancellationToken: Ct));
        Assert.Contains("refused the request (forbidden)", refused.Message, StringComparison.Ordinal);

        // Only a CV that does not exist is "no CV with this id"; any other refusal says what it was.
        _account.Failure = new ApiRejectedException("cv_not_found", "The API refused the request (404).");
        Assert.Contains("No CV has this id", (await Assert.ThrowsAsync<McpException>(() => Tools.GetCvAsync(Guid.CreateVersion7(), Ct))).Message, StringComparison.Ordinal);
        _account.Failure = new ApiRejectedException("forbidden", "The API refused the request (403).");
        Assert.DoesNotContain("No CV", (await Assert.ThrowsAsync<McpException>(() => Tools.GetCvAsync(Guid.CreateVersion7(), Ct))).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"personal":"Ada, ada@example.com"}""", """{"personal":{}}""")]
    [InlineData("""{"personal":["ada@example.com"]}""", """{"personal":{}}""")]
    [InlineData("""{"personal":null}""", """{"personal":{}}""")]
    [InlineData(
        """{"personal":{"fullName":"Ada","email":"ada@example.com"},"Personal":{"phone":"+48 600 000 000"},"PERSONAL":"ada@example.com"}""",
        """{"personal":{"fullName":"Ada"}}""")]
    [InlineData(
        """{"extra":{"disability":true,"disabilityDegree":"moderate","other":"Driving licence B"},"summary":"Developer."}""",
        """{"extra":{"other":"Driving licence B"},"summary":"Developer."}""")]
    [InlineData("""{"summary":"No personal section."}""", """{"summary":"No personal section."}""")]
    public void A_cv_shares_only_the_name_and_the_headline_and_never_health_data(string content, string shared)
    {
        var cleaned = AccountTools.WithoutContactData(JsonDocument.Parse(content).RootElement);

        Assert.Equal(shared, cleaned.GetRawText());
    }
}
