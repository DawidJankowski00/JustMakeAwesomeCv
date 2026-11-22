using Jmac.Desktop.Core.Files;

namespace Jmac.Desktop.Core.Cvs;

/// <summary>PDFs of CV versions on this computer (versions never change, so each one is downloaded once).</summary>
public interface ICvPdfs
{
    /// <summary>The PDF of the version: from this computer, or printed on the server and downloaded.</summary>
    Task<string> GetAsync(Guid cvId, CvVersion version, CancellationToken cancellationToken);

    /// <summary>Forgets the PDFs of the account (signing out, another account).</summary>
    Task ClearAsync(CancellationToken cancellationToken);
}

/// <summary>The main CVs: which one is main per language, and a copy of its PDF for an offer.</summary>
public sealed class MainCvs(ICvClient client, ICvPdfs pdfs)
{
    public static readonly IReadOnlyList<string> Languages = ["pl", "en"];

    /// <summary>
    /// Copies the PDF of the main CV in <paramref name="language"/> (its latest version) into <paramref name="folder"/> as
    /// "&lt;CV name&gt;.pdf"; null when there is no main CV in that language.
    /// </summary>
    public async Task<string?> CopyToAsync(string language, string folder, CancellationToken cancellationToken)
    {
        var main = (await client.GetCvsAsync(cancellationToken)).FirstOrDefault(cv => cv.IsMain && cv.Language == language);
        if (main is null)
        {
            return null;
        }

        var latest = (await client.GetVersionsAsync(main.Id, cancellationToken)).MaxBy(v => v.VersionNo)
            ?? throw new InvalidOperationException($"CV {main.Id} has no versions.");
        var pdf = await pdfs.GetAsync(main.Id, latest, cancellationToken);

        // Clean also turns a Windows device name (CON, NUL…) into one Windows takes.
        var name = OfferFolderNames.Clean(main.Name);
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, name + ".pdf");
        var n = 2;
        while (File.Exists(target))
        {
            target = Path.Combine(folder, $"{name} ({n++}).pdf");
        }

        File.Copy(pdf, target);
        return target;
    }
}
