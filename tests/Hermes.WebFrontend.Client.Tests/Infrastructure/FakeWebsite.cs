using System.Net;
using System.Net.Http.Json;
using Hermes.WebFrontend.Client.Model;
using Hermes.WebFrontend.Client.Services.Auth;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Infrastructure;

/// <summary>
/// Fake website that knows who is signed in, like the cookies in the real one. Signing in and out is always successful by
/// default.
/// </summary>
public sealed class FakeWebsite : HttpMessageHandler, IHttpClientFactory
{
    /// <summary>Creates the website. Nobody is signed in without a user.</summary>
    public FakeWebsite(SessionUserDto? user = null)
    {
        User = user;
        Session = new UserSession(this, new NoWaitTimeProvider(Delays), NullLogger<UserSession>.Instance);
    }

    /// <summary>The user who signs in.</summary>
    public static SessionUserDto Erika { get; } = new(42, "Erika");

    /// <summary>Gets the session of the app that uses this website.</summary>
    public UserSession Session { get; }

    /// <summary>Gets or sets who is signed in.</summary>
    public SessionUserDto? User { get; set; }

    /// <summary>Gets or sets how the website responds instead, e.g. with an error.</summary>
    public Func<Task<HttpResponseMessage>>? Respond { get; set; }

    /// <summary>Gets all requests in order with their body, e.g. "GET /session".</summary>
    public List<string> Requests { get; } = [];

    /// <summary>Gets how long the session would have waited before trying again.</summary>
    public List<TimeSpan> Delays { get; } = [];

    public HttpClient CreateClient(string name)
    {
        Assert.Equal(UserSession.HTTP_CLIENT_NAME, name);
        return new HttpClient(this, disposeHandler: false) { BaseAddress = new Uri("http://localhost/") };
    }

    /// <summary>
    /// Lets the next requests fail, or all of them by default: "offline", "html" (e.g. a Wi-Fi login page), or a status code.
    /// </summary>
    public void Fail(string problem, int times = int.MaxValue) => Respond = () =>
    {
        if (--times == 0)
            Respond = null;

        return problem switch
        {
            "offline" => throw new HttpRequestException("Failed to fetch"),
            "html" => Task.FromResult(new HttpResponseMessage { Content = new StringContent("<html></html>") }),
            _ => Task.FromResult(new HttpResponseMessage(Enum.Parse<HttpStatusCode>(problem))),
        };
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string endpoint = $"{request.Method} {request.RequestUri!.AbsolutePath}";
        Requests.Add(request.Content is null ? endpoint : $"{endpoint} {await request.Content.ReadAsStringAsync(cancellationToken)}");
        if (Respond is not null)
            return await Respond();

        if (endpoint == "POST /session")
            User = Erika;
        else if (request.Method == HttpMethod.Delete)
            User = null;

        return User is null
            ? new HttpResponseMessage(HttpStatusCode.NoContent)
            : new HttpResponseMessage { Content = JsonContent.Create(User) };
    }

    /// <summary>Does not really wait, so the tests are fast.</summary>
    private sealed class NoWaitTimeProvider(List<TimeSpan> delays) : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            delays.Add(dueTime);
            return base.CreateTimer(callback, state, TimeSpan.Zero, period);
        }
    }
}
