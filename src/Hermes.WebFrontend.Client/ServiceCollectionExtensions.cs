using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Client.Services.Navigation;
using Hermes.WebFrontend.Client.Services.Notifications;
using Hermes.WebFrontend.Client.Services.Theme;
using Hermes.WebFrontend.Client.Services.User;
using Hermes.WebFrontend.Client.ViewModels;
using Microsoft.AspNetCore.Components.Authorization;

namespace Hermes.WebFrontend.Client;

/// <summary>
/// Service collection extension methods for registering frontend client services.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers all shared Hermes client services, view models, and HTTP clients in the dependency injection container.
    /// </summary>
    /// <param name="services">The service collection to add services to.</param>
    /// <param name="websiteAddress">The address of the website, which forwards the API requests.</param>
    /// <returns>The modified service collection.</returns>
    public static IServiceCollection AddHermesClientServices(this IServiceCollection services, Uri websiteAddress)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(websiteAddress);

        services.AddAuthorizationCore();
        services.AddSingleton<IToastNotificationService, ToastNotificationService>();
        services.AddScoped<IThemeService, ThemeService>();
        services.AddScoped<AuthenticationStateProvider, HermesAuthenticationStateProvider>();
        services.AddSingleton<UserProfileRefreshStore>();
        services.AddScoped<NewsSubscriptionApiClient>();
        services.AddScoped<INewsFeedApiClient, NewsFeedApiClient>();
        services.AddScoped<IAuthApiClient, AuthApiClient>();
        services.AddScoped<IUserApiClient, UserApiClient>();
        services.AddScoped<IAuthenticatorApiClient, AuthenticatorApiClient>();
        // These are new for each page, so nothing remains that the user entered, e.g. a password.
        services.AddTransient<LoginViewModel>();
        services.AddTransient<RegisterViewModel>();
        services.AddTransient<ForgotPasswordViewModel>();
        services.AddTransient<ResetPasswordViewModel>();
        services.AddTransient<NewsSubscriptionCardViewModel>();
        services.AddTransient<NewsletterActivityViewModel>();
        services.AddTransient<TimeZoneSettingsViewModel>();
        services.AddTransient<AuthenticatorSettingsViewModel>();
        services.AddScoped<UserSettingsViewModel>();
        services.AddScoped<NewsSettingsViewModel>();
        services.AddScoped<HomeViewModel>();
        services.AddScoped<LiveFeedViewModel>();
        services.AddScoped<NavigationMenu>();

        // Must be a singleton, because IHttpClientFactory creates message handlers in their own scope. Otherwise, they would
        // have another session, and the app would not notice when it ends.
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<UserSession>();
        services.AddTransient<SessionMessageHandler>();
        services.AddHttpClient(UserSession.HTTP_CLIENT_NAME, Configure);
        services.AddHttpClient<HermesApiClient>(Configure).AddHttpMessageHandler<SessionMessageHandler>();

        return services;

        void Configure(HttpClient client)
        {
            client.BaseAddress = websiteAddress;
            client.DefaultRequestHeaders.Add(AppHeader.NAME, AppHeader.VALUE);
        }
    }
}
