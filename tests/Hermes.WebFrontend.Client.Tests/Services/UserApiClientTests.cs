using System.Net;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Services;

/// <summary>
/// Unit tests verifying what <see cref="UserApiClient"/> sends to the API.
/// </summary>
public sealed class UserApiClientTests
{
    /// <summary>
    /// Tests that deleting the account sends the password (F12). It must be part of the body, because addresses are logged.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.NoContent, true)]
    [InlineData(HttpStatusCode.BadRequest, false)]
    public async Task DeleteAccountAsync_Should_SendPassword(HttpStatusCode status, bool isSuccessful)
    {
        // Arrange
        FakeWebsite website = new() { Respond = () => Task.FromResult(new HttpResponseMessage(status)) };
        UserApiClient sut = new(new HttpClient(website) { BaseAddress = new Uri("http://localhost/") });

        // Act
        ApiResult result = await sut.DeleteAccountAsync(42, "secret");

        // Assert
        Assert.Equal(isSuccessful, result.IsSuccess);
        Assert.Equal(["""POST /api/v1/users/42/deletions {"currentPassword":"secret"}"""], website.Requests);
    }
}
