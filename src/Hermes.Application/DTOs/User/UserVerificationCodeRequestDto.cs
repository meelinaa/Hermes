namespace Hermes.Application.DTOs.User;

public class UserVerificationCodeRequestDto
{
    public int UserId { get; set; }
    public int Code { get; set; }
}
