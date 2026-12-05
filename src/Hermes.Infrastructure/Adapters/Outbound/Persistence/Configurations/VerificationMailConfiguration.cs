namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Configurations;

/// <summary>
/// Maps <see cref="VerificationMail"/> to the table <c>verification_mails</c>.
/// </summary>
internal sealed class VerificationMailConfiguration : IEntityTypeConfiguration<VerificationMail>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<VerificationMail> builder)
    {
        // No foreign key to users: the records must survive deleting the account (see VerificationMail).
        builder.ToTable("verification_mails");
        builder.HasKey(mail => mail.Id);
        builder.Property(mail => mail.UserId).HasConversion(id => id.Value, val => new UserId(val));
        builder.Property(mail => mail.RecipientHash).HasMaxLength(64);

        // Each kind has its own limits, so the limit queries start with it.
        builder.HasIndex(mail => new { mail.Kind, mail.UserId, mail.SentAtUtc })
            .HasDatabaseName("IX_verification_mails_user");
        builder.HasIndex(mail => new { mail.Kind, mail.RecipientHash, mail.SentAtUtc })
            .HasDatabaseName("IX_verification_mails_recipient");
        builder.HasIndex(mail => mail.SentAtUtc)
            .HasDatabaseName("IX_verification_mails_cleanup");
    }
}
