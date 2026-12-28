namespace Hermes.Application.DTOs.Email;

/// <summary>
/// An address that receives a mail, and the name that mail programs show for it.
/// </summary>
public sealed record EmailRecipientDto(string Address, string? DisplayName = null);
