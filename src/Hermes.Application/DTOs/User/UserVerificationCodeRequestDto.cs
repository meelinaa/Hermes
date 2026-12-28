namespace Hermes.Application.DTOs.User;

/// <summary>
/// The code from the verification mail.
/// </summary>
public class UserVerificationCodeRequestDto
{
    public int UserId { get; set; }
    public int Code { get; set; }
}
