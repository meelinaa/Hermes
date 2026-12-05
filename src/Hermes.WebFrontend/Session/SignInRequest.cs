namespace Hermes.WebFrontend.Session;

/// <summary>
/// The email address and the password for signing in, and the code for two-factor sign-in if the user has turned it on. The
/// API checks all of them.
/// </summary>
internal sealed record SignInRequest(string? Email, string? Password, string? TwoFactorCode = null);
