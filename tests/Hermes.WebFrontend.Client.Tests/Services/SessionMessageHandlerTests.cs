using System.Net;
using System.Net.Http.Json;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Services;

/// <summary>
/// Unit tests verifying what <see cref="SessionMessageHandler"/> does if the API rejects the access token (F7).
/// </summary>
public sealed class SessionMessageHandlerTests
{
    private readonly FakeWebsite _website = new(FakeWebsite.Erika);

    /// <summary>Returns the status codes one after the other and remembers the bodies.</summary>
    private sealed class FakeApi(params HttpStatusCode[] responses) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(responses[Bodies.Count - 1]);
        }
    }

    private async Task<HttpStatusCode> SendAsync(FakeApi api)
    {
        using HttpClient http = new(new SessionMessageHandler(_website.Session) { InnerHandler = api });
        using HttpResponseMessage response = await http.PostAsJsonAsync("http://localhost/api/v1/users", "body");
        return response.StatusCode;
    }

    /// <summary>
    /// Tests that the session is only renewed if the API rejects the access token.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task OtherResponses_Should_StayUnchanged(HttpStatusCode status)
    {
        // Arrange
        FakeApi api = new(status);

        // Act
        HttpStatusCode result = await SendAsync(api);

        // Assert
        Assert.Equal((status, 1, 0), (result, api.Bodies.Count, _website.Requests.Count));
    }

    /// <summary>
    /// Tests that the same request is sent again with a new token, so the user does not notice anything.
    /// </summary>
    [Fact]
    public async Task Request_Should_BeSentAgain_When_SessionIsRenewed()
    {
        // Arrange
        FakeApi api = new(HttpStatusCode.Unauthorized, HttpStatusCode.Created);

        // Act
        HttpStatusCode result = await SendAsync(api);

        // Assert
        Assert.Equal(HttpStatusCode.Created, result);
        Assert.Equal(["\"body\"", "\"body\""], api.Bodies);
        Assert.Equal(["POST /session/renew"], _website.Requests);
        Assert.Equal(FakeWebsite.Erika, _website.User);
    }

    /// <summary>
    /// Tests that the request is not sent again without a new token. An outage does not sign the user out (F22).
    /// </summary>
    [Theory]
    [InlineData("NoContent", false)]
    [InlineData("ServiceUnavailable", true)]
    public async Task Request_Should_NotBeSentAgain_When_SessionIsNotRenewed(string response, bool expectedSignedIn)
    {
        // Arrange
        await _website.Session.GetUserAsync();
        _website.Fail(response);
        FakeApi api = new(HttpStatusCode.Unauthorized);

        // Act
        HttpStatusCode result = await SendAsync(api);

        // Assert
        Assert.Equal((HttpStatusCode.Unauthorized, 1), (result, api.Bodies.Count));
        Assert.Equal(["GET /session", "POST /session/renew"], _website.Requests);
        Assert.Equal(expectedSignedIn, await _website.Session.GetUserAsync() is not null);
    }

    /// <summary>
    /// Tests that the session ends if the API even rejects the new token. Otherwise, the user would only see errors.
    /// </summary>
    [Fact]
    public async Task Session_Should_End_When_NewTokenIsRejectedToo()
    {
        // Arrange
        FakeApi api = new(HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized);

        // Act
        HttpStatusCode result = await SendAsync(api);

        // Assert
        Assert.Equal((HttpStatusCode.Unauthorized, 2), (result, api.Bodies.Count));
        Assert.Equal(["POST /session/renew", "DELETE /session"], _website.Requests);
        Assert.Null(await _website.Session.GetUserAsync());
    }
}
