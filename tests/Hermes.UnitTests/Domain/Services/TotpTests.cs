using System.Text;
using Hermes.Domain.Services;
using Xunit;

namespace Hermes.UnitTests.Domain.Services;

/// <summary>
/// Codes of authenticator apps (<see cref="Totp"/>), with the test values of RFC 6238.
/// </summary>
public sealed class TotpTests
{
    /// <summary>The secret of the test values in RFC 6238, appendix B (SHA-1).</summary>
    private static readonly byte[] RfcSecret = Encoding.ASCII.GetBytes("12345678901234567890");

    /// <summary>
    /// The last 6 digits of the 8-digit codes in RFC 6238, appendix B, including one with leading zeros.
    /// </summary>
    [Theory]
    [InlineData(59L, "287082")]
    [InlineData(1111111109L, "081804")]
    [InlineData(1111111111L, "050471")]
    [InlineData(1234567890L, "005924")]
    [InlineData(2000000000L, "279037")]
    [InlineData(20000000000L, "353130")]
    public void ComputeCode_Should_MatchRfc6238(long unixSeconds, string expected)
    {
        DateTime time = DateTime.UnixEpoch.AddSeconds(unixSeconds);

        Assert.Equal(expected, Totp.ComputeCode(RfcSecret, Totp.GetTimeStep(time)));
    }

    [Theory]
    [InlineData(0L, 0L)]
    [InlineData(29L, 0L)]
    [InlineData(30L, 1L)]
    [InlineData(59L, 1L)]
    [InlineData(1111111109L, 37037036L)]
    public void GetTimeStep_Should_CountPeriodsOf30Seconds(long unixSeconds, long expected) =>
        Assert.Equal(expected, Totp.GetTimeStep(DateTime.UnixEpoch.AddSeconds(unixSeconds)));

    /// <summary>
    /// The code of the current period works, and so do those of the periods before and after it, because clocks and typing
    /// are not exact. Older and newer ones do not.
    /// </summary>
    [Theory]
    [InlineData(-2, false)]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void FindTimeStep_Should_AcceptOnePeriodOfDrift(int periods, bool accepted)
    {
        DateTime now = new(2026, 12, 3, 12, 0, 10, DateTimeKind.Utc);
        long step = Totp.GetTimeStep(now) + periods;

        long? found = Totp.FindTimeStep(RfcSecret, Totp.ComputeCode(RfcSecret, step), now, lastUsedTimeStep: null);

        Assert.Equal(accepted ? step : null, found);
    }

    /// <summary>
    /// A code that was already accepted, or an older one, does not work again. Somebody who saw it cannot use it.
    /// </summary>
    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public void FindTimeStep_Should_RejectUsedPeriods(int lastUsedOffset, bool accepted)
    {
        DateTime now = new(2026, 12, 3, 12, 0, 10, DateTimeKind.Utc);
        long step = Totp.GetTimeStep(now);

        long? found = Totp.FindTimeStep(RfcSecret, Totp.ComputeCode(RfcSecret, step), now, step + lastUsedOffset);

        Assert.Equal(accepted ? step : null, found);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12a456")]
    [InlineData("١٢٣٤٥٦")]
    public void FindTimeStep_Should_RejectCodesThatAreNotSixDigits(string code) =>
        Assert.Null(Totp.FindTimeStep(RfcSecret, code, DateTime.UtcNow, lastUsedTimeStep: null));

    [Fact]
    public void FindTimeStep_Should_RejectCodesOfAnotherSecret()
    {
        DateTime now = new(2026, 12, 3, 12, 0, 10, DateTimeKind.Utc);
        byte[] other = Encoding.ASCII.GetBytes("abcdefghijabcdefghij");

        Assert.Null(Totp.FindTimeStep(RfcSecret, Totp.ComputeCode(other, Totp.GetTimeStep(now)), now, lastUsedTimeStep: null));
    }
}
