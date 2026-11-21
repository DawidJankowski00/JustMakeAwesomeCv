using System.Globalization;
using System.Net;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Ai.Features;
using Jmac.Modules.Offers.Features;

namespace Jmac.Api.IntegrationTests.Evaluation;

/// <summary>
/// Runs the evaluation set through the real API, as a user would: for each offer a new user with the sample
/// profile library reads the offer with AI, saves it, and asks for a tailored CV. A new user per offer keeps
/// every run inside the per-user limits; the provider's per-minute limits are waited out.
/// Extraction and tailoring are scored separately, as the app uses them: tailoring reads the saved offer
/// (title, company and description) with its own extraction, so a run makes three model calls per offer,
/// and an offer whose extraction failed is still tailored.
/// </summary>
public sealed class EvaluationRunner(Func<HttpClient> newUser)
{
    private const int MaxAttempts = 6;
    private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(2);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async Task<EvaluationReport> RunAsync(IReadOnlyList<EvaluationOffer> offers, EvaluationThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(offers);
        var profile = JsonDocument.Parse(await File.ReadAllTextAsync(EvaluationSet.ProfilePath, Ct)).RootElement;
        var extractions = new List<ExtractionResult>();
        var tailorings = new List<TailoringResult>();
        string? extractionSource = null;
        string? tailoringSource = null;

        foreach (var offer in offers)
        {
            using var client = newUser();
            (await client.PostJsonAsync("/api/v1/profile/import-cvmaker", profile)).EnsureSuccessStatusCode();

            var (extracted, extractionError) = await SendAsync(() => client.PostJsonAsync("/api/v1/ai/extract-offer", new ExtractOfferRequest(offer.Text, offer.Url)));
            if (extracted is null)
            {
                extractions.Add(ExtractionResult.Failed(offer, extractionError!));
            }
            else
            {
                using (extracted)
                {
                    var extraction = await extracted.ReadJsonAsync<OfferExtractionResponse>();
                    extractionSource ??= $"{extraction.Source.Provider} {extraction.Source.Model} {extraction.Source.PromptVersion}";
                    extractions.Add(ExtractionScorer.Score(offer, extraction));
                }
            }

            var saved = await client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(offer.Url, offer.Title, offer.Company, DescriptionText: offer.Text));
            saved.EnsureSuccessStatusCode();
            var offerId = (await saved.ReadJsonAsync<OfferDetails>()).Id;

            var (tailored, tailoringError) = await SendAsync(() => client.PostJsonAsync($"/api/v1/ai/offers/{offerId}/tailor-cv", new TailorCvRequest()));
            if (tailored is null)
            {
                tailorings.Add(new TailoringResult(offer.Id, null, [], tailoringError));
                continue;
            }

            using (tailored)
            {
                var tailoring = await tailored.ReadJsonAsync<TailoringResponse>();
                tailoringSource ??= $"{tailoring.Source.Provider} {tailoring.Source.Model} {tailoring.Source.PromptVersion}";
                tailorings.Add(new TailoringResult(
                    offer.Id,
                    tailoring.Match?.Score,
                    [.. tailoring.Warnings.Select(w => $"{w.Field}: {string.Join(", ", w.Technologies)}")]));
            }
        }

        return new EvaluationReport(extractions, tailorings, thresholds, extractionSource, tailoringSource);
    }

    /// <summary>
    /// Sends a request; a "too many requests" answer other than a used-up daily limit is retried after the
    /// wait it asks for. Returns the successful response, or the error as "status code".
    /// </summary>
    private static async Task<(HttpResponseMessage? Response, string? Error)> SendAsync(Func<Task<HttpResponseMessage>> send)
    {
        var attempt = 0;
        while (true)
        {
            attempt++;
            var response = await send();
            if (response.IsSuccessStatusCode)
            {
                return (response, null);
            }

            using (response)
            {
                var (code, _) = await response.ReadProblemAsync();
                if (response.StatusCode != HttpStatusCode.TooManyRequests || code == "ai_quota_exhausted" || attempt == MaxAttempts)
                {
                    return (null, string.Create(CultureInfo.InvariantCulture, $"{(int)response.StatusCode} {code}"));
                }

                var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(30);
                await Task.Delay(wait > LongestWait ? LongestWait : wait, Ct);
            }
        }
    }
}
