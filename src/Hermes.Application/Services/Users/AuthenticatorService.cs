namespace Hermes.Application.Services.Users;

/// <summary>
/// Two-factor sign-in with an authenticator app (TOTP) and recovery codes. Each change is only saved if nothing else changed
/// the state in the meantime (see <see cref="IUserAuthenticatorStore.TryUpdateAsync"/>); otherwise it starts over. So a code
/// works only once, even if two sign-ins use it at the same moment, and every wrong code counts.
/// </summary>
public sealed class AuthenticatorService(
    IUserAuthenticatorStore store,
    IUserAuthStore authStore,
    IPasswordHasher passwordHasher,
    IAuthenticatorSecretProtector protector,
    TimeProvider timeProvider) : IAuthenticatorService
{
    /// <summary>Wrong codes in a row until codes are not checked for <see cref="LockDuration"/>.</summary>
    public const int MAX_FAILED_ATTEMPTS = 5;

    /// <summary>The name of Hermes in the authenticator app.</summary>
    public const string ISSUER = "Hermes";

    // Each attempt reads the state again. Another attempt is only needed if another request of the same user saved first,
    // so with N requests at the same moment, each one needs at most N attempts.
    private const int MAX_ATTEMPTS = 20;

    /// <summary>
    /// How long codes are not checked after <see cref="MAX_FAILED_ATTEMPTS"/> wrong ones. That allows 480 guesses a day, so
    /// guessing one of the three valid codes would take about two years on average.
    /// </summary>
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    /// <inheritdoc />
    public async Task<Result<AuthenticatorStatusDto>> GetStatusAsync(UserId userId, CancellationToken cancellationToken = default) =>
        await store.GetAsync(userId, cancellationToken) is { } state
            ? Result.Ok(new AuthenticatorStatusDto(state.IsEnabled, state.IsEnabled ? state.RecoveryCodeHashes.Count : 0))
            : Result.Fail(new UserNotFoundError(userId.Value));

    /// <inheritdoc />
    public async Task<Result<AuthenticatorSetupDto>> StartSetupAsync(UserId userId, string currentPassword, CancellationToken cancellationToken = default)
    {
        Result<User> user = await CheckPasswordAsync(userId, currentPassword, cancellationToken);
        if (user.IsFailed)
            return user.ToResult<AuthenticatorSetupDto>();

        byte[] secret = RandomNumberGenerator.GetBytes(Totp.SECRET_BYTES);
        string protectedSecret = protector.Protect(userId, secret);
        return await UpdateAsync<AuthenticatorSetupDto>(userId, state =>
        {
            if (state.IsEnabled)
                return new(Result.Fail<AuthenticatorSetupDto>(new AuthenticatorAlreadyEnabledError()), null);

            string encoded = Base32.Encode(secret);
            return new(Result.Ok(new AuthenticatorSetupDto(encoded, BuildUri(user.Value.Email.Value, encoded))), state with { PendingSecret = protectedSecret });
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<string>>> EnableAsync(UserId userId, string code, CancellationToken cancellationToken = default) =>
        UpdateAsync<IReadOnlyList<string>>(userId, state =>
        {
            if (state.IsEnabled)
                return new(Result.Fail<IReadOnlyList<string>>(new AuthenticatorAlreadyEnabledError()), null);
            if (state.PendingSecret is null || !protector.TryUnprotect(userId, state.PendingSecret, out byte[] secret))
                return new(Result.Fail<IReadOnlyList<string>>(new AuthenticatorNotEnabledError("Start the setup of the authenticator app first.")), null);

            // Not counted as a wrong code: whoever can set up the app could just as well start a new setup.
            if (Totp.FindTimeStep(secret, RemoveSpaces(code), Now, lastUsedTimeStep: null) is not { } timeStep)
                return new(Result.Fail<IReadOnlyList<string>>(new InvalidTwoFactorCodeError()), null);

            (IReadOnlyList<string> codes, IReadOnlyList<string> hashes) = RecoveryCodes.Create(userId);
            AuthenticatorState enabled = new(
                state.Version, state.PendingSecret, PendingSecret: null, timeStep, FailedAttempts: 0, LockedUntilUtc: null, hashes);
            return new(Result.Ok(codes), enabled);
        }, cancellationToken);

    /// <inheritdoc />
    public async Task<Result> DisableAsync(UserId userId, string currentPassword, string code, CancellationToken cancellationToken = default)
    {
        Result<User> user = await CheckPasswordAsync(userId, currentPassword, cancellationToken);
        if (user.IsFailed)
            return user.ToResult();

        Result<bool> disabled = await UpdateAsync<bool>(userId, state =>
        {
            (Result checkedCode, AuthenticatorState? next) = CheckCode(userId, state, code);
            return checkedCode.IsFailed || next is null
                ? new(checkedCode.ToResult<bool>(), next)
                : new(Result.Ok(true), new AuthenticatorState(state.Version, null, null, null, 0, null, []));
        }, cancellationToken);
        return disabled.ToResult();
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<string>>> ReplaceRecoveryCodesAsync(
        UserId userId, string currentPassword, string code, CancellationToken cancellationToken = default)
    {
        Result<User> user = await CheckPasswordAsync(userId, currentPassword, cancellationToken);
        if (user.IsFailed)
            return user.ToResult<IReadOnlyList<string>>();

        return await UpdateAsync<IReadOnlyList<string>>(userId, state =>
        {
            (Result checkedCode, AuthenticatorState? next) = CheckCode(userId, state, code);
            if (checkedCode.IsFailed || next is null)
                return new(checkedCode.ToResult<IReadOnlyList<string>>(), next);

            (IReadOnlyList<string> codes, IReadOnlyList<string> hashes) = RecoveryCodes.Create(userId);
            return new(Result.Ok(codes), next with { RecoveryCodeHashes = hashes });
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Result> CheckSignInCodeAsync(UserId userId, string? code, CancellationToken cancellationToken = default)
    {
        Result<bool> result = await UpdateAsync<bool>(userId, state =>
        {
            if (!state.IsEnabled)
                return new(Result.Ok(true), null);
            if (string.IsNullOrWhiteSpace(code))
                return new(Result.Fail<bool>(new TwoFactorRequiredError()), null);

            (Result checkedCode, AuthenticatorState? next) = CheckCode(userId, state, code);
            return new(checkedCode.IsFailed ? checkedCode.ToResult<bool>() : Result.Ok(true), next);
        }, cancellationToken);

        // The password was right, but the account was deleted at the same moment.
        return result.HasError<UserNotFoundError>() ? Result.Fail(new InvalidCredentialsError()) : result.ToResult();
    }

    /// <summary>
    /// Returns the address for authenticator apps (Key URI Format of Google Authenticator, which all apps support).
    /// </summary>
    /// <param name="email">The address of the user, which the app shows next to "Hermes".</param>
    /// <param name="secret">The secret in Base32.</param>
    public static string BuildUri(string email, string secret) =>
        $"otpauth://totp/{ISSUER}:{Uri.EscapeDataString(email)}?secret={secret}&issuer={ISSUER}"
        + $"&algorithm=SHA1&digits={Totp.DIGITS}&period={Totp.PERIOD_SECONDS}";

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Checks a code from the app or a recovery code. Any result changes the state: a right code cannot be used again, and a
    /// wrong one counts. After <see cref="MAX_FAILED_ATTEMPTS"/> wrong codes, codes are not checked for a while.
    /// </summary>
    /// <returns>The result, and the state to save, or <see langword="null"/> if nothing changes.</returns>
    private (Result Result, AuthenticatorState? Next) CheckCode(UserId userId, AuthenticatorState state, string code)
    {
        if (!state.IsEnabled)
            return (Result.Fail(new AuthenticatorNotEnabledError("Two-factor sign-in is off.")), null);

        DateTime now = Now;
        if (state.LockedUntilUtc > now)
            return (Result.Fail(new TwoFactorLockedError(state.LockedUntilUtc.Value - now)), null);

        AuthenticatorState accepted = state with { FailedAttempts = 0, LockedUntilUtc = null };
        string digits = RemoveSpaces(code);

        // A secret that cannot be decrypted any more, e.g. after a new key, works like a wrong code. Recovery codes still work.
        if (protector.TryUnprotect(userId, state.Secret!, out byte[] secret)
            && Totp.FindTimeStep(secret, digits, now, state.LastTimeStep) is { } timeStep)
        {
            return (Result.Ok(), accepted with { LastTimeStep = timeStep });
        }

        if (RecoveryCodes.Normalize(code) is { } recoveryCode)
        {
            string hash = RecoveryCodes.Hash(userId, recoveryCode);
            if (state.RecoveryCodeHashes.Contains(hash))
                return (Result.Ok(), accepted with { RecoveryCodeHashes = [.. state.RecoveryCodeHashes.Where(stored => stored != hash)] });
        }

        int failedAttempts = state.FailedAttempts + 1;
        return failedAttempts < MAX_FAILED_ATTEMPTS
            ? (Result.Fail(new InvalidTwoFactorCodeError()), state with { FailedAttempts = failedAttempts })
            : (Result.Fail(new TwoFactorLockedError(LockDuration)), state with { FailedAttempts = 0, LockedUntilUtc = now + LockDuration });
    }

    /// <summary>
    /// Reads the state, decides, and saves the new state if there is one. If something else changed the state in the
    /// meantime, it starts over with the new state.
    /// </summary>
    private async Task<Result<T>> UpdateAsync<T>(
        UserId userId, Func<AuthenticatorState, Decision<T>> decide, CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < MAX_ATTEMPTS; attempt++)
        {
            if (await store.GetAsync(userId, cancellationToken) is not { } state)
                return Result.Fail(new UserNotFoundError(userId.Value));

            (Result<T> result, AuthenticatorState? next) = decide(state);
            if (next is null || await store.TryUpdateAsync(userId, state.Version, next, cancellationToken))
                return result;
        }

        throw new InvalidOperationException($"The two-factor sign-in of user {userId.Value} changed {MAX_ATTEMPTS} times in a row.");
    }

    private async Task<Result<User>> CheckPasswordAsync(UserId userId, string currentPassword, CancellationToken cancellationToken)
    {
        User? user = await authStore.GetUserEntityForAuthenticationByIdAsync(userId, cancellationToken);
        if (user is null)
            return Result.Fail(new UserNotFoundError(userId.Value));

        bool isPassword;
        try
        {
            isPassword = !string.IsNullOrEmpty(currentPassword) && passwordHasher.VerifyPassword(currentPassword, user.PasswordHash);
        }
        catch (Exception)
        {
            // Like signing in: a damaged hash is a wrong password.
            isPassword = false;
        }

        return isPassword ? Result.Ok(user) : Result.Fail(new InvalidCurrentPasswordError());
    }

    private static string RemoveSpaces(string? code) => new([.. (code ?? string.Empty).Where(character => !char.IsWhiteSpace(character))]);

    /// <summary>
    /// A decision about the state of the authenticator: the result for the caller, and the state to save, or
    /// <see langword="null"/> if nothing changes.
    /// </summary>
    private readonly record struct Decision<T>(Result<T> Result, AuthenticatorState? Next);
}
