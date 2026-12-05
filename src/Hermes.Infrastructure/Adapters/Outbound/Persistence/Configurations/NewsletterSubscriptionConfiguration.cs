namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Configurations;

/// <summary>
/// Maps <see cref="NewsletterSubscription"/> to the table <c>news</c>. Its lists are stored as JSON.
/// </summary>
internal sealed class NewsletterSubscriptionConfiguration : IEntityTypeConfiguration<NewsletterSubscription>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<NewsletterSubscription> builder)
    {
        builder.ToTable("news");
        builder.HasKey(newsEntity => newsEntity.Id);
        builder.Property(newsEntity => newsEntity.Id)
            .HasConversion(id => id.Value, val => new NewsletterId(val))
            .ValueGeneratedOnAdd();
        builder.Property(newsEntity => newsEntity.UserId).HasConversion(id => id.Value, val => new UserId(val));
        builder.HasIndex(newsEntity => newsEntity.UserId);

        builder.HasOne<User>()
            .WithMany(userEntity => userEntity.NewsletterSubscriptions)
            .HasForeignKey(newsEntity => newsEntity.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        StoreAsJson(builder.Property(newsEntity => newsEntity.Keywords), options: null);
        StoreAsJson(builder.Property(newsEntity => newsEntity.Category), HermesJsonOptions._forEnums);
        StoreAsJson(builder.Property(newsEntity => newsEntity.Languages), HermesJsonOptions._forEnums);
        StoreAsJson(builder.Property(newsEntity => newsEntity.Countries), HermesJsonOptions._forEnums);
        StoreAsJsonOrEmpty(builder.Property(newsEntity => newsEntity.SendOnWeekdays), HermesJsonOptions._forEnums);
        StoreAsJsonOrEmpty(builder.Property(newsEntity => newsEntity.SendAtTimes), options: null);

        builder.Property(newsEntity => newsEntity.NextDigestSlotUtc);
        builder.HasIndex(newsEntity => newsEntity.NextDigestSlotUtc);
        builder.Property(newsEntity => newsEntity.IsEnabled).HasDefaultValue(true);
    }

    /// <summary>
    /// Stores a list that can be missing as JSON. An empty text means that it is missing.
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="property">The property of the list.</param>
    /// <param name="options">The options for the JSON, e.g. with enums as names.</param>
    private static void StoreAsJson<T>(PropertyBuilder<IReadOnlyList<T>?> property, JsonSerializerOptions? options) =>
        property
            .HasConversion(
                values => values == null ? null : JsonSerializer.Serialize(values, options),
                json => string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<IReadOnlyList<T>>(json, options))
            .Metadata.SetValueComparer(CreateNullableReadOnlyListValueComparer<T>());

    /// <summary>
    /// Stores a list that is never missing as JSON. An empty text becomes an empty list.
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="property">The property of the list.</param>
    /// <param name="options">The options for the JSON, e.g. with enums as names.</param>
    private static void StoreAsJsonOrEmpty<T>(PropertyBuilder<IReadOnlyList<T>> property, JsonSerializerOptions? options) =>
        property
            .HasConversion(
                values => JsonSerializer.Serialize(values ?? new List<T>(), options),
                json => string.IsNullOrWhiteSpace(json)
                    ? Array.Empty<T>()
                    : JsonSerializer.Deserialize<IReadOnlyList<T>>(json, options) ?? Array.Empty<T>())
            .Metadata.SetValueComparer(CreateNonNullReadOnlyListValueComparer<T>());

    /// <summary>
    /// Creates a value comparer for nullable read-only collections serialized to/from JSON.
    /// Performs element-by-element sequence equality, combined hash calculation, and deep snapshot copies for change tracking.
    /// </summary>
    /// <typeparam name="T">The element type of the collection.</typeparam>
    /// <returns>A configured <see cref="ValueComparer{T}"/> for nullable read-only lists.</returns>
    private static ValueComparer<IReadOnlyList<T>?> CreateNullableReadOnlyListValueComparer<T>()
    {
        return new ValueComparer<IReadOnlyList<T>?>(
            (c1, c2) => c1 == null && c2 == null || (c1 != null && c2 != null && c1.SequenceEqual(c2)),
            c => c == null ? 0 : c.Aggregate(0, (a, v) => HashCode.Combine(a, v == null ? 0 : v.GetHashCode())),
            c => c == null ? null : c.ToList().AsReadOnly());
    }

    /// <summary>
    /// Creates a value comparer for non-nullable read-only collections serialized to/from JSON.
    /// Performs element-by-element sequence equality, combined hash calculation, and deep snapshot copies for change tracking.
    /// </summary>
    /// <typeparam name="T">The element type of the collection.</typeparam>
    /// <returns>A configured <see cref="ValueComparer{T}"/> for non-nullable read-only lists.</returns>
    private static ValueComparer<IReadOnlyList<T>> CreateNonNullReadOnlyListValueComparer<T>()
    {
        return new ValueComparer<IReadOnlyList<T>>(
            (c1, c2) => c1 == null && c2 == null || (c1 != null && c2 != null && c1.SequenceEqual(c2)),
            c => c == null ? 0 : c.Aggregate(0, (a, v) => HashCode.Combine(a, v == null ? 0 : v.GetHashCode())),
            c => c == null ? Array.Empty<T>() : c.ToList().AsReadOnly());
    }
}
