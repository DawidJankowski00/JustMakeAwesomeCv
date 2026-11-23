using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Offers;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;

namespace Jmac.Mcp.IntegrationTests;

public sealed class FileToolTests : IAsyncLifetime
{
    private McpTestData _data = null!;
    private OfferSummary _offer = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _data = await McpTestData.CreateAsync(Ct);
        _offer = await _data.AddOfferAsync(".NET Developer", "Contoso", StageId.RecruitmentTask, cancellationToken: Ct);
    }

    public async ValueTask DisposeAsync() => await _data.DisposeAsync();

    [Fact]
    public async Task Lists_the_offers_folders_and_files_but_not_the_folders_kept_only_on_this_computer()
    {
        var cv = await _data.AddFolderAsync(_offer.Id, "CV", FolderKind.Cv, cancellationToken: Ct);
        var tasks = await _data.AddFolderAsync(_offer.Id, "Recruitment tasks", FolderKind.RecruitmentTask, cancellationToken: Ct);
        var personal = await _data.AddFolderAsync(_offer.Id, "Personal", localOnly: true, cancellationToken: Ct);
        await File.WriteAllTextAsync(Path.Combine(tasks, "task.md"), "# Task", Ct);
        await File.WriteAllBytesAsync(Path.Combine(cv, "photo.png"), [1, 2, 3], Ct);
        await File.WriteAllTextAsync(Path.Combine(personal, "salary.txt"), "secret", Ct);

        var files = await _data.Files.ListOfferFilesAsync(_offer.Id, Ct);

        Assert.Equal(["CV", "Recruitment tasks"], files.Folders.Select(f => f.Name));
        Assert.Equal(1, files.HiddenFolders);
        var task = Assert.Single(files.Folders[1].Files);
        Assert.Equal("task.md", task.Name);
        Assert.Equal("RecruitmentTask", files.Folders[1].Kind);
        Assert.Equal(6, task.SizeBytes);
        Assert.True(task.Readable);
        Assert.Matches("^[0-9a-f]{32}$", task.Id);
        Assert.False(Assert.Single(files.Folders[0].Files).Readable);
        await Assert.ThrowsAsync<McpException>(() => _data.Files.ListOfferFilesAsync(Guid.CreateVersion7(), Ct));
    }

    [Fact]
    public async Task Reads_text_markdown_pdf_and_docx_files()
    {
        var tasks = await _data.AddFolderAsync(_offer.Id, "Recruitment tasks", FolderKind.RecruitmentTask, cancellationToken: Ct);
        await File.WriteAllTextAsync(Path.Combine(tasks, "task.md"), "# Zadanie\nNapisz API w C# — łączność.", Ct);
        McpTestData.WritePdf(Path.Combine(tasks, "brief.pdf"), "Build a REST API", "Deadline Friday");
        McpTestData.WriteDocx(Path.Combine(tasks, "letter.docx"), "Szanowni Państwo,", "dziękujemy za zgłoszenie.");

        Assert.Equal("# Zadanie\nNapisz API w C# — łączność.", (await ReadAsync("task.md")).UntrustedContent);
        var pdf = await ReadAsync("brief.pdf");
        Assert.Contains("Build a REST API", pdf.UntrustedContent, StringComparison.Ordinal);
        Assert.Contains("Deadline Friday", pdf.UntrustedContent, StringComparison.Ordinal);
        Assert.Equal("Szanowni Państwo,\ndziękujemy za zgłoszenie.", (await ReadAsync("letter.docx")).UntrustedContent);
        Assert.Equal("Recruitment tasks", pdf.Folder);
    }

    [Fact]
    public async Task A_part_never_splits_an_emoji()
    {
        var notes = await _data.AddFolderAsync(_offer.Id, "Notes", FolderKind.Notes, cancellationToken: Ct);
        // "ab" + rocket (two UTF-16 units) + "cd": a part of 3 would end inside the rocket.
        await File.WriteAllTextAsync(Path.Combine(notes, "mail.txt"), "ab\U0001F680cd", Ct);
        var id = (await IdAsync("mail.txt"))!;

        var first = await _data.Files.ReadOfferFileAsync(_offer.Id, id, maxChars: 3, cancellationToken: Ct);
        var second = await _data.Files.ReadOfferFileAsync(_offer.Id, id, offset: first.NextOffset!.Value, maxChars: 3, cancellationToken: Ct);
        var inside = await _data.Files.ReadOfferFileAsync(_offer.Id, id, offset: 3, maxChars: 3, cancellationToken: Ct);

        Assert.Equal("ab", first.UntrustedContent);
        Assert.Equal("\U0001F680c", second.UntrustedContent);
        Assert.Equal(2, inside.Offset);
        Assert.Equal("\U0001F680c", inside.UntrustedContent);
    }

    [Fact]
    public async Task Reads_an_older_polish_text_file_in_windows_1250()
    {
        var notes = await _data.AddFolderAsync(_offer.Id, "Correspondence", FolderKind.Correspondence, cancellationToken: Ct);
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        await File.WriteAllBytesAsync(Path.Combine(notes, "mail.eml"), System.Text.Encoding.GetEncoding(1250).GetBytes("Dzień dobry, zapraszamy na rozmowę — Łódź."), Ct);

        Assert.Equal("Dzień dobry, zapraszamy na rozmowę — Łódź.", (await ReadAsync("mail.eml")).UntrustedContent);
    }

    [Fact]
    public async Task Refuses_a_docx_that_unpacks_to_far_too_much_and_text_beyond_the_limit()
    {
        var other = await _data.AddFolderAsync(_offer.Id, "Other", FolderKind.Other, cancellationToken: Ct);
        WriteDocxBomb(Path.Combine(other, "bomb.docx"));
        await File.WriteAllTextAsync(Path.Combine(other, "huge.txt"), new string('x', Jmac.Mcp.Tools.TextExtractor.MaxTextChars + 1), Ct);

        Assert.Contains("far too large inside", (await Assert.ThrowsAsync<McpException>(() => ReadAsync("bomb.docx"))).Message, StringComparison.Ordinal);
        Assert.Contains("more than 5000000 characters", (await Assert.ThrowsAsync<McpException>(() => ReadAsync("huge.txt"))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_working_folder_at_a_drives_root_works_and_a_folder_with_a_longer_name_is_outside()
    {
        var file = Path.Combine(_data.WorkingFolder, "a.txt");
        File.WriteAllText(file, "a");
        var sibling = Directory.CreateDirectory(_data.WorkingFolder + "2").FullName;
        var outside = Path.Combine(sibling, "b.txt");
        File.WriteAllText(outside, "b");

        Assert.Equal(file, Jmac.Mcp.Tools.SafePaths.Check(file, Path.GetPathRoot(file)!));
        Assert.Equal(file, Jmac.Mcp.Tools.SafePaths.Check(file, _data.WorkingFolder + Path.DirectorySeparatorChar));
        Assert.Throws<McpException>(() => Jmac.Mcp.Tools.SafePaths.Check(outside, _data.WorkingFolder));
    }

    [Fact]
    public async Task Reads_a_long_file_a_part_at_a_time()
    {
        var notes = await _data.AddFolderAsync(_offer.Id, "Notes", FolderKind.Notes, cancellationToken: Ct);
        await File.WriteAllTextAsync(Path.Combine(notes, "long.txt"), new string('a', 30) + new string('b', 30), Ct);
        var id = (await IdAsync("long.txt"))!;

        var first = await _data.Files.ReadOfferFileAsync(_offer.Id, id, maxChars: 40, cancellationToken: Ct);
        var second = await _data.Files.ReadOfferFileAsync(_offer.Id, id, offset: first.NextOffset!.Value, maxChars: 40, cancellationToken: Ct);
        var beyond = await _data.Files.ReadOfferFileAsync(_offer.Id, id, offset: 1000, cancellationToken: Ct);

        Assert.Equal(60, first.TotalChars);
        Assert.Equal(new string('a', 30) + new string('b', 10), first.UntrustedContent);
        Assert.Equal(40, first.NextOffset);
        Assert.Equal(new string('b', 20), second.UntrustedContent);
        Assert.Null(second.NextOffset);
        Assert.Equal(string.Empty, beyond.UntrustedContent);
        await Assert.ThrowsAsync<McpException>(() => _data.Files.ReadOfferFileAsync(_offer.Id, id, maxChars: 50_001, cancellationToken: Ct));
        await Assert.ThrowsAsync<McpException>(() => _data.Files.ReadOfferFileAsync(_offer.Id, id, maxChars: 0, cancellationToken: Ct));
        await Assert.ThrowsAsync<McpException>(() => _data.Files.ReadOfferFileAsync(_offer.Id, id, offset: -1, cancellationToken: Ct));
    }

    [Theory]
    [InlineData("../../../outside.txt")]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData("/etc/passwd")]
    [InlineData("00000000000000000000000000000000")]
    public async Task A_file_is_reached_only_by_an_id_from_the_listing(string fileId)
    {
        var notes = await _data.AddFolderAsync(_offer.Id, "Notes", FolderKind.Notes, cancellationToken: Ct);
        await File.WriteAllTextAsync(Path.Combine(notes, "a.txt"), "a", Ct);

        var refused = await Assert.ThrowsAsync<McpException>(() => _data.Files.ReadOfferFileAsync(_offer.Id, fileId, cancellationToken: Ct));

        Assert.Contains("list_offer_files", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_in_a_folder_kept_only_on_this_computer_cannot_be_read_even_by_its_id()
    {
        var personal = await _data.AddFolderAsync(_offer.Id, "Personal", localOnly: true, cancellationToken: Ct);
        await File.WriteAllTextAsync(Path.Combine(personal, "salary.txt"), "secret", Ct);
        var view = await _data.Services.GetRequiredService<IOfferFiles>().GetAsync(_offer.Id, Ct);
        var hiddenId = Jmac.Mcp.Tools.OfferFileIds.For(view.Folders[0], view.Folders[0].Files[0]);

        await Assert.ThrowsAsync<McpException>(() => _data.Files.ReadOfferFileAsync(_offer.Id, hiddenId, cancellationToken: Ct));
        await Assert.ThrowsAsync<McpException>(() => _data.Resources.OfferFileAsync(_offer.Id.ToString(), hiddenId, Ct));
    }

    [Fact]
    public async Task A_link_to_a_file_outside_the_working_folder_is_neither_listed_nor_read()
    {
        var notes = await _data.AddFolderAsync(_offer.Id, "Notes", FolderKind.Notes, cancellationToken: Ct);
        var secret = Path.Combine(_data.Outside, "secret.txt");
        await File.WriteAllTextAsync(secret, "outside", Ct);
        var link = Path.Combine(notes, "link.txt");
        try
        {
            File.CreateSymbolicLink(link, secret);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            Assert.Skip("This account cannot create symbolic links (Windows without developer mode).");
        }

        Assert.Empty((await _data.Files.ListOfferFilesAsync(_offer.Id, Ct)).Folders.Single().Files);
        var view = await _data.Services.GetRequiredService<IOfferFiles>().GetAsync(_offer.Id, Ct);
        var linkId = Jmac.Mcp.Tools.OfferFileIds.For(view.Folders[0], view.Folders[0].Files.Single(f => f.Name == "link.txt"));
        await Assert.ThrowsAsync<McpException>(() => _data.Files.ReadOfferFileAsync(_offer.Id, linkId, cancellationToken: Ct));
    }

    [Fact]
    public async Task A_folder_that_is_a_link_to_a_folder_outside_shows_and_gives_nothing()
    {
        var notes = await _data.AddFolderAsync(_offer.Id, "Notes", FolderKind.Notes, cancellationToken: Ct);
        await File.WriteAllTextAsync(Path.Combine(_data.Outside, "passwords.txt"), "outside", Ct);
        Directory.Delete(notes);
        LinkFolder(notes, _data.Outside);
        try
        {
            Assert.True(File.Exists(Path.Combine(notes, "passwords.txt")));

            Assert.Empty((await _data.Files.ListOfferFilesAsync(_offer.Id, Ct)).Folders.Single().Files);
            var view = await _data.Services.GetRequiredService<IOfferFiles>().GetAsync(_offer.Id, Ct);
            var id = Jmac.Mcp.Tools.OfferFileIds.For(view.Folders[0], view.Folders[0].Files.Single());
            await Assert.ThrowsAsync<McpException>(() => _data.Files.ReadOfferFileAsync(_offer.Id, id, cancellationToken: Ct));
        }
        finally
        {
            // The link only, not what it leads to.
            Directory.Delete(notes);
        }
    }

    [Fact]
    public async Task Says_which_files_have_no_text_and_which_are_damaged()
    {
        var other = await _data.AddFolderAsync(_offer.Id, "Other", FolderKind.Other, cancellationToken: Ct);
        await File.WriteAllBytesAsync(Path.Combine(other, "photo.png"), [137, 80, 78, 71], Ct);
        await File.WriteAllTextAsync(Path.Combine(other, "broken.pdf"), "not a pdf", Ct);

        Assert.Contains("PDF, DOCX and text", (await Assert.ThrowsAsync<McpException>(() => ReadAsync("photo.png"))).Message, StringComparison.Ordinal);
        Assert.Contains("could not be read", (await Assert.ThrowsAsync<McpException>(() => ReadAsync("broken.pdf"))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_resource_gives_the_files_text()
    {
        var notes = await _data.AddFolderAsync(_offer.Id, "Notes", FolderKind.Notes, cancellationToken: Ct);
        await File.WriteAllTextAsync(Path.Combine(notes, "a.md"), "notes", Ct);

        Assert.Equal("notes", await _data.Resources.OfferFileAsync(_offer.Id.ToString(), (await IdAsync("a.md"))!, Ct));
    }

    /// <summary>A DOCX of a few hundred kilobytes whose document unpacks to about 60 MB of XML.</summary>
    private static void WriteDocxBomb(string path)
    {
        using var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
        using (var types = new StreamWriter(zip.CreateEntry("[Content_Types].xml").Open()))
        {
            types.Write("""<?xml version="1.0" encoding="UTF-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>""");
        }

        using (var rels = new StreamWriter(zip.CreateEntry("_rels/.rels").Open()))
        {
            rels.Write("""<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="r1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""");
        }

        using var document = new StreamWriter(zip.CreateEntry("word/document.xml").Open());
        document.Write("""<?xml version="1.0" encoding="UTF-8"?><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>""");
        var paragraph = "<w:p><w:r><w:t>" + new string('a', 1000) + "</w:t></w:r></w:p>";
        for (var i = 0; i < 60_000; i++)
        {
            document.Write(paragraph);
        }

        document.Write("</w:body></w:document>");
    }

    /// <summary>A junction on Windows (no special rights needed), a symbolic link elsewhere.</summary>
    internal static void LinkFolder(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        using var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/c", "mklink", "/J", link, target },
            RedirectStandardOutput = true,
            UseShellExecute = false,
        })!;
        mklink.WaitForExit();
        Assert.Equal(0, mklink.ExitCode);
    }

    private async Task<string?> IdAsync(string name) =>
        (await _data.Files.ListOfferFilesAsync(_offer.Id, Ct)).Folders.SelectMany(f => f.Files).SingleOrDefault(f => f.Name == name)?.Id;

    private async Task<Jmac.Mcp.Tools.OfferFileText> ReadAsync(string name) =>
        await _data.Files.ReadOfferFileAsync(_offer.Id, (await IdAsync(name))!, cancellationToken: Ct);
}
