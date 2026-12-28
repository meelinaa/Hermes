namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>Body for <c>PATCH /api/v1/users/{userId}/newsletter-subscriptions/{newsId}</c>.</summary>
public sealed record PatchNewsletterSubscriptionPayloadDto(bool IsEnabled);
