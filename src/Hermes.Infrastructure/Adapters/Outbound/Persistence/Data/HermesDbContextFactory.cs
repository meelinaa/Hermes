using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;

/// <summary>
/// Design-time factory for <see cref="HermesDbContext"/> so <c>dotnet ef</c> can create migrations without DI / Program.cs.
/// </summary>
public sealed class HermesDbContextFactory : IDesignTimeDbContextFactory<HermesDbContext>
{
    /// <summary>
    /// Creates a configured <see cref="HermesDbContext"/> for design-time tooling.
    /// </summary>
    /// <param name="args">Arguments passed by the design-time tool.</param>
    /// <returns>A new <see cref="HermesDbContext"/> instance.</returns>
    public HermesDbContext CreateDbContext(string[] args)
    {
        // dotnet ef starts in the folder of the startup project, for example src/Hermes.Api.
        string connectionString = FindConnectionString(Directory.GetCurrentDirectory(), Environment.GetEnvironmentVariable)
            ?? throw new InvalidOperationException(
                "No database connection string for migrations. Add ConnectionStrings:DefaultConnection to appsettings.Development.json " +
                "of the startup project (for example src/Hermes.Api), or set ConnectionStrings__DefaultConnection or HERMES_CONNECTION_STRING.");

        ServerVersion serverVersion = HermesMySqlServerVersionConstants.PinnedMysql84;

        DbContextOptionsBuilder<HermesDbContext> optionsBuilder = new();
        optionsBuilder.UseMySql(connectionString, serverVersion);
        return new HermesDbContext(optionsBuilder.Options);
    }

    /// <summary>
    /// Finds the connection string in the same order as the API and the worker: environment variables first, then
    /// <c>appsettings.{environment}.json</c>, then <c>appsettings.json</c>. Searches the folder and then its parents.
    /// </summary>
    /// <param name="folder">The folder to search first.</param>
    /// <param name="getVariable">Reads an environment variable.</param>
    /// <returns>The connection string, or <see langword="null"/> if none is set.</returns>
    internal static string? FindConnectionString(string folder, Func<string, string?> getVariable)
    {
        foreach (string variable in new[] { "HERMES_CONNECTION_STRING", "ConnectionStrings__DefaultConnection" })
        {
            string? fromVariable = getVariable(variable);
            if (!string.IsNullOrWhiteSpace(fromVariable))
            {
                return fromVariable;
            }
        }

        // Like dotnet ef, use Development if no environment is set. The development settings contain the local database.
        string environment = getVariable("ASPNETCORE_ENVIRONMENT") ?? getVariable("DOTNET_ENVIRONMENT") ?? "Development";
        for (DirectoryInfo? current = new(folder); current is not null; current = current.Parent)
        {
            IConfigurationRoot settings = new ConfigurationBuilder()
                .SetBasePath(current.FullName)
                .AddJsonFile("appsettings.json", optional: true)
                .AddJsonFile($"appsettings.{environment}.json", optional: true)
                .Build();
            string? fromFile = settings.GetConnectionString("DefaultConnection");
            if (!string.IsNullOrWhiteSpace(fromFile))
            {
                return fromFile;
            }
        }

        return null;
    }
}
