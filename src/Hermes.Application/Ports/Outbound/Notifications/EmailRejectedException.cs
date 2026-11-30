namespace Hermes.Application.Ports.Outbound.Notifications;

/// <summary>
/// The mail server finally rejected a mail, e.g. because the mailbox does not exist. Sending it again would not help and
/// could harm the reputation of the sender, so the worker does not repeat the job.
/// </summary>
/// <param name="message">The reason.</param>
/// <param name="innerException">The error of the mail library.</param>
public sealed class EmailRejectedException(string message, Exception innerException) : Exception(message, innerException);
