using Hermes.Api.Middleware;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Hermes.UnitTests.Api.Middleware;

/// <summary>
/// Contains unit tests for <see cref="CorrelationIdMiddleware"/>, testing correlation tracking.
/// </summary>
public sealed class CorrelationIdMiddlewareTests
{
    /// <summary>
    /// Tests that existing X-Correlation-Id headers in incoming requests are preserved and attached to context items.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_Should_UseExistingCorrelationIdHeader_WhenPresent()
    {
        // Arrange
        DefaultHttpContext context = new();
        context.Request.Headers[CorrelationIdMiddleware.CORRELATION_ID_HEADER_NAME] = "custom-corr-id-123";

        bool nextInvoked = false;
        CorrelationIdMiddleware middleware = new(ctx =>
        {
            nextInvoked = true;
            return Task.CompletedTask;
        });

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        Assert.True(nextInvoked);
        Assert.Equal("custom-corr-id-123", context.Items[CorrelationIdMiddleware.HTTP_CONTEXT_ITEM_KEY]);
    }

    /// <summary>
    /// Tests that X-Request-Id is used as fallback when X-Correlation-Id is missing.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_Should_UseRequestIdHeader_WhenCorrelationIdMissing()
    {
        // Arrange
        DefaultHttpContext context = new();
        context.Request.Headers[CorrelationIdMiddleware.REQUEST_ID_HEADER_NAME] = "req-id-789";

        CorrelationIdMiddleware middleware = new(_ => Task.CompletedTask);

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        Assert.Equal("req-id-789", context.Items[CorrelationIdMiddleware.HTTP_CONTEXT_ITEM_KEY]);
    }

    /// <summary>
    /// Tests that a new GUID correlation ID is generated when no headers are supplied.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_Should_GenerateNewGuid_WhenNoHeadersPresent()
    {
        // Arrange
        DefaultHttpContext context = new();
        CorrelationIdMiddleware middleware = new(_ => Task.CompletedTask);

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        object? generated = context.Items[CorrelationIdMiddleware.HTTP_CONTEXT_ITEM_KEY];
        Assert.NotNull(generated);
        Assert.True(Guid.TryParse(generated.ToString(), out _));
    }
}
