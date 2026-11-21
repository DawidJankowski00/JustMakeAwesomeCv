using System.ComponentModel.DataAnnotations;

namespace Jmac.PdfRenderer;

/// <summary>Settings of the PDF renderer (section <c>Renderer</c>).</summary>
public sealed class RendererOptions
{
    public const string SectionName = "Renderer";

    /// <summary>
    /// The built web app (<c>apps/web/dist</c>): <c>render.html</c> and its scripts, styles and fonts. The
    /// browser loads only these files; every other request is blocked.
    /// </summary>
    [Required]
    public string PagesPath { get; set; } = string.Empty;

    /// <summary>Documents rendered at the same time (each in its own browser context).</summary>
    [Range(1, 8)]
    public int MaxConcurrency { get; set; } = 2;

    /// <summary>The longest a single document may take, including the wait for a free slot.</summary>
    [Range(5, 120)]
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>The largest CV document accepted (a photo is embedded as a data URL).</summary>
    [Range(1024, 16 * 1024 * 1024)]
    public int MaxDocumentBytes { get; set; } = 8 * 1024 * 1024;
}
