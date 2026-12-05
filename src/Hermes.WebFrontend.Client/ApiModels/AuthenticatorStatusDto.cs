namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>Whether two-factor sign-in is on (<c>GET users/{id}/authenticator</c>).</summary>
/// <param name="IsEnabled">Whether signing in needs a code.</param>
/// <param name="RecoveryCodesLeft">How many recovery codes have not been used.</param>
public sealed record AuthenticatorStatusDto(bool IsEnabled, int RecoveryCodesLeft);
