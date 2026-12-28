namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>The password and a code, which confirm turning it off or new recovery codes.</summary>
/// <param name="CurrentPassword">The password of the user.</param>
/// <param name="Code">A code from the app or a recovery code.</param>
public sealed record AuthenticatorConfirmationRequestDto(string CurrentPassword, string Code);
