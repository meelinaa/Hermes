namespace Hermes.Domain.Entities;

/// <summary>
/// Number of requests to the news API on one day, for one scope such as all requests or the live searches of one user.
/// </summary>
public class NewsApiUsage
{
    /// <summary>The day in UTC.</summary>
    public DateOnly Day { get; private set; }

    /// <summary>What is counted, e.g. <c>total</c> or <c>user:42</c>.</summary>
    public string Scope { get; private set; } = string.Empty;

    /// <summary>Number of requests so far.</summary>
    public int Requests { get; private set; }

    private NewsApiUsage() { }
}
