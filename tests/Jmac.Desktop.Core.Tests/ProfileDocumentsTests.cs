using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

/// <summary>"Add from a PDF" in the Proposals inbox.</summary>
public sealed class ProfileDocumentsTests
{
    private static ProfileProposalItem Experience() => new(
        Guid.NewGuid(), ProposalKind.Experience, ProposalStatus.Pending, ProposalMatch.Similar, Guid.NewGuid(), "Developer, Contoso", null,
        "document", "alex.pdf", null, "Platform Engineer, Contoso", "\"Platform Engineer\"", null, null, [], DateTimeOffset.UtcNow, null,
        new ExperienceProposalData("Platform Engineer", "Contoso", "Gdansk", "2019", "2021", "Terraform", [new ExperienceBulletData(null, "Moved 12 services.")]));

    [Fact]
    public async Task A_chosen_pdf_becomes_proposals_and_the_inbox_shows_them_with_their_facts()
    {
        var proposals = new InMemoryProposalsClient();
        var documents = new FakeDocuments(path =>
        {
            proposals.Pending.Add(Experience());
            return new ProposeFromDocumentResult(path, "en", [Experience()], [], 2, 1, [new RefusedEntryData("skill", "Rust", "quote_not_in_text")], ["Quantum Basket Weaving"], []);
        });
        var inbox = new ProposalsInboxViewModel(proposals, documents, new FakeChooser("C:/cv/alex.pdf"));
        var changed = 0;
        inbox.OnProfileChanged = _ => { changed++; return Task.CompletedTask; };

        Assert.True(inbox.CanAddFromPdf);
        await inbox.AddFromPdfCommand.ExecuteAsync(null);

        Assert.Equal(["C:/cv/alex.pdf"], documents.Paths);
        Assert.Equal(Texts.Format("proposals.pdf.done", 1, 0, 3, 1) + " " + Texts.Format("proposals.pdf.unknownSkills", "Quantum Basket Weaving"), inbox.Status);
        var row = Assert.Single(inbox.Pending);
        Assert.Equal($"Gdansk · 2019 – 2021 · Terraform · {Texts.Format("proposals.bulletCount", 1)}", row.Details);
        Assert.False(row.CanEdit);
        Assert.True(row.CanMerge);
        Assert.Equal(1, changed);
        Assert.False(inbox.IsReading);
    }

    [Fact]
    public async Task Nothing_happens_when_no_file_is_chosen_and_each_failure_has_its_own_message()
    {
        var documents = new FakeDocuments(_ => throw new ApiRejectedException("document_no_text", "scan"));
        var cancelled = new ProposalsInboxViewModel(new InMemoryProposalsClient(), documents, new FakeChooser(null));
        await cancelled.AddFromPdfCommand.ExecuteAsync(null);
        Assert.Empty(documents.Paths);
        Assert.Null(cancelled.Status);

        Assert.Equal(Texts.Get("proposals.pdf.document_no_text"), await StatusAfterAsync(new ApiRejectedException("document_no_text", "scan")));
        Assert.Equal(Texts.Get("translate.setup"), await StatusAfterAsync(new ApiRejectedException(ProfileTranslation.NotConfigured, "no AI")));
        Assert.Equal(Texts.Get("fill.local.notSignedIn"), await StatusAfterAsync(new LocalAiException("notSignedIn", "sign in")));
        Assert.Equal(Texts.Get("fill.unavailable"), await StatusAfterAsync(new ApiUnavailableException("busy")));
        Assert.Equal(Texts.Get("proposals.pdf.cannotOpen"), await StatusAfterAsync(new IOException("locked")));
        Assert.Equal(Texts.Get("proposals.pdf.failed"), await StatusAfterAsync(new ApiRejectedException("something_else", "?")));
        Assert.False(new ProposalsInboxViewModel(new InMemoryProposalsClient()).CanAddFromPdf);
    }

    private static async Task<string?> StatusAfterAsync(Exception failure)
    {
        var inbox = new ProposalsInboxViewModel(new InMemoryProposalsClient(), new FakeDocuments(_ => throw failure), new FakeChooser("C:/cv/alex.pdf"));
        await inbox.AddFromPdfCommand.ExecuteAsync(null);
        Assert.False(inbox.IsReading);
        return inbox.Status;
    }

    private sealed class FakeChooser(string? path) : IFileChooser
    {
        public Task<string?> ChoosePdfAsync() => Task.FromResult(path);
    }

    private sealed class FakeDocuments(Func<string, ProposeFromDocumentResult> answer) : IProfileDocuments
    {
        public List<string> Paths { get; } = [];

        public Task<ProposeFromDocumentResult> ProposeFromPdfAsync(string path, CancellationToken cancellationToken)
        {
            Paths.Add(path);
            return Task.FromResult(answer(path));
        }

        public Task<ProposeFromDocumentResult> ProposeFromEntriesAsync(
            string source, string text, IReadOnlyList<DocumentEntryData> entries, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
