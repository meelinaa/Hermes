using System.Globalization;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.ApiModels.Enums;

namespace Hermes.WebFrontend.Client.Services.Api;

/// <summary>
/// Sends requests to the API for the user's newsletters. Nothing is cached between calls.
/// </summary>
public sealed class NewsSubscriptionApiClient(HermesApiClient api)
{
    /// <summary>
    /// Returns one page of the user's newsletters.
    /// </summary>
    /// <param name="userId">The ID of the user.</param>
    /// <param name="page">The number of the page, starting at 1.</param>
    /// <param name="pageSize">How many newsletters a page has.</param>
    /// <param name="sortDescending">Whether the newest newsletters are first.</param>
    /// <param name="search">A text that the keywords must contain, if any.</param>
    /// <param name="category">A category that the newsletters must have, if any.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    public Task<ApiResult<NewsListPageDto>> GetPageAsync(
        int userId,
        int page,
        int pageSize,
        bool sortDescending,
        string? search,
        NewsCategory? category,
        CancellationToken cancellationToken = default)
    {
        string query = string.Create(
            CultureInfo.InvariantCulture,
            $"?page={page}&pageSize={pageSize}&sort={(sortDescending ? "-id" : "id")}");
        if (!string.IsNullOrWhiteSpace(search))
            query += $"&q={Uri.EscapeDataString(search.Trim())}";
        if (category is not null)
            query += string.Create(CultureInfo.InvariantCulture, $"&category={(int)category}");

        return api.SendAsync<NewsListPageDto>(HttpMethod.Get, GetPath(userId) + query, cancellationToken: cancellationToken);
    }

    /// <summary>Returns one newsletter.</summary>
    public Task<ApiResult<NewsSubscriptionDto>> GetAsync(int userId, int newsletterId, CancellationToken cancellationToken = default) =>
        api.SendAsync<NewsSubscriptionDto>(HttpMethod.Get, GetPath(userId, newsletterId), cancellationToken: cancellationToken);

    /// <summary>Creates a newsletter.</summary>
    public Task<ApiResult<CreateNewsletterSubscriptionResponseDto>> CreateAsync(
        int userId,
        CreateNewsletterSubscriptionPayloadDto newsletter,
        CancellationToken cancellationToken = default) =>
        api.SendAsync<CreateNewsletterSubscriptionResponseDto>(HttpMethod.Post, GetPath(userId), newsletter, cancellationToken);

    /// <summary>Changes a newsletter.</summary>
    public Task<ApiResult> UpdateAsync(
        int userId,
        UpdateNewsletterSubscriptionPayloadDto newsletter,
        CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Put, GetPath(userId, newsletter.Id), newsletter, cancellationToken);

    /// <summary>
    /// Turns the mails of a newsletter on or off. This only sends the new state. The list may be outdated, and its other
    /// values would overwrite changes from another tab.
    /// </summary>
    public Task<ApiResult> SetEnabledAsync(int userId, int newsletterId, bool isEnabled, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Patch, GetPath(userId, newsletterId), new PatchNewsletterSubscriptionPayloadDto(isEnabled), cancellationToken);

    /// <summary>Deletes a newsletter.</summary>
    public Task<ApiResult> DeleteAsync(int userId, int newsletterId, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Delete, GetPath(userId, newsletterId), cancellationToken: cancellationToken);

    /// <summary>
    /// Loads one page of the deliveries of a newsletter, newest first.
    /// </summary>
    public Task<ApiResult<NewsletterDeliveryPageDto>> GetDeliveriesAsync(
        int userId,
        int newsletterId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default) =>
        api.SendAsync<NewsletterDeliveryPageDto>(
            HttpMethod.Get,
            GetPath(userId, newsletterId) + string.Create(CultureInfo.InvariantCulture, $"/deliveries?page={page}&pageSize={pageSize}"),
            cancellationToken: cancellationToken);

    /// <summary>
    /// Loads what the saved newsletter would contain if it were sent now. Counts as a live search for the daily limits.
    /// </summary>
    public Task<ApiResult<NewsletterPreviewDto>> GetPreviewAsync(int userId, int newsletterId, CancellationToken cancellationToken = default) =>
        api.SendAsync<NewsletterPreviewDto>(HttpMethod.Get, GetPath(userId, newsletterId) + "/preview", cancellationToken: cancellationToken);

    private static string GetPath(int userId) => $"users/{userId}/newsletter-subscriptions";

    private static string GetPath(int userId, int newsletterId) => $"{GetPath(userId)}/{newsletterId}";
}
