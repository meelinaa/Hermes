using Hangfire;
using Hangfire.Client;
using Hangfire.Common;
using Hangfire.States;
using Hangfire.Storage;
using Hermes.Infrastructure.Adapters.Outbound.Messaging.Hangfire;
using Microsoft.AspNetCore.Http;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.Messaging.Hangfire;

public sealed class CorrelationIdClientFilterTests
{
    /// <summary>
    /// Tests that jobs get the correlation ID of the request, so all log entries can be found with it. Jobs without a
    /// request, e.g. from the scheduler, have none.
    /// </summary>
    [Theory]
    [InlineData(true, "id-1", "id-1")]
    [InlineData(true, " ", null)]
    [InlineData(true, null, null)]
    [InlineData(false, null, null)]
    public void OnCreating_Should_AddCorrelationIdOfRequest(bool hasRequest, string? correlationId, string? expected)
    {
        // Arrange
        DefaultHttpContext request = new();
        request.Items[CorrelationIdClientFilter.HTTP_CONTEXT_ITEM_KEY] = correlationId;
        HttpContextAccessor accessor = new() { HttpContext = hasRequest ? request : null };
        CreatingContext context = new(new CreateContext(
            Mock.Of<JobStorage>(), Mock.Of<IStorageConnection>(), Job.FromExpression(() => Console.WriteLine()), new EnqueuedState()));

        // Act
        new CorrelationIdClientFilter(accessor).OnCreating(context);

        // Assert
        Assert.Equal(expected, context.GetJobParameter<string>(CorrelationIdClientFilter.JOB_PARAMETER_NAME));
    }
}
