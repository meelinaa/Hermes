using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Auth;

namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// The preview and the delivery history of one newsletter.
/// </summary>
public sealed class NewsletterActivityViewModel(NewsSubscriptionApiClient newsletters, UserSession session, TimeProvider timeProvider)
{
    /// <summary>How many deliveries are loaded at once.</summary>
    public const int PAGE_SIZE = 10;

    private const string SIGN_IN_AGAIN = "Bitte melde dich erneut an.";

    private readonly List<NewsletterDeliveryRow> _deliveries = [];
    private int _newsletterId;
    private int _loadedPages;

    /// <summary>Gets the deliveries loaded so far, newest first.</summary>
    public IReadOnlyList<NewsletterDeliveryRow> Deliveries => _deliveries;

    /// <summary>Gets whether deliveries are being loaded.</summary>
    public bool IsLoadingDeliveries { get; private set; }

    /// <summary>Gets whether there are older deliveries.</summary>
    public bool HasMoreDeliveries { get; private set; }

    /// <summary>Gets why the deliveries could not be loaded, or <see langword="null"/>.</summary>
    public string? DeliveriesError { get; private set; }

    /// <summary>Gets the preview, or <see langword="null"/> if it has not been loaded.</summary>
    public NewsletterPreviewDto? Preview { get; private set; }

    /// <summary>Gets whether the preview is being loaded.</summary>
    public bool IsLoadingPreview { get; private set; }

    /// <summary>Gets why the preview could not be loaded, or <see langword="null"/>.</summary>
    public string? PreviewError { get; private set; }

    /// <summary>
    /// Shows the newsletter and loads the latest deliveries. The preview uses up a live search, so it is only loaded on
    /// request.
    /// </summary>
    /// <param name="newsletterId">The newsletter.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    public Task InitializeAsync(int newsletterId, CancellationToken cancellationToken = default)
    {
        _newsletterId = newsletterId;
        _deliveries.Clear();
        _loadedPages = 0;
        HasMoreDeliveries = false;
        Preview = null;
        PreviewError = null;
        return LoadMoreDeliveriesAsync(cancellationToken);
    }

    /// <summary>
    /// Loads the next page of deliveries. After an error, it loads the same page again.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    public async Task LoadMoreDeliveriesAsync(CancellationToken cancellationToken = default)
    {
        if (IsLoadingDeliveries)
            return;

        IsLoadingDeliveries = true;
        DeliveriesError = null;
        try
        {
            int? userId = (await session.GetUserAsync(cancellationToken).ConfigureAwait(false))?.UserId;
            ApiResult<NewsletterDeliveryPageDto> result = userId is null
                ? ApiResult<NewsletterDeliveryPageDto>.Failure(SIGN_IN_AGAIN)
                : await newsletters.GetDeliveriesAsync(userId.Value, _newsletterId, _loadedPages + 1, PAGE_SIZE, cancellationToken)
                    .ConfigureAwait(false);
            if (!result.IsSuccess || result.Value is null)
            {
                DeliveriesError = result.ErrorMessage ?? "Die Versandhistorie konnte nicht geladen werden.";
                return;
            }

            _loadedPages++;
            _deliveries.AddRange(result.Value.Items.Select(delivery => NewsletterDeliveryRow.Create(delivery, timeProvider.LocalTimeZone)));
            HasMoreDeliveries = result.Value.HasNextPage;
        }
        finally
        {
            IsLoadingDeliveries = false;
        }
    }

    /// <summary>
    /// Loads what the saved newsletter would contain now.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    public async Task LoadPreviewAsync(CancellationToken cancellationToken = default)
    {
        if (IsLoadingPreview)
            return;

        IsLoadingPreview = true;
        PreviewError = null;
        try
        {
            int? userId = (await session.GetUserAsync(cancellationToken).ConfigureAwait(false))?.UserId;
            ApiResult<NewsletterPreviewDto> result = userId is null
                ? ApiResult<NewsletterPreviewDto>.Failure(SIGN_IN_AGAIN)
                : await newsletters.GetPreviewAsync(userId.Value, _newsletterId, cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess && result.Value is not null)
                Preview = result.Value;
            else
                PreviewError = result.ErrorMessage ?? "Die Vorschau konnte nicht geladen werden.";
        }
        finally
        {
            IsLoadingPreview = false;
        }
    }
}
