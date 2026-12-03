using Hermes.Domain.Services;
using Xunit;

namespace Hermes.UnitTests.Domain.Services;

/// <summary>
/// The time zone of a user (<see cref="UserTimeZone"/>).
/// </summary>
public sealed class UserTimeZoneTests
{
    private static readonly TimeZoneInfo Server = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    [Theory]
    [InlineData("Europe/Berlin")]
    [InlineData("America/New_York")]
    [InlineData("Asia/Kolkata")]
    [InlineData("UTC")]
    public void TryFind_Should_AcceptIanaNames(string timeZoneId)
    {
        Assert.True(UserTimeZone.TryFind(timeZoneId, out TimeZoneInfo? zone));
        Assert.Equal(timeZoneId, zone.Id);
    }

    /// <summary>
    /// Browsers and Linux only know IANA names. On Windows, .NET would also find Windows names, which must not be stored.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("W. Europe Standard Time")]
    [InlineData("Europe/Atlantis")]
    [InlineData(" Europe/Berlin")]
    [InlineData("Europe/Berlin/Europe/Berlin/Europe/Berlin/Europe/Berlin/Europe/Berlin")]
    public void TryFind_Should_RejectOtherNames(string? timeZoneId) =>
        Assert.False(UserTimeZone.TryFind(timeZoneId, out _));

    [Theory]
    [InlineData("America/New_York", "America/New_York")]
    [InlineData(null, "Europe/Berlin")]
    [InlineData("Europe/Atlantis", "Europe/Berlin")]
    public void Resolve_Should_UseTimeZoneOfServer_When_UserHasNone(string? timeZoneId, string expected) =>
        Assert.Equal(expected, UserTimeZone.Resolve(timeZoneId, Server).Id);
}
