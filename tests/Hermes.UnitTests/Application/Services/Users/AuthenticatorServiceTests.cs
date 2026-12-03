using FluentResults;
using Hermes.Application.DTOs.Authenticator;
using Hermes.Application.Errors;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Application.Services.Users;
using Hermes.Domain.Entities;
using Hermes.Domain.Services;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Application.Services.Users;

/// <summary>
/// Two-factor sign-in with an authenticator app and recovery codes (<see cref="AuthenticatorService"/>).
/// </summary>
public sealed class AuthenticatorServiceTests
{
    private const string PASSWORD = "right password";
    private static readonly UserId UserId = new(42);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 3, 12, 0, 10, TimeSpan.Zero));
    private readonly FakeStore _store = new();
    private readonly FakeProtector _protector = new();
    private readonly AuthenticatorService _sut;

    public AuthenticatorServiceTests()
    {
        Mock<IUserAuthStore> users = new();
        users.Setup(store => store.GetUserEntityForAuthenticationByIdAsync(UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User { Id = UserId, Name = "Erika", Email = Email.Parse("erika@example.test"), PasswordHash = "hash" });
        Mock<IPasswordHasher> hasher = new();
        hasher.Setup(passwords => passwords.VerifyPassword(PASSWORD, "hash")).Returns(true);
        _sut = new AuthenticatorService(_store, users.Object, hasher.Object, _protector, _time);
    }

    /// <summary>
    /// The setup needs the password. It returns a secret of 160 bits and the address for the QR code. Until the first code
    /// is confirmed, signing in still needs no code.
    /// </summary>
    [Fact]
    public async Task StartSetup_Should_ReturnSecretAndAddress_ButNotTurnOn()
    {
        // Act
        Result<AuthenticatorSetupDto> wrongPassword = await _sut.StartSetupAsync(UserId, "wrong");
        Result<AuthenticatorSetupDto> setup = await _sut.StartSetupAsync(UserId, PASSWORD);

        // Assert
        Assert.IsType<InvalidCurrentPasswordError>(Assert.Single(wrongPassword.Errors));
        Assert.Equal(Base32.Encode(_protector.LastSecret), setup.Value.Secret);
        Assert.Equal(32, setup.Value.Secret.Length);
        Assert.Equal(
            $"otpauth://totp/Hermes:erika%40example.test?secret={setup.Value.Secret}&issuer=Hermes&algorithm=SHA1&digits=6&period=30",
            setup.Value.Uri);
        Assert.True((await _sut.CheckSignInCodeAsync(UserId, code: null)).IsSuccess);
        Assert.False((await _sut.GetStatusAsync(UserId)).Value.IsEnabled);
    }

    /// <summary>
    /// The first right code turns on two-factor sign-in and returns 10 recovery codes. From then on, signing in needs a
    /// code. The code of the setup cannot be used for signing in, because somebody might have seen it.
    /// </summary>
    [Fact]
    public async Task Enable_Should_TurnOnWithFirstCode()
    {
        // Arrange
        await _sut.StartSetupAsync(UserId, PASSWORD);
        string code = CurrentCode();

        // Act
        Result<IReadOnlyList<string>> wrong = await _sut.EnableAsync(UserId, OtherCode(code));
        Result<IReadOnlyList<string>> enabled = await _sut.EnableAsync(UserId, code[..3] + " " + code[3..]);

        // Assert
        Assert.IsType<InvalidTwoFactorCodeError>(Assert.Single(wrong.Errors));
        Assert.Equal(RecoveryCodes.COUNT, enabled.Value.Count);
        Assert.Equal(new AuthenticatorStatusDto(true, RecoveryCodes.COUNT), (await _sut.GetStatusAsync(UserId)).Value);
        Assert.IsType<TwoFactorRequiredError>(Assert.Single((await _sut.CheckSignInCodeAsync(UserId, code: " ")).Errors));
        Assert.IsType<InvalidTwoFactorCodeError>(Assert.Single((await _sut.CheckSignInCodeAsync(UserId, code)).Errors));
        Assert.Null(_store.State!.PendingSecret);
    }

    [Fact]
    public async Task Enable_Should_NeedSetup_AndOnlyWorkOnce()
    {
        Assert.IsType<AuthenticatorNotEnabledError>(Assert.Single((await _sut.EnableAsync(UserId, "123456")).Errors));

        await EnableAsync();

        Assert.IsType<AuthenticatorAlreadyEnabledError>(Assert.Single((await _sut.EnableAsync(UserId, CurrentCode())).Errors));
        Assert.IsType<AuthenticatorAlreadyEnabledError>(Assert.Single((await _sut.StartSetupAsync(UserId, PASSWORD)).Errors));
    }

    /// <summary>
    /// A code works once. The code of the next period works as well, but then the older one does not any more.
    /// </summary>
    [Fact]
    public async Task SignIn_Should_AcceptEachCodeOnce()
    {
        // Arrange
        await EnableAsync();
        _time.Advance(TimeSpan.FromSeconds(30));
        string code = CurrentCode();

        // Act & Assert
        Assert.True((await _sut.CheckSignInCodeAsync(UserId, code)).IsSuccess);
        Assert.IsType<InvalidTwoFactorCodeError>(Assert.Single((await _sut.CheckSignInCodeAsync(UserId, code)).Errors));
        string next = CurrentCode(periods: 1);
        Assert.True((await _sut.CheckSignInCodeAsync(UserId, next)).IsSuccess);
        Assert.IsType<InvalidTwoFactorCodeError>(Assert.Single((await _sut.CheckSignInCodeAsync(UserId, CurrentCode())).Errors));
    }

    /// <summary>
    /// Each recovery code works once, also with small letters and without dashes. Codes of another user do not work.
    /// </summary>
    [Fact]
    public async Task SignIn_Should_AcceptEachRecoveryCodeOnce()
    {
        // Arrange
        IReadOnlyList<string> codes = await EnableAsync();

        // Act & Assert
        Assert.True((await _sut.CheckSignInCodeAsync(UserId, codes[3].ToLowerInvariant().Replace("-", ""))).IsSuccess);
        Assert.IsType<InvalidTwoFactorCodeError>(Assert.Single((await _sut.CheckSignInCodeAsync(UserId, codes[3])).Errors));
        Assert.Equal(RecoveryCodes.COUNT - 1, (await _sut.GetStatusAsync(UserId)).Value.RecoveryCodesLeft);
        (IReadOnlyList<string> otherCodes, _) = RecoveryCodes.Create(new UserId(7));
        Assert.IsType<InvalidTwoFactorCodeError>(Assert.Single((await _sut.CheckSignInCodeAsync(UserId, otherCodes[0])).Errors));
    }

    /// <summary>
    /// After 5 wrong codes in a row, no code is checked for 15 minutes, not even the right one. After that, the count starts
    /// again. A right code also starts it again.
    /// </summary>
    [Fact]
    public async Task SignIn_Should_BlockCodes_AfterFiveWrongOnes()
    {
        // Arrange
        await EnableAsync();
        _time.Advance(TimeSpan.FromMinutes(1));

        // Act & Assert
        for (int attempt = 1; attempt < AuthenticatorService.MAX_FAILED_ATTEMPTS; attempt++)
            Assert.IsType<InvalidTwoFactorCodeError>(Assert.Single((await _sut.CheckSignInCodeAsync(UserId, OtherCode(CurrentCode()))).Errors));
        TwoFactorLockedError locked = Assert.IsType<TwoFactorLockedError>(
            Assert.Single((await _sut.CheckSignInCodeAsync(UserId, OtherCode(CurrentCode()))).Errors));
        Assert.Equal(TimeSpan.FromMinutes(15), locked.RetryAfter);

        _time.Advance(TimeSpan.FromMinutes(14));
        TwoFactorLockedError stillLocked = Assert.IsType<TwoFactorLockedError>(
            Assert.Single((await _sut.CheckSignInCodeAsync(UserId, CurrentCode())).Errors));
        Assert.Equal(TimeSpan.FromMinutes(1), stillLocked.RetryAfter);

        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.True((await _sut.CheckSignInCodeAsync(UserId, CurrentCode())).IsSuccess);
        for (int attempt = 1; attempt < AuthenticatorService.MAX_FAILED_ATTEMPTS; attempt++)
            Assert.IsType<InvalidTwoFactorCodeError>(Assert.Single((await _sut.CheckSignInCodeAsync(UserId, OtherCode(CurrentCode()))).Errors));
        _time.Advance(TimeSpan.FromSeconds(30));
        Assert.True((await _sut.CheckSignInCodeAsync(UserId, CurrentCode())).IsSuccess);
        Assert.Equal(0, _store.State!.FailedAttempts);
    }

    /// <summary>
    /// Two sign-ins with the same code at the same moment: the other one is saved first, so this one reads the state again
    /// and is rejected. Without the version, both would succeed.
    /// </summary>
    [Fact]
    public async Task SignIn_Should_RejectCode_ThatAnotherSignInUsedAtTheSameMoment()
    {
        // Arrange
        await EnableAsync();
        _time.Advance(TimeSpan.FromSeconds(30));
        string code = CurrentCode();
        _store.BeforeNextUpdate = () => _store.State = _store.State! with
        {
            Version = _store.State.Version + 1,
            LastTimeStep = Totp.GetTimeStep(_time.GetUtcNow().UtcDateTime),
        };

        // Act
        Result result = await _sut.CheckSignInCodeAsync(UserId, code);

        // Assert
        Assert.IsType<InvalidTwoFactorCodeError>(Assert.Single(result.Errors));
        Assert.Equal(1, _store.State!.FailedAttempts);
    }

    /// <summary>
    /// If the key changed, the secret of the app cannot be decrypted. Its codes do not work, but recovery codes still do.
    /// </summary>
    [Fact]
    public async Task SignIn_Should_StillAcceptRecoveryCodes_When_SecretCannotBeDecrypted()
    {
        IReadOnlyList<string> codes = await EnableAsync();
        _time.Advance(TimeSpan.FromSeconds(30));
        _protector.IsKeyChanged = true;

        Assert.IsType<InvalidTwoFactorCodeError>(Assert.Single((await _sut.CheckSignInCodeAsync(UserId, CurrentCode())).Errors));
        Assert.True((await _sut.CheckSignInCodeAsync(UserId, codes[0])).IsSuccess);
    }

    /// <summary>
    /// Turning it off needs the password and a code. Afterwards, signing in needs no code, and the recovery codes are gone.
    /// </summary>
    [Fact]
    public async Task Disable_Should_NeedPasswordAndCode()
    {
        // Arrange
        IReadOnlyList<string> codes = await EnableAsync();

        // Act & Assert
        Assert.IsType<InvalidCurrentPasswordError>(Assert.Single((await _sut.DisableAsync(UserId, "wrong", codes[0])).Errors));
        Assert.IsType<InvalidTwoFactorCodeError>(Assert.Single((await _sut.DisableAsync(UserId, PASSWORD, "000000")).Errors));
        Assert.True((await _sut.DisableAsync(UserId, PASSWORD, codes[0])).IsSuccess);

        Assert.Equal(new AuthenticatorStatusDto(false, 0), (await _sut.GetStatusAsync(UserId)).Value);
        Assert.True((await _sut.CheckSignInCodeAsync(UserId, code: null)).IsSuccess);
        AuthenticatorState state = _store.State!;
        Assert.Null(state.Secret);
        Assert.Null(state.PendingSecret);
        Assert.Null(state.LastTimeStep);
        Assert.Empty(state.RecoveryCodeHashes);
        Assert.IsType<AuthenticatorNotEnabledError>(Assert.Single((await _sut.DisableAsync(UserId, PASSWORD, codes[1])).Errors));
    }

    /// <summary>
    /// New recovery codes replace all old ones. The code that confirmed this cannot be used again.
    /// </summary>
    [Fact]
    public async Task ReplaceRecoveryCodes_Should_ReplaceAllOldOnes()
    {
        // Arrange
        IReadOnlyList<string> old = await EnableAsync();

        // Act
        Result<IReadOnlyList<string>> wrongPassword = await _sut.ReplaceRecoveryCodesAsync(UserId, "wrong", old[0]);
        Result<IReadOnlyList<string>> replaced = await _sut.ReplaceRecoveryCodesAsync(UserId, PASSWORD, old[0]);

        // Assert
        Assert.IsType<InvalidCurrentPasswordError>(Assert.Single(wrongPassword.Errors));
        Assert.Equal(RecoveryCodes.COUNT, replaced.Value.Count);
        Assert.Empty(replaced.Value.Intersect(old));
        Assert.IsType<InvalidTwoFactorCodeError>(Assert.Single((await _sut.CheckSignInCodeAsync(UserId, old[1])).Errors));
        Assert.True((await _sut.CheckSignInCodeAsync(UserId, replaced.Value[0])).IsSuccess);
        Assert.Equal(RecoveryCodes.COUNT - 1, (await _sut.GetStatusAsync(UserId)).Value.RecoveryCodesLeft);
    }

    /// <summary>
    /// If the account was deleted while signing in, the sign-in fails like with a wrong password.
    /// </summary>
    [Fact]
    public async Task SignIn_Should_Fail_When_AccountIsGone()
    {
        _store.State = null;

        Assert.IsType<InvalidCredentialsError>(Assert.Single((await _sut.CheckSignInCodeAsync(UserId, "123456")).Errors));
        Assert.IsType<UserNotFoundError>(Assert.Single((await _sut.GetStatusAsync(UserId)).Errors));
    }

    /// <summary>
    /// If other requests keep changing the state, the service gives up instead of trying forever. This only happens if
    /// more than 20 requests of the same user arrive at the same moment.
    /// </summary>
    [Fact]
    public async Task SignIn_Should_GiveUp_When_StateKeepsChanging()
    {
        await EnableAsync();
        int conflicts = 0;
        _store.KeepChanging = () => conflicts++;

        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.CheckSignInCodeAsync(UserId, "000000"));
        Assert.Equal(20, conflicts);
    }

    private async Task<IReadOnlyList<string>> EnableAsync()
    {
        Assert.True((await _sut.StartSetupAsync(UserId, PASSWORD)).IsSuccess);
        return (await _sut.EnableAsync(UserId, CurrentCode())).Value;
    }

    /// <summary>The code that the app shows now, or in some periods.</summary>
    private string CurrentCode(int periods = 0) =>
        Totp.ComputeCode(_protector.LastSecret, Totp.GetTimeStep(_time.GetUtcNow().UtcDateTime) + periods);

    /// <summary>A wrong code, which is no valid code of the periods around now either.</summary>
    private string OtherCode(string code)
    {
        long step = Totp.GetTimeStep(_time.GetUtcNow().UtcDateTime);
        string[] valid = [.. Enumerable.Range(-1, 3).Select(offset => Totp.ComputeCode(_protector.LastSecret, step + offset))];
        return Enumerable.Range(0, 1_000_000).Select(value => value.ToString("D6")).First(candidate => candidate != code && !valid.Contains(candidate));
    }

    /// <summary>
    /// Keeps the state in memory and saves it only if the version is still the same, like the database.
    /// </summary>
    private sealed class FakeStore : IUserAuthenticatorStore
    {
        public AuthenticatorState? State { get; set; } = new(0, null, null, null, 0, null, []);

        /// <summary>Runs once before the next update, e.g. to change the state like another request at the same moment.</summary>
        public Action? BeforeNextUpdate { get; set; }

        /// <summary>If set, every update fails, as if another request had always saved first.</summary>
        public Action? KeepChanging { get; set; }

        public ValueTask<AuthenticatorState?> GetAsync(UserId userId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(userId == UserId ? State : null);

        public ValueTask<bool> TryUpdateAsync(UserId userId, int expectedVersion, AuthenticatorState state, CancellationToken cancellationToken = default)
        {
            if (KeepChanging is not null)
            {
                KeepChanging();
                return ValueTask.FromResult(false);
            }

            Action? before = BeforeNextUpdate;
            BeforeNextUpdate = null;
            before?.Invoke();
            if (userId != UserId || State is null || State.Version != expectedVersion)
                return ValueTask.FromResult(false);

            State = state with { Version = expectedVersion + 1 };
            return ValueTask.FromResult(true);
        }
    }

    /// <summary>
    /// "Encrypts" by adding the user, and remembers the last secret, so the test can compute the codes of the app.
    /// </summary>
    private sealed class FakeProtector : IAuthenticatorSecretProtector
    {
        public byte[] LastSecret { get; private set; } = [];

        public bool IsKeyChanged { get; set; }

        public string Protect(UserId userId, ReadOnlySpan<byte> secret)
        {
            LastSecret = secret.ToArray();
            return $"{userId.Value}:{Convert.ToBase64String(secret)}";
        }

        public bool TryUnprotect(UserId userId, string protectedSecret, out byte[] secret)
        {
            secret = [];
            string prefix = $"{userId.Value}:";
            if (IsKeyChanged || !protectedSecret.StartsWith(prefix, StringComparison.Ordinal))
                return false;

            secret = Convert.FromBase64String(protectedSecret[prefix.Length..]);
            return true;
        }
    }
}
