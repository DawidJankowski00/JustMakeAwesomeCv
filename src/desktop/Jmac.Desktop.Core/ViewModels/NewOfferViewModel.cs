using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Users;
using Jmac.SharedKernel.Urls;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>A saved offer that looks like the one being added, as the warning lists it.</summary>
public sealed record DuplicateRow(Guid Id, string Text);

/// <summary>
/// The new offer form. While the user types the link, company or title, the API is asked for offers that
/// are already saved (the same posting, or a similar title at the same company), after a short pause;
/// offline the local copy is searched instead, with the API's link normalization. Online, saving uses one
/// idempotency key per attempt, so a retry after a network error cannot add it twice; offline (or when the
/// server cannot be reached) the offer is saved on this computer and sent by the next sync.
/// </summary>
public sealed partial class NewOfferViewModel(
    IOfferClient client,
    IOfferStore store,
    OfferSync sync,
    INetworkStatus network,
    INavigator navigator,
    IAuthService auth,
    TimeProvider time,
    Ai.OfferAi? ai = null,
    NewOfferDraft? draft = null,
    ICvClient? cvs = null) : ObservableObject, IDisposable
{
    // The API's limits (OfferFieldsValidator).
    public const int TitleMaxLength = 300;
    public const int CompanyMaxLength = 200;
    public const int LocationMaxLength = 200;
    public const int UrlMaxLength = 2048;
    public const int DescriptionMaxLength = 60_000;

    /// <summary>The pause after the last keystroke before duplicates are looked up.</summary>
    public static readonly TimeSpan DuplicateCheckDelay = TimeSpan.FromMilliseconds(400);

    private CancellationTokenSource? _duplicateCheck;

    /// <summary>The AI reading in progress, stopped by <see cref="Reset"/> and <see cref="Dispose"/>.</summary>
    private CancellationTokenSource? _fill;

    /// <summary>
    /// One attempt to save the form: its idempotency key and the offer's ID. Both stay the same when the offer is
    /// queued after the server could not be reached, because the server may have saved it and only the answer
    /// was lost; the queued copy then cannot be saved twice.
    /// </summary>
    private (Guid Key, Guid OfferId)? _attempt;

    public IReadOnlyList<Choice<WorkMode>> WorkModes { get; } =
        [.. Enum.GetValues<WorkMode>().Select(m => new Choice<WorkMode>(m, OfferFormat.WorkMode(m)))];

    /// <summary>A new offer is either only saved for later or already applied to.</summary>
    public IReadOnlyList<Choice<StageId>> Stages { get; } =
    [
        new(StageId.Applied, Texts.Get("newOffer.stageApplied")),
        new(StageId.Saved, Texts.Get("newOffer.stageSaved")),
    ];

    [ObservableProperty]
    public partial string Url { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Company { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Location { get; set; } = string.Empty;

    [ObservableProperty]
    public partial Choice<WorkMode>? WorkMode { get; set; }

    [ObservableProperty]
    public partial string Description { get; set; } = string.Empty;

    /// <summary>An offer's text pasted to fill the form in with the AI.</summary>
    [ObservableProperty]
    public partial string OfferText { get; set; } = string.Empty;

    /// <summary>While the AI reads the offer the form cannot be saved (its answer would change the fields after saving).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FillCommand), nameof(FillOnServerCommand), nameof(SaveCommand))]
    public partial bool IsFilling { get; set; }

    /// <summary>Who filled the form in, or what went wrong.</summary>
    [ObservableProperty]
    public partial string? FillMessage { get; set; }

    /// <summary>The local provider failed: one click tries the server.</summary>
    [ObservableProperty]
    public partial bool CanTryServer { get; set; }

    /// <summary>Fills the form in from the pasted text with the provider chosen in the settings.</summary>
    [RelayCommand(CanExecute = nameof(CanFill))]
    private Task FillAsync(CancellationToken cancellationToken) => FillWithAsync(onServer: false, cancellationToken);

    /// <summary>After a local failure: the same on the server.</summary>
    [RelayCommand(CanExecute = nameof(CanFill))]
    private Task FillOnServerAsync(CancellationToken cancellationToken) => FillWithAsync(onServer: true, cancellationToken);

    private bool CanFill() => !IsFilling && ai is not null;

    private async Task FillWithAsync(bool onServer, CancellationToken cancellationToken)
    {
        var text = OfferText.Trim();
        if (ai is null || text.Length == 0)
        {
            FillMessage = Texts.Get("fill.noText");
            return;
        }

        if (text.Length > DescriptionMaxLength)
        {
            FillMessage = Texts.Get("newOffer.tooLong");
            return;
        }

        IsFilling = true;
        CanTryServer = false;
        FillMessage = Texts.Get("fill.reading");

        // Reset (a saved or cancelled form) stops the reading, so its answer never fills the next offer's form.
        using var fill = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _fill = fill;
        try
        {
            var url = Url.Trim();
            var found = await ai.ExtractAsync(text, IsHttpUrl(url) ? url : null, onServer, fill.Token);
            fill.Token.ThrowIfCancellationRequested();

            // Only empty fields are filled: what the user typed stays.
            Title = Title.Trim().Length == 0 ? Clip(found.Title, TitleMaxLength) : Title;
            Company = Company.Trim().Length == 0 ? Clip(found.Company, CompanyMaxLength) : Company;
            Location = Location.Trim().Length == 0 ? Clip(found.Location, LocationMaxLength) : Location;
            if ((WorkMode?.Value ?? Offers.WorkMode.Unknown) == Offers.WorkMode.Unknown)
            {
                WorkMode = WorkModes.FirstOrDefault(m => m.Value == found.WorkMode) ?? WorkMode;
            }

            Description = Description.Trim().Length == 0 ? text : Description;
            FillMessage = Texts.Format("fill.done", found.Provider == Ai.AiProvider.ClaudeCode ? Texts.Get("fill.provider.claudeCode") : Texts.Get("fill.provider.server"));
        }
        catch (Ai.LocalAiException failure)
        {
            FillMessage = Texts.Get($"fill.local.{failure.Code}");
            CanTryServer = true;
        }
        catch (ApiUnavailableException)
        {
            FillMessage = Texts.Get("fill.unavailable");
        }
        catch (ApiRejectedException)
        {
            FillMessage = Texts.Get("fill.refused");
        }
        catch (SessionExpiredException)
        {
            await auth.SignOutAsync(CancellationToken.None);
            await navigator.ShowSignInAsync();
        }
        catch (OperationCanceledException) when (fill.IsCancellationRequested)
        {
            // The form was reset or left; it shows nothing of this reading.
            FillMessage = null;
        }
        finally
        {
            if (ReferenceEquals(_fill, fill))
            {
                _fill = null;
            }

            IsFilling = false;
        }
    }

    private static string Clip(string? value, int length)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        return trimmed.Length <= length ? trimmed : trimmed[..length];
    }

    [ObservableProperty]
    public partial Choice<StageId>? Stage { get; set; }

    /// <summary>The saved CVs the offer can go with, after "no CV".</summary>
    [ObservableProperty]
    public partial IReadOnlyList<OfferCvChoice> Cvs { get; set; } = [NoCv];

    [ObservableProperty]
    public partial OfferCvChoice? Cv { get; set; } = NoCv;

    /// <summary>Why no CV can be chosen now.</summary>
    [ObservableProperty]
    public partial string? CvMessage { get; set; }

    private static OfferCvChoice NoCv => new(null, Texts.Get("offerCv.notChosen"));

    /// <summary>Reads the saved CVs; the choice made so far stays, and the offer can be added without them.</summary>
    [RelayCommand]
    private async Task LoadCvsAsync(CancellationToken cancellationToken)
    {
        if (cvs is null)
        {
            return;
        }

        try
        {
            IReadOnlyList<OfferCvChoice> found = [NoCv, .. OfferCvs.Choices(await cvs.GetCvsAsync(cancellationToken), offerId: null, cvLanguage: null)];
            var chosen = Cv;
            Cvs = found;
            Cv = found.FirstOrDefault(choice => choice.Cv?.CvId == chosen?.Cv?.CvId) ?? found[0];
            CvMessage = found.Count > 1 ? null : Texts.Get("offerCv.none");
        }
        catch (Exception failure) when (failure is ApiUnavailableException or ApiRejectedException)
        {
            CvMessage = Texts.Get("offerCv.listError");
        }
        catch (SessionExpiredException)
        {
            await auth.SignOutAsync(CancellationToken.None);
            await navigator.ShowSignInAsync();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The form was left.
        }
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial bool IsSaving { get; set; }

    [ObservableProperty]
    public partial string? Error { get; set; }

    /// <summary>The saved offer the same posting belongs to (from the check or a refused save).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExact))]
    public partial DuplicateRow? Exact { get; set; }

    public bool HasExact => Exact is not null;

    /// <summary>The duplicate check running in the background (tests wait for it).</summary>
    internal Task DuplicateTask { get; private set; } = Task.CompletedTask;

    public ObservableCollection<DuplicateRow> Similar { get; } = [];

    [ObservableProperty]
    public partial bool HasSimilar { get; set; }

    /// <summary>Starts with an empty form (the page is reused).</summary>
    public void Reset()
    {
        Url = Title = Company = Location = Description = string.Empty;
        WorkMode = WorkModes[0];
        Stage = Stages[0];
        Cv = Cvs[0];
        Error = null;
        Exact = null;
        Similar.Clear();
        HasSimilar = false;
        _attempt = null;
        _fill?.Cancel();
        OfferText = string.Empty;
        FillMessage = null;
        CanTryServer = false;
        if (draft?.Take() is { } text)
        {
            Prefill(text);
        }
    }

    /// <summary>
    /// Starts the form from copied text: a link becomes the offer's link (duplicates are looked up as for a typed one), any
    /// other text the offer's text, which "Fill in" reads the fields from.
    /// </summary>
    public void Prefill(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return;
        }

        if (trimmed.Length <= UrlMaxLength && !trimmed.Any(char.IsWhiteSpace) && OfferUrl.TryParse(trimmed, out _))
        {
            Url = trimmed;
            return;
        }

        OfferText = trimmed.Length <= DescriptionMaxLength ? trimmed : trimmed[..DescriptionMaxLength];
    }

    /// <summary>Stops a pending duplicate check and AI reading; the form can be used again afterwards.</summary>
    public void Dispose()
    {
        _fill?.Cancel();
        _duplicateCheck?.Cancel();
        _duplicateCheck?.Dispose();
        _duplicateCheck = null;
    }

    partial void OnUrlChanged(string value) => FieldChanged(checkDuplicates: true);

    partial void OnTitleChanged(string value) => FieldChanged(checkDuplicates: true);

    partial void OnCompanyChanged(string value) => FieldChanged(checkDuplicates: true);

    partial void OnLocationChanged(string value) => FieldChanged(checkDuplicates: false);

    partial void OnDescriptionChanged(string value) => FieldChanged(checkDuplicates: false);

    partial void OnWorkModeChanged(Choice<WorkMode>? value) => FieldChanged(checkDuplicates: false);

    partial void OnStageChanged(Choice<StageId>? value) => FieldChanged(checkDuplicates: false);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        var url = Url.Trim();
        var title = Title.Trim();
        var company = Company.Trim();
        if (title.Length == 0 || company.Length == 0)
        {
            Error = Texts.Get("newOffer.required");
            return;
        }

        if (title.Length > TitleMaxLength || company.Length > CompanyMaxLength || url.Length > UrlMaxLength
            || Location.Trim().Length > LocationMaxLength || Description.Trim().Length > DescriptionMaxLength)
        {
            Error = Texts.Get("newOffer.tooLong");
            return;
        }

        if (url.Length > 0 && !IsHttpUrl(url))
        {
            Error = Texts.Get("newOffer.url");
            return;
        }

        Error = null;
        IsSaving = true;
        var attempt = _attempt ??= (Guid.CreateVersion7(), Guid.CreateVersion7());
        var offer = new NewOffer(
            url.Length > 0 ? url : null,
            title,
            company,
            NullIfEmpty(Location),
            WorkMode?.Value ?? Offers.WorkMode.Unknown,
            NullIfEmpty(Description),
            Stage?.Value ?? StageId.Applied,
            attempt.OfferId);
        try
        {
            if (!network.IsOnline)
            {
                await SaveHereAsync(offer, attempt.Key, cancellationToken);
                return;
            }

            var saved = await client.CreateAsync(offer, attempt.Key, cancellationToken);
            await store.SaveAsync(saved, cancellationToken);
            await ChooseCvAsync(saved.Summary.Id, cancellationToken);
            Reset();
            await navigator.ShowOffersAsync(saved.Summary.Id);
        }
        catch (DuplicateOfferException duplicate)
        {
            Error = Texts.Get("newOffer.duplicate");
            Exact = new DuplicateRow(duplicate.ExistingOfferId, Texts.Get("newOffer.openSaved"));
        }
        catch (ApiUnavailableException)
        {
            // The server cannot be reached: the offer waits on this computer for the next sync.
            await SaveHereAsync(offer, attempt.Key, cancellationToken);
        }
        catch (ApiRejectedException)
        {
            Error = Texts.Get("newOffer.refused");
        }
        catch (SessionExpiredException)
        {
            await auth.SignOutAsync(cancellationToken);
            await navigator.ShowSignInAsync();
        }
        finally
        {
            IsSaving = false;
        }
    }

    private bool CanSave() => !IsSaving && !IsFilling;

    /// <summary>Saves the offer on this computer, unless the local copy already has the same posting.</summary>
    private async Task SaveHereAsync(NewOffer offer, Guid idempotencyKey, CancellationToken cancellationToken)
    {
        var local = await LocalDuplicatesAsync(offer.Url, offer.Company, offer.Title, cancellationToken);
        if (local.Exact is { } exact)
        {
            Error = Texts.Get("newOffer.duplicate");
            Exact = new DuplicateRow(exact.Id, Texts.Get("newOffer.openSaved"));
            return;
        }

        var saved = await sync.CreateLocallyAsync(offer, idempotencyKey, cancellationToken);
        await ChooseCvAsync(saved.Summary.Id, cancellationToken);
        Reset();
        await navigator.ShowOffersAsync(saved.Summary.Id);
    }

    /// <summary>
    /// The chosen CV is a change of its own after the new offer, so a CV deleted meanwhile never stops the offer from being
    /// saved. The offer list, shown next, sends it.
    /// </summary>
    private async Task ChooseCvAsync(Guid offerId, CancellationToken cancellationToken)
    {
        if (Cv?.Cv is { } chosen)
        {
            await sync.SetCvLocallyAsync(offerId, chosen, cancellationToken);
        }
    }

    /// <summary>
    /// Duplicates in the local copy: the same posting (the API's link normalization), or the same company with
    /// the same title (the server also finds similar titles).
    /// </summary>
    private async Task<DuplicateCheck> LocalDuplicatesAsync(string? url, string? company, string? title, CancellationToken cancellationToken)
    {
        var offers = await store.GetOffersAsync(cancellationToken);
        var normalized = OfferUrl.TryParse(url, out var parsed) ? parsed!.Normalized : null;
        var exact = normalized is null
            ? null
            : offers.FirstOrDefault(o => OfferUrl.TryParse(o.SourceUrl, out var other) && other!.Normalized == normalized);
        var similar = string.IsNullOrWhiteSpace(company) || string.IsNullOrWhiteSpace(title)
            ? []
            : offers
                .Where(o => o.Id != exact?.Id
                    && string.Equals(o.Company.Trim(), company.Trim(), StringComparison.OrdinalIgnoreCase)
                    && string.Equals(o.Title.Trim(), title.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(o => new SimilarOffer(o, 1))
                .ToList();
        return new DuplicateCheck(exact, similar);
    }

    [RelayCommand]
    private Task CancelAsync()
    {
        Reset();
        return navigator.ShowOffersAsync();
    }

    [RelayCommand]
    private Task OpenAsync(DuplicateRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return navigator.ShowOffersAsync(row.Id);
    }

    /// <summary>Waits for the pause after typing, then asks the API (a newer keystroke cancels the older check).</summary>
    public async Task CheckDuplicatesAsync(CancellationToken cancellationToken)
    {
        var url = Url.Trim();
        var company = Company.Trim();
        var title = Title.Trim();
        var hasUrl = url.Length > 0 && IsHttpUrl(url);
        if (!hasUrl && (company.Length == 0 || title.Length == 0))
        {
            ShowDuplicates(DuplicateCheck.None);
            return;
        }

        try
        {
            await Task.Delay(DuplicateCheckDelay, time, cancellationToken);
            DuplicateCheck found;
            try
            {
                var link = hasUrl ? url : null;
                found = network.IsOnline
                    ? await client.FindDuplicatesAsync(link, NullIfEmpty(company), NullIfEmpty(title), cancellationToken)
                    : await LocalDuplicatesAsync(url, company, title, cancellationToken);
            }
            catch (ApiUnavailableException)
            {
                found = await LocalDuplicatesAsync(url, company, title, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            ShowDuplicates(found);
        }
        catch (OperationCanceledException)
        {
            // A newer check replaced this one.
        }
        catch (Exception failure) when (failure is ApiRejectedException or SessionExpiredException)
        {
            // Duplicates are a hint; the API checks the posting again when the offer is saved, and saving
            // also handles an ended session. Nothing may escape this background check.
        }
    }

    private void FieldChanged(bool checkDuplicates)
    {
        // A changed form is a new attempt with its own key; the server's duplicate check still applies.
        _attempt = null;
        if (!checkDuplicates)
        {
            return;
        }

        _duplicateCheck?.Cancel();
        _duplicateCheck?.Dispose();
        _duplicateCheck = new CancellationTokenSource();
        DuplicateTask = CheckDuplicatesAsync(_duplicateCheck.Token);
    }

    private void ShowDuplicates(DuplicateCheck found)
    {
        Exact = found.Exact is { } exact
            ? new DuplicateRow(exact.Id, Texts.Format("newOffer.exact", exact.Title, exact.Company, OfferFormat.Date(exact.AppliedAt ?? exact.CreatedAt)))
            : null;
        Similar.Clear();
        foreach (var offer in found.Similar.Select(similar => similar.Offer))
        {
            Similar.Add(new DuplicateRow(offer.Id, Texts.Format("newOffer.similarItem", offer.Title, offer.Company, OfferFormat.Date(offer.AppliedAt ?? offer.CreatedAt))));
        }

        HasSimilar = Similar.Count > 0;
    }

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp);
}
