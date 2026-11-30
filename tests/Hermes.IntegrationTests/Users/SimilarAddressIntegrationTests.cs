using System.Net;
using Hermes.IntegrationTests.Auth;
using Hermes.IntegrationTests.Infrastructure;

namespace Hermes.IntegrationTests.Users;

/// <summary>
/// Tests with the real API that different addresses can belong to different users, even if they are very similar (L39).
/// By default, MySQL ignores accents, treats "ß" like "ss", and treats wide letters like normal ones.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class SimilarAddressIntegrationTests(MySqlApiFixture fixture)
{
    [Theory]
    [InlineData("info@muller", "info@müller")]
    [InlineData("info@strasse", "info@straße")]
    [InlineData("jose@", "josé@")]
    [InlineData("info@", "ｉnfo@")]
    public async Task Similar_addresses_belong_to_different_users(string first, string second)
    {
        // Arrange
        const string FIRST_PASSWORD = "First_Password_1#";
        const string SECOND_PASSWORD = "Second_Password_2#";
        string end = $"{Guid.NewGuid():N}.example";
        using HttpClient client = fixture.Factory.CreateClient();

        // Act
        HttpStatusCode firstResult = await RegisterAsync(client, first + end, FIRST_PASSWORD);
        HttpStatusCode secondResult = await RegisterAsync(client, second + end, SECOND_PASSWORD);

        // Assert
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (firstResult, secondResult));
        Assert.Equal(HttpStatusCode.OK, await LoginAsync(client, first + end, FIRST_PASSWORD));
        Assert.Equal(HttpStatusCode.OK, await LoginAsync(client, second + end, SECOND_PASSWORD));
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginAsync(client, second + end, FIRST_PASSWORD));
    }

    /// <summary>
    /// Tests that capital letters do not make an address different.
    /// </summary>
    [Fact]
    public async Task Same_address_with_capital_letters_belongs_to_the_same_user()
    {
        // Arrange
        string end = $"{Guid.NewGuid():N}.example";
        using HttpClient client = fixture.Factory.CreateClient();
        await RegisterAsync(client, "info@müller" + end, AuthIntegrationFlows.DEFAULT_PASSWORD);

        // Act
        HttpStatusCode second = await RegisterAsync(client, "INFO@MÜLLER" + end, AuthIntegrationFlows.DEFAULT_PASSWORD);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, second);
        Assert.Equal(HttpStatusCode.OK, await LoginAsync(client, "Info@Müller" + end, AuthIntegrationFlows.DEFAULT_PASSWORD));
    }

    private static async Task<HttpStatusCode> RegisterAsync(HttpClient client, string email, string password)
    {
        using HttpResponseMessage response = await AuthIntegrationFlows.RegisterResponseAsync(client, email, password);
        return response.StatusCode;
    }

    private static async Task<HttpStatusCode> LoginAsync(HttpClient client, string email, string password)
    {
        using HttpResponseMessage response = await AuthIntegrationFlows.LoginResponseAsync(client, email, password);
        return response.StatusCode;
    }
}
