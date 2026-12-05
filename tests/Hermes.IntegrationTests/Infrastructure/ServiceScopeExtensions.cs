namespace Hermes.IntegrationTests.Infrastructure;

/// <summary>
/// Runs test code with a service from a new DI scope, like a request does.
/// </summary>
internal static class ServiceScopeExtensions
{
    /// <summary>Runs the action with a service of a new scope, e.g. a repository.</summary>
    /// <param name="services">The services of the API or the worker.</param>
    /// <param name="action">Uses the service.</param>
    public static async Task<TResult> UseAsync<TService, TResult>(this IServiceProvider services, Func<TService, Task<TResult>> action)
        where TService : notnull
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TService>());
    }

    /// <summary>Runs the action with the database context of a new scope.</summary>
    /// <param name="services">The services of the API or the worker.</param>
    /// <param name="action">Uses the database.</param>
    public static Task<TResult> UseDatabaseAsync<TResult>(this IServiceProvider services, Func<HermesDbContext, Task<TResult>> action) =>
        services.UseAsync(action);

    /// <summary>Runs the action with the store of the verification mails of a new scope.</summary>
    /// <param name="services">The services of the API.</param>
    /// <param name="action">Uses the store.</param>
    public static Task<TResult> UseVerificationStoreAsync<TResult>(this IServiceProvider services, Func<IUserVerificationStore, Task<TResult>> action) =>
        services.UseAsync(action);
}
