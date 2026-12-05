namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Configurations;

/// <summary>
/// Maps <see cref="RefreshToken"/> to the table <c>refresh_tokens</c>.
/// </summary>
internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("refresh_tokens");
        builder.HasKey(refreshToken => refreshToken.Id);
        builder.HasIndex(refreshToken => refreshToken.TokenHash).IsUnique();
        builder.HasIndex(refreshToken => refreshToken.UserId);

        builder.HasOne(refreshToken => refreshToken.User)
            .WithMany(userEntity => userEntity.RefreshTokens)
            .HasForeignKey(refreshToken => refreshToken.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(refreshToken => refreshToken.UserId).HasConversion(id => id.Value, val => new UserId(val));

        builder.HasOne(refreshToken => refreshToken.ReplacedByToken)
            .WithMany()
            .HasForeignKey(refreshToken => refreshToken.ReplacedByTokenId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
