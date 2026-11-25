using Jmac.Desktop.Core.Local;

namespace Jmac.Desktop.Core.Tests;

/// <summary>The address any web page can try to open: only a page of the web app is taken from it.</summary>
public sealed class WebAppLinkTests
{
    [Theory]
    [InlineData("justmakeawsomecv://open-web?return=%2Fcvs", "/cvs")]
    [InlineData("justmakeawsomecv://open-web/?return=%2Foffers%2F1%3Ftab%3Dfiles", "/offers/1?tab=files")]
    [InlineData("JUSTMAKEAWSOMECV://OPEN-WEB", "/cvs")]
    [InlineData("justmakeawsomecv://open-web?other=1&return=%2Feditor", "/editor")]
    // Not a page of the web app: the list of CVs instead.
    [InlineData("justmakeawsomecv://open-web?return=https%3A%2F%2Fevil.example", "/cvs")]
    [InlineData("justmakeawsomecv://open-web?return=%2F%2Fevil.example", "/cvs")]
    [InlineData("justmakeawsomecv://open-web?return=%2F%5Cevil.example", "/cvs")]
    [InlineData("justmakeawsomecv://open-web?return=%2F%09%2Fevil.example", "/cvs")]
    [InlineData("justmakeawsomecv://open-web?return=javascript%3Aalert(1)", "/cvs")]
    [InlineData("justmakeawsomecv://open-web?return=%2Fsignin%23ticket%3Dx", "/cvs")]
    [InlineData("justmakeawsomecv://open-web?return=", "/cvs")]
    public void Takes_a_page_of_the_web_app(string link, string page)
    {
        Assert.True(WebAppLink.IsLink(link));
        Assert.Equal(page, WebAppLink.ReturnPath(link));
        Assert.Equal(page, WebAppLink.FindReturnPath([link]));
    }

    [Theory]
    [InlineData("justmakeawsomecv://delete-all")]
    [InlineData("justmakeawsomecv://open-web/offers")]
    [InlineData("justmakeawsomecv://open-web:8080?return=%2Fcvs")]
    [InlineData("justmakeawsomecv://user@open-web?return=%2Fcvs")]
    [InlineData("justmakeawsomecv://open-web#ticket=x")]
    [InlineData("justmakeawsomecv:open-web")]
    public void Refuses_everything_else_of_its_scheme(string link)
    {
        Assert.True(WebAppLink.IsLink(link));
        Assert.Null(WebAppLink.ReturnPath(link));
    }

    [Theory]
    [InlineData("--minimized")]
    [InlineData("https://open-web?return=/cvs")]
    [InlineData("")]
    public void Other_arguments_are_no_links(string argument)
    {
        Assert.False(WebAppLink.IsLink(argument));
        Assert.Null(WebAppLink.ReturnPath(argument));
    }

    [Fact]
    public void Only_a_link_on_its_own_is_followed()
    {
        Assert.Null(WebAppLink.FindReturnPath([]));
        Assert.Null(WebAppLink.FindReturnPath(["justmakeawsomecv://open-web", "--veloapp-uninstall"]));
    }

    [Fact]
    public void A_very_long_page_is_not_taken() =>
        Assert.Equal("/cvs", WebAppLink.SafeReturnPath("/" + new string('a', 600)));

    [Fact]
    public void The_ticket_address_returns_to_the_page_and_stays_on_this_computer()
    {
        var address = LocalWebAppUrl.ForTicket(new Uri("http://127.0.0.1:47820/"), "a+b", "/offers?q=c#d");

        Assert.Equal("http://127.0.0.1:47820/signin?redirect=%2Foffers%3Fq%3Dc%23d#ticket=a%2Bb", address.AbsoluteUri);
        Assert.Equal(
            "http://127.0.0.1:47820/signin?redirect=%2Fcvs#ticket=t",
            LocalWebAppUrl.ForTicket(new Uri("http://127.0.0.1:47820/"), "t", "//evil.example").AbsoluteUri);
    }

    [Fact]
    public void The_page_to_open_is_taken_once()
    {
        var pending = new PendingWebApp();
        pending.Set("/editor");

        Assert.Equal("/editor", pending.Take());
        Assert.Null(pending.Take());
    }
}
