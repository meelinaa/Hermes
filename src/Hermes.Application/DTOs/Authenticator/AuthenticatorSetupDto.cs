namespace Hermes.Application.DTOs.Authenticator;

/// <summary>
/// What the user needs to add Hermes to an authenticator app.
/// </summary>
/// <param name="Secret">The secret in Base32, for typing it in.</param>
/// <param name="Uri">The <c>otpauth://</c> address, for a QR code or a link on the phone.</param>
public sealed record AuthenticatorSetupDto(string Secret, string Uri);
