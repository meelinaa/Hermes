namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Configurations;

/// <summary>
/// Maps <see cref="NewsApiUsage"/> to the table <c>news_api_usage</c>.
/// </summary>
internal sealed class NewsApiUsageConfiguration : IEntityTypeConfiguration<NewsApiUsage>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<NewsApiUsage> builder)
    {
        builder.ToTable("news_api_usage");
        builder.HasKey(usage => new { usage.Day, usage.Scope });
        builder.Property(usage => usage.Scope).HasMaxLength(32);
    }
}
