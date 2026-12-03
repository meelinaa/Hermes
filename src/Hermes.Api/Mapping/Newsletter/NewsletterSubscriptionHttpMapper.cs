using Hermes.Application.DTOs.NewsletterSubscription;
using Hermes.Domain.Entities;
using Hermes.Domain.Services;
using Hermes.Domain.ValueObjects;

namespace Hermes.Api.Mapping.Newsletter;

/// <summary>
/// Static mapper class converting newsletter subscription DTOs to domain entities and vice versa.
/// </summary>
internal static class NewsletterSubscriptionHttpMapper
{
    /// <summary>
    /// Converts a <see cref="CreateNewsletterSubscriptionRequestDto"/> DTO to a domain entity.
    /// </summary>
    /// <param name="dto">The creation request payload.</param>
    /// <param name="userId">The ID of the subscribing user.</param>
    /// <returns>The mapped <see cref="NewsletterSubscription"/> domain entity.</returns>
    public static NewsletterSubscription ToEntity(this CreateNewsletterSubscriptionRequestDto dto, UserId userId)
    {
        NewsletterSubscription news = NewsletterSubscription.CreateForUser(userId);
        news.UpdateFilters(dto.Keywords, dto.Category, dto.Languages, dto.Countries);
        if (dto.IsEnabled == false)
            news.Disable();

        // Use the domain value object to set the schedule
        var window = Hermes.Domain.ValueObjects.ScheduleWindow.EnsureForDigestScheduling(dto.SendOnWeekdays, dto.SendAtTimes);
        news.AssignDigestSchedule(window);

        return news;
    }

    /// <summary>
    /// Replaces the settings of a subscription. It only changes its state if the request says so.
    /// </summary>
    /// <param name="dto">The update request payload.</param>
    /// <param name="subscription">The existing subscription.</param>
    public static void ApplyTo(this UpdateNewsletterSubscriptionRequestDto dto, NewsletterSubscription subscription)
    {
        subscription.UpdateFilters(dto.Keywords, dto.Category, dto.Languages, dto.Countries);
        subscription.AssignDigestSchedule(ScheduleWindow.EnsureForDigestScheduling(dto.SendOnWeekdays, dto.SendAtTimes));
        if (dto.IsEnabled is { } isEnabled)
            subscription.SetEnabled(isEnabled);
    }

    /// <summary>
    /// Turns a subscription on or off.
    /// </summary>
    /// <param name="dto">The patch request payload.</param>
    /// <param name="subscription">The existing subscription.</param>
    public static void ApplyTo(this PatchNewsletterSubscriptionRequestDto dto, NewsletterSubscription subscription) =>
        subscription.SetEnabled(dto.IsEnabled);

    /// <summary>
    /// Converts a <see cref="NewsletterSubscription"/> domain entity to a response DTO.
    /// </summary>
    /// <param name="entity">The subscription domain entity.</param>
    /// <param name="timeZone">The time zone of the send times (<c>Newsletter:TimeZoneId</c>).</param>
    /// <param name="nowUtc">The current time.</param>
    /// <returns>The mapped <see cref="NewsletterSubscriptionResponseDto"/>.</returns>
    public static NewsletterSubscriptionResponseDto ToResponse(this NewsletterSubscription entity, TimeZoneInfo timeZone, DateTime nowUtc) =>
        new()
        {
            Id = entity.Id.Value,
            UserId = entity.UserId.Value,
            Keywords = entity.Keywords,
            Category = entity.Category,
            Languages = entity.Languages,
            Countries = entity.Countries,
            SendOnWeekdays = entity.SendOnWeekdays ?? [],
            SendAtTimes = entity.SendAtTimes ?? [],
            IsEnabled = entity.IsEnabled,
            // Computed from the schedule, like the worker does after each newsletter. The stored slot can be outdated, e.g.
            // while the subscription was paused.
            NextDeliveryUtc = entity.IsEnabled && entity.SendOnWeekdays is { Count: > 0 } && entity.SendAtTimes is { Count: > 0 }
                ? NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(entity.SendOnWeekdays, entity.SendAtTimes, timeZone, nowUtc)
                : null,
        };

    private static void SetEnabled(this NewsletterSubscription subscription, bool isEnabled)
    {
        if (isEnabled)
            subscription.Enable();
        else
            subscription.Disable();
    }
}
