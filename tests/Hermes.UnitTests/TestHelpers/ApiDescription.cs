using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hermes.UnitTests.TestHelpers;

/// <summary>
/// The description of the API in docs/api/openapi.json. Tests compare real responses and the documented requests with it.
/// </summary>
internal sealed class ApiDescription
{
    /// <summary>These errors are possible everywhere, so there is only one common entry for them ("default").</summary>
    private static readonly int[] _commonErrors = [413, 415, 500, 504];

    private readonly JsonElement _root = JsonElement.Parse(RepositoryFiles.Read("docs", "api", "openapi.json"));

    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The address, e.g. "/api/v1/users/1".</param>
    /// <param name="status">The status code.</param>
    /// <param name="contentType">The format, or <see langword="null"/> if there is no body.</param>
    /// <param name="body">The body.</param>
    /// <returns>The differences from the description. Addresses that it does not contain have none, e.g. health checks.</returns>
    public IReadOnlyList<string> CompareResponse(string method, string path, int status, string? contentType, string body)
    {
        if (FindOperation(method, path) is not { } operation)
            return [];

        JsonElement responses = operation.GetProperty("responses");
        string key = _commonErrors.Contains(status) ? "default" : status.ToString(CultureInfo.InvariantCulture);
        if (!responses.TryGetProperty(key, out JsonElement response))
            return [$"only these codes are described: {string.Join(", ", responses.EnumerateObject().Select(entry => entry.Name))}"];

        if (!response.TryGetProperty("content", out JsonElement formats))
            return body.Length == 0 ? [] : ["the description contains no body"];

        return CompareBody(formats, contentType?.Split(';')[0] ?? "no format", body);
    }

    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The address, e.g. "/api/v1/users/1".</param>
    /// <param name="body">The body as JSON.</param>
    /// <returns>The differences from the description.</returns>
    public IReadOnlyList<string> CompareRequest(string method, string path, string body) =>
        FindOperation(method, path) is { } operation
            ? CompareBody(operation.GetProperty("requestBody").GetProperty("content"), "application/json", body)
            : [$"{method} {path} is not described"];

    /// <summary>
    /// Finds an endpoint. All values in addresses are numbers, so other addresses are unknown to the API.
    /// </summary>
    private JsonElement? FindOperation(string method, string path) =>
        _root.GetProperty("paths").EnumerateObject()
            .Where(entry => Regex.IsMatch(path, $"^{Regex.Replace(entry.Name, "{[a-zA-Z]+}", "-?[0-9]+")}$"))
            .SelectMany(entry => entry.Value.EnumerateObject())
            .Where(entry => entry.Name.Equals(method, StringComparison.OrdinalIgnoreCase))
            .Select(entry => (JsonElement?)entry.Value)
            .SingleOrDefault();

    private IReadOnlyList<string> CompareBody(JsonElement formats, string format, string body)
    {
        if (!formats.TryGetProperty(format, out JsonElement content))
            return [$"{format} instead of {string.Join(" or ", formats.EnumerateObject().Select(entry => entry.Name))}"];

        return [.. Compare(JsonElement.Parse(body), content.GetProperty("schema"), "$")];
    }

    /// <summary>
    /// Compares a JSON value with a schema. This only supports what the description contains.
    /// </summary>
    private IEnumerable<string> Compare(JsonElement value, JsonElement schema, string path)
    {
        if (schema.TryGetProperty("$ref", out JsonElement reference))
            schema = _root.GetProperty("components").GetProperty("schemas").GetProperty(reference.GetString()!.Split('/')[^1]);

        if (schema.TryGetProperty("oneOf", out JsonElement schemas))
        {
            return schemas.EnumerateArray().Any(option => !Compare(value, option, path).Any())
                ? []
                : [$"{path} is {value.GetRawText()}, which none of the options allow"];
        }

        if (schema.TryGetProperty("type", out JsonElement types) && !IsAllowed(value, types))
            return [$"{path} is {value.GetRawText()} instead of {types.GetRawText()}"];

        if (schema.TryGetProperty("enum", out JsonElement values) && !values.EnumerateArray().Any(allowed => JsonElement.DeepEquals(allowed, value)))
            return [$"{path} is {value.GetRawText()} instead of one of {values.GetRawText()}"];

        return value.ValueKind switch
        {
            JsonValueKind.Object => CompareProperties(value, schema, path),
            JsonValueKind.Array => value.EnumerateArray().SelectMany((item, i) => Compare(item, schema.GetProperty("items"), $"{path}[{i}]")),
            _ => []
        };
    }

    private IEnumerable<string> CompareProperties(JsonElement value, JsonElement schema, string path)
    {
        if (schema.TryGetProperty("required", out JsonElement required))
        {
            foreach (JsonElement name in required.EnumerateArray().Where(name => !value.TryGetProperty(name.GetString()!, out _)))
                yield return $"{path}.{name} is missing";
        }

        foreach (JsonProperty property in value.EnumerateObject())
        {
            string propertyPath = $"{path}.{property.Name}";
            if ((schema.TryGetProperty("properties", out JsonElement properties) && properties.TryGetProperty(property.Name, out JsonElement propertySchema))
                || schema.TryGetProperty("additionalProperties", out propertySchema))
            {
                foreach (string difference in Compare(property.Value, propertySchema, propertyPath))
                    yield return difference;
            }
            else
            {
                yield return $"{propertyPath} is not described";
            }
        }
    }

    private static bool IsAllowed(JsonElement value, JsonElement types)
    {
        string[] allowed = types.ValueKind == JsonValueKind.Array
            ? [.. types.EnumerateArray().Select(type => type.GetString()!)]
            : [types.GetString()!];
        return value.ValueKind switch
        {
            JsonValueKind.Null => allowed.Contains("null"),
            JsonValueKind.True or JsonValueKind.False => allowed.Contains("boolean"),
            JsonValueKind.Number => allowed.Contains("number") || (allowed.Contains("integer") && value.TryGetInt64(out _)),
            JsonValueKind.String => allowed.Contains("string"),
            JsonValueKind.Array => allowed.Contains("array"),
            _ => allowed.Contains("object")
        };
    }
}
