using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using FluentValidation;
using FluentValidation.Results;
using Hermes.Api;
using Hermes.Api.Constants;
using Hermes.UnitTests.Api.Integration;
using Hermes.UnitTests.TestHelpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Hermes.UnitTests.Api;

/// <summary>
/// Compares the README and the examples with the real API (L26). They had become outdated without anybody noticing.
/// </summary>
[Collection(nameof(ApiHostCollection))]
public sealed class ApiDocumentationTests(InMemoryApiWebApplicationFactory factory) : IClassFixture<InMemoryApiWebApplicationFactory>
{
    private const string EXAMPLES = "docs/api/postman-examples";
    private const string INDEX = EXAMPLES + "/endpoints-index.json";

    private static readonly JsonSerializerOptions _web = new(JsonSerializerDefaults.Web);

    private static readonly string _readme = RepositoryFiles.Read("src", "Hermes.Api", "README.md");

    /// <summary>Set this variable to "true" and run the test to update the file after intended changes.</summary>
    private const string UPDATE_DESCRIPTION = "HERMES_UPDATE_API_DESCRIPTION";

    private static readonly JsonSerializerOptions _readable = new()
    {
        WriteIndented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly string[] _examples = [.. RepositoryFiles.Find("*.json", EXAMPLES).Except([INDEX])];

    public static TheoryData<string> Examples => [.. _examples];

    /// <summary>
    /// Tests that the table in the README contains exactly the endpoints of the API.
    /// </summary>
    [Fact]
    public void Readme_Should_ContainAllEndpoints()
    {
        MatchCollection rows = Regex.Matches(_readme, @"^\| `([A-Z]+)` +\| `([^`?]+)", RegexOptions.Multiline);

        Assert.Equal(
            GetEndpoints().Select(endpoint => $"{endpoint.Path} {endpoint.Method}"),
            rows.Select(row => $"{row.Groups[2].Value} {row.Groups[1].Value}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Tests that docs/api/openapi.json is the description that the API offers. So changes that affect clients are visible
    /// in the commit. The integration tests compare all responses with this file.
    /// </summary>
    [Fact]
    public async Task Description_Should_BeUpToDate()
    {
        // Arrange
        using WebApplicationFactory<ApiWebApplicationMarker> api = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("OpenApi:MapInProduction", "true");
            builder.UseSetting("OpenApi:DocumentationApiKey", "key");
            builder.UseSetting("Jwt:Issuer", "Hermes");
            builder.UseSetting("Jwt:Audience", "Hermes.Api");
        });
        using HttpClient client = api.CreateClient();
        client.DefaultRequestHeaders.Add("X-Hermes-Documentation-Key", "key");

        // Act: the address of the server is not part of the file
        JsonObject description = (await client.GetFromJsonAsync<JsonObject>("/openapi/v1.json"))!;
        description.Remove("servers");
        string json = description.ToJsonString(_readable) + "\n";
        if (Environment.GetEnvironmentVariable(UPDATE_DESCRIPTION) == "true")
            RepositoryFiles.Write(json, "docs", "api", "openapi.json");

        // Assert
        Assert.True(
            json == RepositoryFiles.Read("docs", "api", "openapi.json"),
            $"docs/api/openapi.json is outdated. If this is intended, set {UPDATE_DESCRIPTION} to \"true\" and run this test again.");
    }

    /// <summary>
    /// Tests that the README explains all problem types of the API, and that the app knows the same ones. Otherwise, it could
    /// only show a general message.
    /// </summary>
    [Fact]
    public void ProblemTypes_Should_BeInReadmeAndApp()
    {
        IEnumerable<string> types = typeof(HermesProblemTypeConstants).GetFields()
            .Select(field => (string)field.GetRawConstantValue()!)
            .Order(StringComparer.Ordinal);
        string app = RepositoryFiles.Read("src", "Hermes.WebFrontend.Client", "ApiModels", "HermesApiProblemTypeConstants.cs");

        Assert.Equal(types, FindProblemTypes(_readme));
        Assert.Equal(types, FindProblemTypes(app));
    }

    /// <summary>
    /// Tests that the index contains exactly the endpoints of the API, and each example once.
    /// </summary>
    [Fact]
    public void Index_Should_ContainAllEndpointsAndExamples()
    {
        List<IndexEntry> index = ReadIndex();

        Assert.Equal(
            GetEndpoints().Select(endpoint => $"{endpoint.Path} {endpoint.Method}"),
            index.Select(entry => $"{entry.Path} {entry.Method}").Order(StringComparer.Ordinal));
        Assert.Equal(_examples, index.Select(entry => $"{EXAMPLES}/{entry.Example}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Tests that the API would accept the example: its address, its parameters, and its body, which must also match the
    /// description. Unknown names are not allowed either, although the API would ignore them.
    /// </summary>
    [Theory]
    [MemberData(nameof(Examples))]
    public async Task Example_Should_BeValid(string path)
    {
        // Arrange
        Example example = JsonSerializer.Deserialize<Example>(RepositoryFiles.Read(path), _web)!;
        IndexEntry entry = Assert.Single(ReadIndex(), entry => $"{EXAMPLES}/{entry.Example}" == path);
        ApiEndpoint endpoint = Assert.Single(GetEndpoints(), endpoint => (endpoint.Method, endpoint.Path) == (entry.Method, entry.Path));
        ParameterDescriptor? body = endpoint.GetParameters(BindingSource.Body).SingleOrDefault();

        // Assert: address and parameters
        Assert.Equal(endpoint.Method, example.Method);
        Assert.Matches($"^{Regex.Replace(endpoint.Path, "{[a-zA-Z]+}", "[0-9]+")}$", example.Url.AbsolutePath);
        Assert.Subset(
            endpoint.GetParameters(BindingSource.Query).Select(parameter => parameter.BindingInfo!.BinderModelName ?? parameter.Name).ToHashSet(),
            QueryHelpers.ParseQuery(example.Url.Query).Keys.ToHashSet());

        // Assert: body
        Assert.Equal(body is not null, example.Body is not null);
        if (body is null)
            return;

        Assert.Empty(new ApiDescription().CompareRequest(example.Method, example.Url.AbsolutePath, example.Body!.Value.GetRawText()));
        JsonSerializerOptions options = new(factory.Services.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
        object request = example.Body!.Value.Deserialize(body.ParameterType, options)!;
        using IServiceScope scope = factory.Services.CreateScope();
        if (scope.ServiceProvider.GetService(typeof(IValidator<>).MakeGenericType(body.ParameterType)) is IValidator validator)
        {
            ValidationResult result = await validator.ValidateAsync(new ValidationContext<object>(request));
            Assert.True(result.IsValid, result.ToString());
        }
    }

    private static IEnumerable<string> FindProblemTypes(string text) =>
        Regex.Matches(text, "https://hermes.dev/problems/[a-z-]+").Select(type => type.Value).Order(StringComparer.Ordinal);

    private static List<IndexEntry> ReadIndex() => JsonSerializer.Deserialize<ExampleIndex>(RepositoryFiles.Read(INDEX), _web)!.Routes;

    /// <returns>The endpoints of all controllers, in alphabetical order.</returns>
    private List<ApiEndpoint> GetEndpoints()
    {
        IEnumerable<ApiEndpoint> endpoints =
            from endpoint in factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            let action = endpoint.Metadata.GetMetadata<ControllerActionDescriptor>()
            where action is not null
            from method in endpoint.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods
            select new ApiEndpoint(method, "/" + Regex.Replace(endpoint.RoutePattern.RawText!, ":[a-z]+}", "}"), action);

        return [.. endpoints.OrderBy(endpoint => $"{endpoint.Path} {endpoint.Method}", StringComparer.Ordinal)];
    }

    private sealed record ApiEndpoint(string Method, string Path, ControllerActionDescriptor Action)
    {
        public IEnumerable<ParameterDescriptor> GetParameters(BindingSource source) =>
            Action.Parameters.Where(parameter => parameter.BindingInfo?.BindingSource == source);
    }

    private sealed record ExampleIndex(List<IndexEntry> Routes);

    private sealed record IndexEntry(string Method, string Path, string Example);

    private sealed record Example(string Method, Uri Url, JsonElement? Body);
}
