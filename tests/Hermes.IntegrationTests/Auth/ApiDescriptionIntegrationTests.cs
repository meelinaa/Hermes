using System.Net;
using System.Text.Json;
using Hermes.Api;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hermes.IntegrationTests.Auth;

/// <summary>
/// Tests who can read the API description (L12), and that other tests notice wrong descriptions (L41). Outside of
/// development, it used to be public except in production.
/// With "Production", the tests always set the needed values, because a local appsettings.Production.json, which Git
/// ignores, could change them.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class ApiDescriptionIntegrationTests(MySqlApiFixture fixture)
{
    private const string KEY_HEADER = "X-Hermes-Documentation-Key";
    private const string KEY = "documentation-key";
    private const string JSON = "application/json";
    private const string PROBLEM = "application/problem+json";

    /// <summary>
    /// Tests that the description is off outside of development, both by default and when it is turned off explicitly.
    /// </summary>
    [Theory]
    [InlineData("Staging", false)]
    [InlineData("Production", true)]
    public async Task Description_Should_BeOff_OutsideOfDevelopment(string environment, bool isTurnedOffExplicitly)
    {
        using WebApplicationFactory<ApiWebApplicationMarker> factory = isTurnedOffExplicitly
            ? CreateFactory(environment, ("OpenApi:MapInProduction", "false"))
            : CreateFactory(environment);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>
    /// Tests that the description needs the key when it is turned on. This also applies to another path, which used to
    /// turn off this protection. Without the key, the response is the same as if there were no description.
    /// </summary>
    [Theory]
    [InlineData("Production", "openapi/{documentName}.json", "/openapi/v1.json")]
    [InlineData("Staging", "docs/{documentName}.json", "/docs/v1.json")]
    public async Task Description_Should_NeedKey_When_TurnedOn(string environment, string routePattern, string path)
    {
        // Arrange
        using WebApplicationFactory<ApiWebApplicationMarker> factory = CreateFactory(
            environment, ("OpenApi:MapInProduction", "true"), ("OpenApi:DocumentationApiKey", KEY), ("OpenApi:RoutePattern", routePattern));
        using HttpClient client = factory.CreateClient();

        // Act & Assert
        foreach (string? key in new[] { null, "", "wrong", KEY + " ", KEY.ToUpperInvariant() })
            Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(key)).Status);

        (HttpStatusCode status, string body) = await GetAsync(KEY);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("Hermes API", JsonDocument.Parse(body).RootElement.GetProperty("info").GetProperty("title").GetString());

        async Task<(HttpStatusCode Status, string Body)> GetAsync(string? key)
        {
            using HttpRequestMessage request = new(HttpMethod.Get, path);
            if (key is not null)
                request.Headers.TryAddWithoutValidation(KEY_HEADER, key);
            using HttpResponseMessage response = await client.SendAsync(request);
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }
    }

    /// <summary>
    /// Tests that the API does not start if the description is turned on without a key. Otherwise, it would be public.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Api_Should_NotStart_When_DescriptionHasNoKey(string key)
    {
        using WebApplicationFactory<ApiWebApplicationMarker> factory = CreateFactory(
            "Production", ("OpenApi:MapInProduction", "true"), ("OpenApi:DocumentationApiKey", key));

        OptionsValidationException exception = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());

        Assert.Contains("OpenApi:DocumentationApiKey", exception.Message);
    }

    /// <summary>
    /// Tests that a test fails if a response does not match the description: the code, the format, a body, or its content.
    /// </summary>
    [Theory]
    [InlineData("POST /api/v1/users", 200, JSON, "{}", "only these codes are described: 201, 400")]
    [InlineData("POST /api/v1/users", 201, "text/html", "{}", "text/html instead of application/json")]
    [InlineData("POST /api/v1/users", 201, null, "", "no format instead of application/json")]
    [InlineData("POST /api/v1/users/1/deletions", 204, JSON, "{}", "the description contains no body")]
    [InlineData("POST /api/v1/users", 413, JSON, "{}", "application/json instead of application/problem+json")]
    [InlineData("POST /api/v1/users", 400, PROBLEM, """{"errors":{"Email":"wrong"}}""", "$.errors.Email is \"wrong\" instead of \"array\"")]
    [InlineData("GET /api/v1/users/1", 200, JSON, """{"userId":1.5}""", "$.userId is 1.5 instead of")]
    [InlineData("GET /api/v1/users/1", 200, JSON, """{"name":null}""", "$.name is null instead of \"string\"")]
    [InlineData("GET /api/v1/users/1", 200, JSON, """{"isEmailVerified":"yes"}""", "$.isEmailVerified is \"yes\" instead of \"boolean\"")]
    [InlineData("GET /api/v1/users/1", 200, JSON, """{"password":"secret"}""", "$.password is not described")]
    [InlineData("POST /api/v1/auth/refresh", 200, JSON, """{"success":true}""", "$.refreshToken is missing")]
    [InlineData("GET /api/v1/users/1/newsletter-subscriptions/2", 200, JSON, """{"sendOnWeekdays":["Monday","Montag"]}""", "$.sendOnWeekdays[1] is \"Montag\" instead of one of")]
    public async Task Test_Should_Fail_When_ResponseDoesNotMatchDescription(
        string endpoint, int status, string? contentType, string body, string expected)
    {
        // Arrange
        using WebApplicationFactory<ApiWebApplicationMarker> factory = fixture.Factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<IStartupFilter>(new FixedResponse(status, contentType, body))));
        using HttpClient client = factory.CreateClient();
        string[] parts = endpoint.Split(' ');
        using HttpRequestMessage request = new(new HttpMethod(parts[0]), parts[1]);

        // Act
        Exception? exception = await Record.ExceptionAsync(() => client.SendAsync(request));

        // Assert
        InvalidOperationException error = Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains($"{endpoint} ({status}): ", error.Message);
        Assert.Contains(expected, error.Message);
    }

    private sealed class FixedResponse(int status, string? contentType, string body) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Run(context =>
            {
                context.Response.StatusCode = status;
                context.Response.ContentType = contentType;
                return context.Response.WriteAsync(body);
            });
            next(app);
        };
    }

    private WebApplicationFactory<ApiWebApplicationMarker> CreateFactory(string environment, params (string Name, string Value)[] settings) =>
        fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            foreach ((string name, string value) in settings)
                builder.UseSetting(name, value);
        });
}
