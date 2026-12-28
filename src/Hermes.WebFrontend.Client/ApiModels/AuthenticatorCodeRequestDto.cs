namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>The first code from the app, which turns on two-factor sign-in.</summary>
/// <param name="Code">The 6 digits.</param>
public sealed record AuthenticatorCodeRequestDto(string Code);
