using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Jmac.Api.IntegrationTests.Infrastructure;

/// <summary>Made-up CV PDFs for the tests (no real person): a CV, a LinkedIn "Save to PDF" style profile, and a scan.</summary>
public static class CvPdfs
{
    /// <summary>A one-page CV of Alex Example; <paramref name="marker"/> is written under the name.</summary>
    public static byte[] Cv(string marker, params string[] extra) => Pdf(
    [
        "Alex Example",
        marker,
        "Summary",
        "Backend developer who likes small, well tested services.",
        "Experience",
        "Senior .NET Developer at Northwind Traders",
        "Gdansk, 03.2021 - present",
        "Built a payment API in ASP.NET Core serving 2 million requests a day.",
        "Moved 12 services to Kubernetes.",
        "Education",
        "MSc Computer Science, Gdansk University of Technology",
        "2014 - 2019",
        "Certifications",
        "Azure Developer Associate (AZ-204), Microsoft, 2023",
        "Languages",
        "English C1",
        "Polish native",
        "Skills",
        "C#, Docker, Kubernetes, Quantum Basket Weaving",
        "Projects",
        "Budget keeper - splits household bills between roommates",
        .. extra,
    ]);

    /// <summary>A LinkedIn-style profile with a recommendation written by someone else.</summary>
    public static byte[] LinkedIn(string marker) => Pdf(
    [
        "Contact",
        "alex.example@example.com",
        "Top Skills",
        "PostgreSQL",
        "Languages",
        "German (Elementary)",
        "Alex Example",
        marker,
        "Experience",
        "Contoso",
        "Platform Engineer",
        "2019 - 2021",
        "Recommendations",
        "Jan Kowalski",
        "Head of Engineering at Fabrikam",
        "Jan led the migration to Terraform.",
    ]);

    /// <summary>A "scanned" page: a drawing and no text layer.</summary>
    public static byte[] Scan()
    {
        var builder = new PdfDocumentBuilder();
        var page = builder.AddPage(PageSize.A4);
        page.DrawRectangle(new PdfPoint(50, 50), 400, 600);
        return builder.Build();
    }

    /// <summary>A PDF with this many pages of a little text each.</summary>
    public static byte[] Pages(int count)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        for (var i = 0; i < count; i++)
        {
            builder.AddPage(PageSize.A4).AddText($"Page {i + 1} of a long document about nothing in particular.", 11, new PdfPoint(50, 780), font);
        }

        return builder.Build();
    }

    private static byte[] Pdf(IReadOnlyList<string> lines)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        var y = 800.0;
        foreach (var line in lines)
        {
            page.AddText(line, 10, new PdfPoint(50, y), font);
            y -= 16;
        }

        return builder.Build();
    }
}
