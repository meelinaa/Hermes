using Hermes.Domain.ValueObjects;

namespace Hermes.Application.DTOs.Login;

/// <summary>
/// A user whose password was correct.
/// </summary>
/// <param name="UserId">The user.</param>
/// <param name="Email">The user's email address.</param>
/// <param name="Name">The user's name.</param>
/// <param name="PasswordVersion">The version of the password that was checked. The session is only valid for this one.</param>
public sealed record LoginResultDto(UserId UserId, string Email, string Name, int PasswordVersion);
