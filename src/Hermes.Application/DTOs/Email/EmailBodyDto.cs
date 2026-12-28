namespace Hermes.Application.DTOs.Email;

/// <summary>
/// The content of a mail in two formats. Mail programs show the text if they cannot or should not show HTML.
/// </summary>
/// <param name="Html">The content as HTML.</param>
/// <param name="Text">The same content as plain text.</param>
public sealed record EmailBodyDto(string Html, string Text);
