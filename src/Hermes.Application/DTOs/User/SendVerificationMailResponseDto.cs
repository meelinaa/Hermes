namespace Hermes.Application.DTOs.User;

/// <summary>
/// Which user gets the verification mail, and at which address.
/// </summary>
public sealed record SendVerificationMailResponseDto(int UserId, string Email);
