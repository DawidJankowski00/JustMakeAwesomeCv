using Jmac.SharedKernel.Files;

namespace Jmac.SharedKernel.Tests;

/// <summary>The API's file rules, also used by the desktop app to decide which files it can upload.</summary>
public sealed class FileRulesTests
{
    [Theory]
    [InlineData("CV Ada.pdf", true)]
    [InlineData("Zadanie rekrutacyjne – rozwiązanie.ZIP", true)]
    [InlineData("notes.md", true)]
    [InlineData("photo.jpeg", true)]
    [InlineData("setup.exe", false)]
    [InlineData("no extension", false)]
    [InlineData("a:b.pdf", false)]
    [InlineData("a/b.pdf", false)]
    [InlineData("tab\t.pdf", false)]
    [InlineData("ends with dot.pdf.", false)]
    [InlineData("ends with space.pdf ", false)]
    [InlineData("..", false)]
    [InlineData("", false)]
    public void Allows_the_file_names_the_api_takes(string name, bool allowed) =>
        Assert.Equal(allowed, FileRules.IsAllowedFileName(name));

    [Fact]
    public void Limits_file_name_length()
    {
        Assert.True(FileRules.IsAllowedFileName(new string('a', 251) + ".pdf"));
        Assert.False(FileRules.IsAllowedFileName(new string('a', 252) + ".pdf"));
    }

    [Theory]
    [InlineData("01 CV", true)]
    [InlineData("Interview prep", true)]
    [InlineData("..", false)]
    [InlineData(" ", false)]
    [InlineData("a|b", false)]
    public void Allows_the_folder_names_the_api_takes(string name, bool allowed) =>
        Assert.Equal(allowed, FileRules.IsAllowedFolderName(name));

    [Fact]
    public void Limits_folder_name_length()
    {
        Assert.True(FileRules.IsAllowedFolderName(new string('a', FileRules.MaxFolderNameLength)));
        Assert.False(FileRules.IsAllowedFolderName(new string('a', FileRules.MaxFolderNameLength + 1)));
    }
}
