namespace Hermes.Api.Hosting.DependencyInjection;

/// <summary>
/// Adds the controllers and the validation of their requests.
/// </summary>
public static class ControllerServiceCollectionExtensions
{
    /// <summary>
    /// Adds the controllers. <see cref="AutoValidationFilter"/> runs the validators before each action.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesControllers(this IServiceCollection services)
    {
        services.AddControllers(options => options.Filters.Add<AutoValidationFilter>())
            .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

        // The API description only uses these settings. Without this, it would contain numbers instead of names, e.g. for weekdays.
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

        return services.AddValidatorsFromAssemblyContaining<LoginRequestValidator>();
    }
}
