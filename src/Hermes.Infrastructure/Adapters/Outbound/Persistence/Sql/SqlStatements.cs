namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Sql;

/// <summary>
/// The SQL statements that EF cannot create from LINQ, e.g. because they lock rows or search JSON. Each one is in a .sql file
/// with the same name in this folder, which is part of the assembly. The parameters have names, e.g. <c>@userId</c>, and the
/// repositories pass them as <see cref="MySqlParameter"/>.
/// </summary>
internal static class SqlStatements
{
    /// <summary>The oldest outbox messages that still have to be handled, for <see cref="EfOutboxStore"/>.</summary>
    public static readonly string SelectPendingOutboxMessagesForUpdate = Read(nameof(SelectPendingOutboxMessagesForUpdate));

    /// <summary>The due newsletters without a planned slot, found in their schedule (JSON).</summary>
    public static readonly string SelectDueNewslettersWithoutPlan = Read(nameof(SelectDueNewslettersWithoutPlan));

    /// <summary>The ID of a user, locked until the transaction ends.</summary>
    public static readonly string SelectUserIdForUpdate = Read(nameof(SelectUserIdForUpdate));

    /// <summary>The address of a user, locked until the transaction ends.</summary>
    public static readonly string SelectUserEmailForUpdate = Read(nameof(SelectUserEmailForUpdate));

    /// <summary>A user, locked until the transaction ends.</summary>
    public static readonly string SelectUserForUpdate = Read(nameof(SelectUserForUpdate));

    /// <summary>A newsletter of a user, locked until the transaction ends.</summary>
    public static readonly string SelectNewsletterForUpdate = Read(nameof(SelectNewsletterForUpdate));

    /// <summary>All newsletters of a user, locked until the transaction ends.</summary>
    public static readonly string SelectNewslettersOfUserForUpdate = Read(nameof(SelectNewslettersOfUserForUpdate));

    /// <summary>The newsletters of a user, filtered by category and keyword. LINQ cannot search the JSON columns.</summary>
    public static readonly string SelectFilteredNewslettersOfUser = Read(nameof(SelectFilteredNewslettersOfUser));

    /// <summary>Creates the daily counter of requests to the news API, unless it exists.</summary>
    public static readonly string InsertNewsApiUsageCounter = Read(nameof(InsertNewsApiUsageCounter));

    private static string Read(string name)
    {
        string resource = $"{typeof(SqlStatements).Namespace}.{name}.sql";
        using Stream stream = typeof(SqlStatements).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"There is no SQL file {name}.sql.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }
}
