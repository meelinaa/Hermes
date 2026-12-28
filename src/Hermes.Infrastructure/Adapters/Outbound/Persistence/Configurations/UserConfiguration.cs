namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Configurations;

/// <summary>
/// Maps <see cref="User"/> to the table <c>users</c>.
/// </summary>
internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users");
        builder.HasKey(userEntity => userEntity.Id);
        builder.Property(userEntity => userEntity.Id)
            .HasConversion(id => id.Value, val => new UserId(val))
            .ValueGeneratedOnAdd();

        // By default, MySQL treats some different addresses as equal, e.g. with "ss" and "ß". Addresses only have small
        // letters, so an exact comparison is enough.
        builder.Property(userEntity => userEntity.Email)
            .HasConversion(e => e.Value, val => Email.Parse(val))
            .UseCollation("utf8mb4_0900_bin");
        builder.HasIndex(userEntity => userEntity.Email).IsUnique();

        // Changes are only saved if there has been no new password since the user was loaded.
        builder.Property(userEntity => userEntity.PasswordVersion).IsConcurrencyToken();
        builder.Property(userEntity => userEntity.PasswordResetTokenHash).HasMaxLength(64);
        builder.Property(userEntity => userEntity.TimeZoneId).HasMaxLength(UserTimeZone.MAX_ID_LENGTH);

        // Two-factor sign-in. Only UserAuthenticatorRepository changes these columns, and only if AuthenticatorVersion
        // is still the one it read.
        builder.Property(userEntity => userEntity.AuthenticatorSecret).HasMaxLength(128);
        builder.Property(userEntity => userEntity.AuthenticatorPendingSecret).HasMaxLength(128);
        builder.Property(userEntity => userEntity.AuthenticatorRecoveryCodes).HasMaxLength(1000);

        builder.Navigation(e => e.NewsletterSubscriptions).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Navigation(e => e.NotificationLogs).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Navigation(e => e.RefreshTokens).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
