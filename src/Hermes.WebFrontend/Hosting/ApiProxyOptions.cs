namespace Hermes.WebFrontend.Hosting;

/// <summary>
/// Settings for <see cref="ApiProxyExtensions"/>.
/// </summary>
public sealed class ApiProxyOptions
{
    /// <summary>
    /// The address where the website reaches the API. Only the website needs it, not the browser.
    /// </summary>
    public string? ApiBaseUrl { get; set; }
}
