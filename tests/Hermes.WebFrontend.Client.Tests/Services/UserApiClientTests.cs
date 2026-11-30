using System.Net;
using Hermes.WebFrontend.Client.ApiModels;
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
    /// Tests all other requests. The code is a text, so it keeps its leading zeros.
    /// </summary>
    [Fact]
    public async Task Client_Should_SendRequests()
    {
        // Arrange
        FakeWebsite website = new();
        website.Answer("{}");
        UserApiClient sut = new(website.Api);

        // Act
        await sut.GetUserProfileAsync(42);
        await sut.UpdateUserAsync(new UserProfileUpdateRequestDto { Id = 42, Name = "Erika", Email = "erika@example.test", NewPassword = "new" });
        await sut.SendEmailVerificationCodeAsync(42);
        await sut.ConfirmEmailVerificationCodeAsync(42, "012345");

        // Assert
        Assert.Equal(
            [
                "GET /api/v1/users/42",
                """PUT /api/v1/users/42 {"id":42,"name":"Erika","email":"erika@example.test","currentPassword":null,"newPassword":"new"}""",
                "POST /api/v1/users/42/email-verifications",
                """POST /api/v1/users/42/email-verifications/confirmations {"userId":42,"code":"012345"}""",
            ],
            website.Requests);
    }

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
        UserApiClient sut = new(website.Api);

        // Act
        ApiResult result = await sut.DeleteAccountAsync(42, "secret");

        // Assert
        Assert.Equal(isSuccessful, result.IsSuccess);
        Assert.Equal(["""POST /api/v1/users/42/deletions {"currentPassword":"secret"}"""], website.Requests);
    }
}
