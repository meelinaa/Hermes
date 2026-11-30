using Hermes.Api.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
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
    /// Tests the longest allowed ID (64 characters) with all allowed special characters.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_Should_UseLongestAllowedId()
    {
        string id = "-_." + new string('a', 61);

        Assert.Equal(id, await GetIdAsync(id, "other"));
    }

    /// <summary>
    /// Tests that unusual IDs are replaced (L1). Anybody can send one, and it is stored in all log entries and jobs of the
    /// request. So it could fill the database or look like other log entries. An empty ID used to stay empty.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("a b")]
    [InlineData("a\nb")]
    [InlineData("a/b")]
    [InlineData("<script>")]
    [InlineData("ä")]
    [InlineData("12345678901234567890123456789012345678901234567890123456789012345")]
    public async Task InvokeAsync_Should_ReplaceUnusualIds(string id)
    {
        Assert.True(Guid.TryParse(await GetIdAsync(id, id), out _));
        Assert.Equal("req-id-789", await GetIdAsync(id, "req-id-789"));
    }

    /// <summary>
    /// Tests that several IDs are replaced as well, because it is not clear which one is meant.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_Should_ReplaceSeveralIds()
    {
        Assert.True(Guid.TryParse(await GetIdAsync(new StringValues(["first", "second"]), default), out _));
    }

    private static async Task<string?> GetIdAsync(StringValues correlationId, StringValues requestId)
    {
        DefaultHttpContext context = new();
        context.Request.Headers[CorrelationIdMiddleware.CORRELATION_ID_HEADER_NAME] = correlationId;
        context.Request.Headers[CorrelationIdMiddleware.REQUEST_ID_HEADER_NAME] = requestId;
        await new CorrelationIdMiddleware(_ => Task.CompletedTask).InvokeAsync(context);
        return (string?)context.Items[CorrelationIdMiddleware.HTTP_CONTEXT_ITEM_KEY];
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
