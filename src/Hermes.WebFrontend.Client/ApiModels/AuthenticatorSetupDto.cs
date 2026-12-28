namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>What the authenticator app needs (<c>POST users/{id}/authenticator/setups</c>).</summary>
/// <param name="Secret">The secret in Base32, for typing it in.</param>
/// <param name="Uri">The <c>otpauth://</c> address for the QR code.</param>
public sealed record AuthenticatorSetupDto(string Secret, string Uri);
