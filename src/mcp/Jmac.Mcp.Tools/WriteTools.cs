using System.ComponentModel;
using System.Text;
using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Sync;
using Jmac.SharedKernel.Files;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using OfferUrl = Jmac.SharedKernel.Urls.OfferUrl;

namespace Jmac.Mcp.Tools;

/// <summary>
/// Whether Claude may write now: the user's switch in the desktop app (off by default, read at every call, so turning it off
/// works at once), and limits per session and per minute, so text in an offer that talks the model into changes cannot do
/// many of them. Changes of a CV have limits of their own: talking about a CV takes many small changes, and each can be undone.
/// </summary>
public sealed class WriteGuard(LocalData data, TimeProvider time) : IDisposable
{
    public const int MaxPerSession = 20;
    public const int MaxPerMinute = 5;

    public const int MaxCvEditsPerSession = 200;
    public const int MaxCvEditsPerMinute = 30;

    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly Counter _changes = new(MaxPerSession, MaxPerMinute, "changes");
    private readonly Counter _cvEdits = new(MaxCvEditsPerSession, MaxCvEditsPerMinute, "changes of CVs");

    public void Dispose() => _writing.Dispose();

    /// <summary>
    /// Runs a change, from its checks to its write, one at a time: a client may send calls at once, and two of them must not
    /// both find a posting missing and save it twice.
    /// </summary>
    public async Task<T> OneAtATimeAsync<T>(Func<Task<T>> change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        await _writing.WaitAsync(cancellationToken);
        try
        {
            return await change();
        }
        finally
        {
            _writing.Release();
        }
    }

    /// <exception cref="McpException">Writes are off, nobody is signed in, or a limit is reached.</exception>
    public Task EnsureAllowedAsync(CancellationToken cancellationToken) => EnsureAllowedAsync(_changes, cancellationToken);

    /// <summary>The same for a change of a CV (an edit, an undo or a redo), counted apart.</summary>
    /// <exception cref="McpException">Writes are off, nobody is signed in, or a limit is reached.</exception>
    public Task EnsureCvEditAllowedAsync(CancellationToken cancellationToken) => EnsureAllowedAsync(_cvEdits, cancellationToken);

    private async Task EnsureAllowedAsync(Counter counter, CancellationToken cancellationToken)
    {
        if (!await data.McpSettings.GetWritesAllowedAsync(cancellationToken))
        {
            throw new McpException(
                "Changes by Claude are turned off. Ask the user to allow them in the JustMakeAwsomeCv desktop app: Settings, " +
                "\"Let Claude make changes\". Nothing was changed.");
        }

        // Signed out, the local copy belongs to nobody and the next sign-in clears it: the change would be lost.
        if (!await data.Account.HasOwnerAsync(cancellationToken))
        {
            throw new McpException(
                "Nobody is signed in to the JustMakeAwsomeCv desktop app on this computer, so a change would be lost at the next " +
                "sign-in. Ask the user to sign in there first. Nothing was changed.");
        }

        lock (_lock)
        {
            counter.Count(time.GetUtcNow());
        }
    }

    /// <summary>How many changes of one kind were made in the session and in the last minute.</summary>
    private sealed class Counter(int perSession, int perMinute, string what)
    {
        private readonly Queue<DateTimeOffset> _lastMinute = new();
        private int _session;

        public void Count(DateTimeOffset now)
        {
            while (_lastMinute.TryPeek(out var oldest) && now - oldest >= TimeSpan.FromMinutes(1))
            {
                _lastMinute.Dequeue();
            }

            if (_session >= perSession)
            {
                throw new McpException($"This session has made {perSession} {what}, the most allowed. Nothing was changed; the user can start a new session.");
            }

            if (_lastMinute.Count >= perMinute)
            {
                throw new McpException($"At most {perMinute} {what} a minute. Nothing was changed; try again in a minute.");
            }

            _session++;
            _lastMinute.Enqueue(now);
        }
    }
}

/// <summary>
/// Write tools: a new offer, a stage change and a text file in an offer's folder. They need the user's permission in the
/// desktop app; everything is saved on this computer first and reaches the account at the next sync. Nothing is
/// ever deleted or overwritten.
/// </summary>
[McpServerToolType]
public sealed class WriteTools(LocalData data, WriteGuard guard, AccountSync? sync = null, TimeProvider? clock = null)
{
    /// <summary>The largest file Claude may save.</summary>
    public const int MaxFileBytes = 1024 * 1024;

    /// <summary>Text files only: notes, letters, task solutions.</summary>
    private static readonly HashSet<string> WritableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".md", ".txt", ".csv", ".json", ".xml", ".yaml", ".yml", ".html", ".css",
        ".cs", ".py", ".js", ".ts", ".tsx", ".jsx", ".java", ".kt", ".go", ".rb", ".php", ".sql", ".sh", ".ps1",
    };

    [McpServerTool(Name = "create_offer", Title = "Save a new offer", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Saves a new job offer for the user. When the same posting (address) is already saved, nothing is created and that offer is returned. Needs the user's permission in the desktop app; the offer reaches the user's account at the next sync.")]
    public async Task<CreatedOffer> CreateOfferAsync(
        [Description("The position title (at most 300 characters).")] string title,
        [Description("The employer (at most 200 characters).")] string company,
        [Description("The posting's address (http or https).")] string? url = null,
        [Description("The location (at most 200 characters).")] string? location = null,
        [Description("Remote, Hybrid, OnSite or Unknown (default).")] string? workMode = null,
        [Description("The offer's text (at most 60000 characters).")] string? description = null,
        [Description("The stage: Saved (default) or another stage the user is at.")] string? stage = null,
        CancellationToken cancellationToken = default)
    {
        title = Required(title, nameof(title), 300);
        company = Required(company, nameof(company), 200);
        location = Optional(location, nameof(location), 200);
        description = Optional(description, nameof(description), 60_000);
        var mode = workMode is null ? WorkMode.Unknown : OfferTools.Parse<WorkMode>(workMode, nameof(workMode));
        var newStage = stage is null ? StageId.Saved : OfferTools.Parse<StageId>(stage, nameof(stage));
        OfferUrl? address = null;
        if (!string.IsNullOrWhiteSpace(url) && (url.Length > 2048 || !OfferUrl.TryParse(url, out address)))
        {
            throw new McpException("url must be an absolute http or https address of at most 2048 characters.");
        }

        return await guard.OneAtATimeAsync(
            async () =>
            {
                var all = await data.Offers.GetOffersAsync(cancellationToken);
                if (address is not null && all.FirstOrDefault(o => OfferUrl.TryParse(o.SourceUrl, out var saved) && saved!.Normalized == address.Normalized) is { } existing)
                {
                    return new CreatedOffer(OfferItem.From(existing, waitingForFollowUp: false), Created: false, "This posting is already saved: nothing was created.");
                }

                await guard.EnsureAllowedAsync(cancellationToken);
                var created = await data.Sync.CreateLocallyAsync(
                    new NewOffer(url?.Trim(), title, company, location, mode, description, newStage), Guid.CreateVersion7(), cancellationToken);
                sync?.Request();
                return new CreatedOffer(OfferItem.From(created.Summary, waitingForFollowUp: false), Created: true, SentLater);
            },
            cancellationToken);
    }

    [McpServerTool(Name = "update_offer_stage", Title = "Change an offer's stage", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Moves an offer to another recruitment stage (its history keeps the change). Needs the user's permission in the desktop app.")]
    public async Task<StageChange> UpdateOfferStageAsync(
        [Description("The offer's id.")] Guid offerId,
        [Description("Saved, Applied, HrContact, RecruitmentTask, TechnicalInterview, FinalStage, JobOffer, Rejected or Withdrawn.")] string stage,
        CancellationToken cancellationToken = default)
    {
        var newStage = OfferTools.Parse<StageId>(stage, nameof(stage));
        return await guard.OneAtATimeAsync(
            async () =>
            {
                var offer = await data.Offers.GetOfferAsync(offerId, cancellationToken) ?? throw OfferTools.NotFound();
                if (offer.Summary.Stage == newStage)
                {
                    return new StageChange(OfferItem.From(offer.Summary, waitingForFollowUp: false), Changed: false, offer.Summary.Stage.ToString(), "The offer is already at this stage: nothing was changed.");
                }

                await guard.EnsureAllowedAsync(cancellationToken);
                var updated = await data.Sync.ChangeStageLocallyAsync(offerId, newStage, cancellationToken);
                sync?.Request();
                return new StageChange(OfferItem.From(updated.Summary, waitingForFollowUp: false), Changed: true, offer.Summary.Stage.ToString(), SentLater);
            },
            cancellationToken);
    }

    private readonly TimeProvider _time = clock ?? TimeProvider.System;

    /// <summary>How far ahead a reminder may be (the API's limit).</summary>
    public static readonly TimeSpan ReminderMaxAhead = TimeSpan.FromDays(366 * 2);

    [McpServerTool(Name = "create_reminder", Title = "Add a reminder to an offer", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Adds a reminder to an offer for a day the user wants to act (follow up, prepare for an interview, send a task); the desktop app tells the user with a notification when it comes. Needs the user's permission in the desktop app; it reaches the user's account at the next sync.")]
    public async Task<AddedReminder> CreateReminderAsync(
        [Description("The offer's id.")] Guid offerId,
        [Description("When, as an ISO 8601 date or date and time, e.g. 2026-12-01 or 2026-12-01T09:00+01:00 (today or later, within two years).")] string dueAt,
        [Description("What to do (at most 500 characters).")] string text,
        CancellationToken cancellationToken = default)
    {
        text = Required(text, nameof(text), Reminder.MaxTextLength);
        if (!DateTimeOffset.TryParse(dueAt, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeLocal, out var due))
        {
            throw new McpException("dueAt must be an ISO 8601 date or date and time, e.g. 2026-12-01 or 2026-12-01T09:00+01:00.");
        }

        var now = _time.GetUtcNow();
        if (due < now.AddDays(-1) || due > now + ReminderMaxAhead)
        {
            throw new McpException("dueAt must be today or later, and within two years.");
        }

        return await guard.OneAtATimeAsync(
            async () =>
            {
                var offer = await data.Offers.GetOfferAsync(offerId, cancellationToken) ?? throw OfferTools.NotFound();
                await guard.EnsureAllowedAsync(cancellationToken);
                var reminder = await data.Sync.AddReminderLocallyAsync(offerId, due, text, cancellationToken);
                sync?.Request();
                return new AddedReminder(OfferItem.From(offer.Summary, waitingForFollowUp: false), new ReminderItem(reminder.Id, reminder.DueAt, reminder.Text, Done: false), SentLater);
            },
            cancellationToken);
    }

    [McpServerTool(Name = "add_offer_note", Title = "Add a note to an offer", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Adds a note after an offer's notes (a blank line between); the notes written before are never changed. Needs the user's permission in the desktop app; the note reaches the user's account at the next sync.")]
    public async Task<AddedNote> AddOfferNoteAsync(
        [Description("The offer's id.")] Guid offerId,
        [Description("The note (at most 5000 characters).")] string text,
        CancellationToken cancellationToken = default)
    {
        text = Required(text, nameof(text), OfferSync.MaxNoteLength);
        return await guard.OneAtATimeAsync(
            async () =>
            {
                var offer = await data.Offers.GetOfferAsync(offerId, cancellationToken) ?? throw OfferTools.NotFound();
                if (OfferSync.WithNote(offer.Notes, text).Length > OfferSync.MaxNotesLength)
                {
                    throw new McpException($"The offer's notes would be longer than {OfferSync.MaxNotesLength} characters: nothing was added. Ask the user to tidy them in the app.");
                }

                await guard.EnsureAllowedAsync(cancellationToken);
                var updated = await data.Sync.AppendNoteLocallyAsync(offerId, text, cancellationToken);
                sync?.Request();
                return new AddedNote(OfferItem.From(updated.Summary, waitingForFollowUp: false), updated.Notes?.Length ?? 0, SentLater);
            },
            cancellationToken);
    }

    [McpServerTool(Name = "save_file_to_offer_folder", Title = "Save a file in an offer's folder", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Saves a text file (a task solution, a letter, notes) in a folder of an offer. It never overwrites: a name already used gets a number. Text and Markdown files reach the user's account at the next sync; other text files stay on this computer. Needs the user's permission in the desktop app.")]
    public async Task<SavedFile> SaveFileToOfferFolderAsync(
        [Description("The offer's id.")] Guid offerId,
        [Description("The folder: its name from list_offer_files, or its kind (Cv, RecruitmentTask, Correspondence, Notes, Other).")] string folder,
        [Description("The file's name with its extension, e.g. solution.md (no folders).")] string fileName,
        [Description("The file's text (at most 1 MB).")] string content,
        CancellationToken cancellationToken = default)
    {
        fileName = (fileName ?? string.Empty).Trim();
        if (!IsWritableName(fileName))
        {
            throw new McpException(
                $"fileName must be a plain file name of at most {MaxFileNameLength} characters (no folders, no reserved characters, " +
                "not starting with a dot) with a text extension: " +
                $"{string.Join(", ", WritableExtensions.Order())}.");
        }

        var bytes = Encoding.UTF8.GetBytes(content ?? string.Empty);
        if (bytes.Length > MaxFileBytes)
        {
            throw new McpException("content must be at most 1 MB.");
        }

        if (await data.Offers.GetOfferAsync(offerId, cancellationToken) is null)
        {
            throw OfferTools.NotFound();
        }

        var view = await data.Files.GetAsync(offerId, cancellationToken);
        var visible = view.Folders.Where(f => !f.LocalOnly).ToList();
        var target = visible.FirstOrDefault(f => string.Equals(f.Name, folder?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? visible.FirstOrDefault(f => f.Kind != FolderKind.Custom && string.Equals(f.Kind.ToString(), folder?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new McpException(visible.Count == 0
                ? "The offer has no folders on this computer yet: the desktop app makes them at its next sync."
                : $"folder must be one of: {string.Join(", ", visible.Select(f => f.Name))}.");

        var root = await data.Settings.GetWorkingFolderAsync(cancellationToken);
        var directory = SafePaths.CheckFolder(target.Path, root);
        await guard.EnsureAllowedAsync(cancellationToken);
        var (path, name) = await WriteNewAsync(directory, fileName, bytes, cancellationToken);
        sync?.Request();
        var uploaded = FileRules.IsAllowedFileName(name);
        return new SavedFile(
            OfferFileIds.For(target, new FileEntry(name, path, FileState.Waiting)),
            name,
            target.Name,
            bytes.Length,
            uploaded,
            uploaded
                ? "Saved on this computer; the next sync sends it to the user's account."
                : "Saved on this computer only: the account takes PDF, DOCX, ZIP, PNG, JPG, TXT, MD and EML files.");
    }

    private const string SentLater = "Saved on this computer; the next sync sends it to the user's account (this server syncs while the user is signed in to the desktop app).";

    /// <summary>The most numbered names tried for one file ("name (100).md").</summary>
    private const int MaxNumber = 100;

    /// <summary>The longest name Claude may give: with " (100)" added it still fits the account's and the disk's limit.</summary>
    public const int MaxFileNameLength = FileRules.MaxFileNameLength - 6;

    private static bool IsWritableName(string name) =>
        name.Length is > 0 and <= MaxFileNameLength
        && OfferFolderNames.Clean(name) == name
        && !OfferFolderNames.IsIgnored(name)
        && WritableExtensions.Contains(Path.GetExtension(name));

    /// <summary>
    /// Creates the file under a name not used yet ("name (2).md"); an existing file is never opened, and a file that could not
    /// be written whole is removed.
    /// </summary>
    internal static async Task<(string Path, string Name)> WriteNewAsync(string directory, string fileName, byte[] bytes, CancellationToken cancellationToken)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        for (var number = 1; number <= MaxNumber; number++)
        {
            var name = number == 1 ? fileName : $"{stem} ({number}){extension}";
            var path = Path.Combine(directory, name);
            FileStream stream;
            try
            {
                stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
            catch (IOException) when (File.Exists(path) || Directory.Exists(path))
            {
                // Taken: the next number.
                continue;
            }

            try
            {
                await using (stream)
                {
                    await stream.WriteAsync(bytes, cancellationToken);
                }

                return (path, name);
            }
            catch (Exception)
            {
                // Created by this call and not finished (cancelled, a full disk): no empty or cut file is left.
                TryDelete(path);
                throw;
            }
        }

        throw new McpException("This folder has too many files of that name; choose another name.");
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The file stays; the original error is the one reported.
        }
    }

    private static string Required(string? value, string name, int maxLength) =>
        Optional(value, name, maxLength) ?? throw new McpException($"{name} is required.");

    private static string? Optional(string? value, string name, int maxLength)
    {
        var trimmed = value?.Trim();
        if (trimmed is { Length: > 0 } && trimmed.Length > maxLength)
        {
            throw new McpException($"{name} must be at most {maxLength} characters.");
        }

        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
