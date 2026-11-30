using Hermes.Worker.Filters.Hangfire;
using MySqlConnector;

namespace Hermes.IntegrationTests.Infrastructure;

/// <summary>
/// Tests with the real API that the log entries of a request and its jobs can be found with the same ID.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class CorrelationIdIntegrationTests(MySqlApiFixture fixture)
{
    /// <summary>
    /// Tests that the job for the verification mail has the ID of the request, under the name that the worker expects.
    /// </summary>
    [Fact]
    public async Task Job_has_the_id_of_its_request()
    {
        // Arrange
        string correlationId = $"test-{Guid.NewGuid():N}";
        using HttpClient client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Correlation-Id", correlationId);

        // Act
        await AuthIntegrationFlows.RegisterUserAsync(client);

        // Assert
        await using MySqlConnection connection = new(fixture.ConnectionString);
        await connection.OpenAsync();
        await using MySqlCommand command = connection.CreateCommand();
        command.CommandText = "SELECT Name FROM HangfireJobParameter WHERE Value = @value";
        command.Parameters.AddWithValue("@value", $"\"{correlationId}\"");
        Assert.Equal(CorrelationIdServerFilter.JOB_PARAMETER_NAME, await command.ExecuteScalarAsync());
    }
}
