namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>The password, which confirms the start of the setup.</summary>
/// <param name="CurrentPassword">The password of the user.</param>
public sealed record AuthenticatorSetupRequestDto(string CurrentPassword);
