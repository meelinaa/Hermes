namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>Whether two-factor sign-in is on (<c>GET users/{id}/authenticator</c>).</summary>
/// <param name="IsEnabled">Whether signing in needs a code.</param>
/// <param name="RecoveryCodesLeft">How many recovery codes have not been used.</param>
public sealed record AuthenticatorStatusDto(bool IsEnabled, int RecoveryCodesLeft);

/// <summary>What the authenticator app needs (<c>POST users/{id}/authenticator/setups</c>).</summary>
/// <param name="Secret">The secret in Base32, for typing it in.</param>
/// <param name="Uri">The <c>otpauth://</c> address for the QR code.</param>
public sealed record AuthenticatorSetupDto(string Secret, string Uri);

/// <summary>New recovery codes, which are only shown once.</summary>
/// <param name="RecoveryCodes">The codes, e.g. "ABCD-EFGH-IJKL-MNOP".</param>
public sealed record RecoveryCodesDto(IReadOnlyList<string> RecoveryCodes);

/// <summary>The password, which confirms the start of the setup.</summary>
/// <param name="CurrentPassword">The password of the user.</param>
public sealed record AuthenticatorSetupRequestDto(string CurrentPassword);

/// <summary>The first code from the app, which turns on two-factor sign-in.</summary>
/// <param name="Code">The 6 digits.</param>
public sealed record AuthenticatorCodeRequestDto(string Code);

/// <summary>The password and a code, which confirm turning it off or new recovery codes.</summary>
/// <param name="CurrentPassword">The password of the user.</param>
/// <param name="Code">A code from the app or a recovery code.</param>
public sealed record AuthenticatorConfirmationRequestDto(string CurrentPassword, string Code);
