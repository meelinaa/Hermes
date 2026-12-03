using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.Persistence.Data;

/// <summary>
/// <c>dotnet ef</c> and <c>scripts/dev.ps1</c> must find the same database as the API. Otherwise, the migrations are
/// missing, and the API fails with errors such as "Unknown column".
/// </summary>
public sealed class HermesDbContextFactoryTests : IDisposable
{
    private const string Development = "Server=localhost;Database=from-development";
    private const string Base = "Server=localhost;Database=from-base";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("hermes-factory-");
    private readonly Dictionary<string, string> _variables = [];

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void FindConnectionString_Should_UseDevelopmentSettings_When_NoEnvironmentIsSet()
    {
        // The committed appsettings.json contains an empty connection string, like in the repository.
        WriteSettings("appsettings.json", "");
        WriteSettings("appsettings.Development.json", Development);

        Assert.Equal(Development, Find());
    }

    [Fact]
    public void FindConnectionString_Should_PreferSettingsOfTheEnvironment_Over_BaseSettings()
    {
        WriteSettings("appsettings.json", Base);
        WriteSettings("appsettings.Development.json", Development);

        Assert.Equal(Development, Find());
    }

    [Theory]
    [InlineData("ASPNETCORE_ENVIRONMENT")]
    [InlineData("DOTNET_ENVIRONMENT")]
    public void FindConnectionString_Should_UseSettingsOfTheSetEnvironment(string variable)
    {
        WriteSettings("appsettings.Development.json", Development);
        WriteSettings("appsettings.Staging.json", "Server=localhost;Database=from-staging");
        _variables[variable] = "Staging";

        Assert.Equal("Server=localhost;Database=from-staging", Find());
    }

    [Theory]
    [InlineData("HERMES_CONNECTION_STRING")]
    [InlineData("ConnectionStrings__DefaultConnection")]
    public void FindConnectionString_Should_PreferEnvironmentVariables_Over_Files(string variable)
    {
        WriteSettings("appsettings.Development.json", Development);
        _variables[variable] = "Server=db;Database=from-variable";

        Assert.Equal("Server=db;Database=from-variable", Find());
    }

    [Fact]
    public void FindConnectionString_Should_IgnoreEmptyEnvironmentVariables()
    {
        WriteSettings("appsettings.Development.json", Development);
        _variables["HERMES_CONNECTION_STRING"] = " ";
        _variables["ConnectionStrings__DefaultConnection"] = "";

        Assert.Equal(Development, Find());
    }

    [Fact]
    public void FindConnectionString_Should_SearchParentFolders()
    {
        WriteSettings("appsettings.Development.json", Development);
        DirectoryInfo child = _folder.CreateSubdirectory("src").CreateSubdirectory("Hermes.Api");

        Assert.Equal(Development, HermesDbContextFactory.FindConnectionString(child.FullName, Read));
    }

    [Fact]
    public void FindConnectionString_Should_AcceptComments_LikeTheApi()
    {
        File.WriteAllText(Path.Combine(_folder.FullName, "appsettings.Development.json"),
            $$"""
            {
              // local database
              "ConnectionStrings": { "DefaultConnection": "{{Development}}", },
            }
            """);

        Assert.Equal(Development, Find());
    }

    [Fact]
    public void FindConnectionString_Should_ReturnNull_When_NothingIsSet()
    {
        WriteSettings("appsettings.json", "");

        Assert.Null(HermesDbContextFactory.FindConnectionString(_folder.CreateSubdirectory("empty").FullName, Read));
    }

    private string? Find() => HermesDbContextFactory.FindConnectionString(_folder.FullName, Read);

    private string? Read(string variable) => _variables.GetValueOrDefault(variable);

    private void WriteSettings(string fileName, string connectionString) =>
        File.WriteAllText(Path.Combine(_folder.FullName, fileName),
            $$"""{ "ConnectionStrings": { "DefaultConnection": "{{connectionString}}" } }""");
}
