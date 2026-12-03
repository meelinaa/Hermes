namespace Hermes.Application.DTOs.Authenticator;

/// <summary>
/// What the user needs to add Hermes to an authenticator app.
/// </summary>
/// <param name="Secret">The secret in Base32, for typing it in.</param>
/// <param name="Uri">The <c>otpauth://</c> address, for a QR code or a link on the phone.</param>
public sealed record AuthenticatorSetupDto(string Secret, string Uri);

/// <summary>
/// Whether two-factor sign-in is on.
/// </summary>
/// <param name="IsEnabled">Whether signing in needs a code.</param>
/// <param name="RecoveryCodesLeft">How many recovery codes have not been used.</param>
public sealed record AuthenticatorStatusDto(bool IsEnabled, int RecoveryCodesLeft);

/// <summary>
/// New recovery codes. Each one works once instead of a code from the app. They are only shown this one time.
/// </summary>
/// <param name="RecoveryCodes">The codes, e.g. "ABCD-EFGH-IJKL-MNOP".</param>
public sealed record RecoveryCodesDto(IReadOnlyList<string> RecoveryCodes);

/// <summary>
/// Starts the setup of an authenticator app.
/// </summary>
public sealed record AuthenticatorSetupRequestDto
{
    /// <summary>The password, because somebody else at an unlocked computer could otherwise lock the user out.</summary>
    public required string CurrentPassword { get; init; }
}

/// <summary>
/// The first code from the authenticator app, which turns on two-factor sign-in.
/// </summary>
public sealed record AuthenticatorCodeRequestDto
{
    /// <summary>The 6 digits from the app.</summary>
    public required string Code { get; init; }
}

/// <summary>
/// Confirms a change of two-factor sign-in with the password and a code.
/// </summary>
public sealed record AuthenticatorConfirmationRequestDto
{
    /// <summary>The password of the user.</summary>
    public required string CurrentPassword { get; init; }

    /// <summary>The code from the app or a recovery code.</summary>
    public required string Code { get; init; }
}
