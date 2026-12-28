namespace Hermes.UnitTests.Architecture;

/// <summary>
/// Verifies architectural constraints and dependency boundaries across the Hexagonal Architecture (Ports and Adapters) layers.
/// Ensures that domain purity, inbound/outbound port segregation, and adapter isolation remain strictly enforced in CI/CD.
/// </summary>
public sealed class HexagonalArchitectureTests
{
    private const string CONTRACTS = "Hermes.Contracts";
    private const string DOMAIN = "Hermes.Domain";
    private const string APPLICATION = "Hermes.Application";
    private const string INFRASTRUCTURE = "Hermes.Infrastructure";
    private const string NOTIFICATIONS = "Hermes.Notifications";
    private const string API = "Hermes.Api";
    private const string WORKER = "Hermes.Worker";
    private const string WEB_FRONTEND = "Hermes.WebFrontend";
    private const string INBOUND_PORTS = "Hermes.Application.Ports.Inbound";
    private const string OUTBOUND_PORTS = "Hermes.Application.Ports.Outbound";
    private const string PERSISTENCE_PORTS = "Hermes.Application.Ports.Outbound.Persistence";

    /// <summary>Technical frameworks that must never leak into the hexagon core (Domain + Application).</summary>
    private static readonly string[] _technicalFrameworks =
    [
        "Microsoft.EntityFrameworkCore",
        "Microsoft.AspNetCore",
        "Hangfire",
        "MySqlConnector",
        "StackExchange.Redis",
        "Serilog",
        "MailKit",
        "System.Data",
    ];

    private static readonly Assembly _domainAssembly = typeof(User).Assembly;
    private static readonly Assembly _applicationAssembly = typeof(Hermes.Application.Ports.Inbound.Users.IUserService).Assembly;
    private static readonly Assembly _infrastructureAssembly = typeof(Hermes.Infrastructure.Adapters.Outbound.Persistence.Data.HermesDbContext).Assembly;
    private static readonly Assembly _notificationsAssembly = typeof(Hermes.Notifications.Adapters.Outbound.Email.SmtpEmailClient).Assembly;
    private static readonly Assembly _apiAssembly = typeof(Hermes.Api.Controllers.Users.UsersController).Assembly;
    private static readonly Assembly _workerAssembly = typeof(Hermes.Worker.Hosting.WorkerServiceCollectionExtensions).Assembly;

    private static readonly Assembly[] _adapterAssemblies =
    [
        _infrastructureAssembly,
        _notificationsAssembly,
        _apiAssembly,
        _workerAssembly,
    ];

    /// <summary>
    /// Tests that the <c>Hermes.Domain</c> layer does not reference any outer layer.
    /// Enforces absolute domain purity according to DDD and Hexagonal principles.
    /// </summary>
    [Fact]
    public void Domain_Should_Not_Have_Dependency_On_Outer_Layers()
    {
        // Act
        TestResult result = Types.InAssembly(_domainAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(APPLICATION, INFRASTRUCTURE, NOTIFICATIONS, API, WORKER, WEB_FRONTEND)
            .GetResult();

        // Assert
        AssertSuccessful(result, "Domain layer must remain pure and free from outer layer dependencies.");
    }

    /// <summary>
    /// Tests that the <c>Hermes.Domain</c> layer does not reference technical frameworks (ORM, web, jobs, logging).
    /// </summary>
    [Fact]
    public void Domain_Should_Not_Have_Dependency_On_Technical_Frameworks()
    {
        // Act
        TestResult result = Types.InAssembly(_domainAssembly)
            .ShouldNot()
            .HaveDependencyOnAny([.. _technicalFrameworks, "Microsoft.Extensions"])
            .GetResult();

        // Assert
        AssertSuccessful(result, "Domain layer must not depend on technical frameworks.");
    }

    /// <summary>
    /// Tests that the <c>Hermes.Application</c> layer does not reference adapters or hosts.
    /// Enforces the Dependency Inversion Principle: Application depends only on Domain and its own port abstractions.
    /// </summary>
    [Fact]
    public void Application_Should_Not_Have_Dependency_On_Adapters()
    {
        // Act
        TestResult result = Types.InAssembly(_applicationAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(INFRASTRUCTURE, NOTIFICATIONS, API, WORKER, WEB_FRONTEND)
            .GetResult();

        // Assert
        AssertSuccessful(result, "Application layer must not depend on concrete adapters or hosts.");
    }

    /// <summary>
    /// Tests that the <c>Hermes.Application</c> layer does not reference technical frameworks.
    /// Persistence, job scheduling, HTTP, and logging sinks belong behind outbound ports.
    /// </summary>
    [Fact]
    public void Application_Should_Not_Have_Dependency_On_Technical_Frameworks()
    {
        // Act
        TestResult result = Types.InAssembly(_applicationAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(_technicalFrameworks)
            .GetResult();

        // Assert
        AssertSuccessful(result, "Application layer must not depend on technical frameworks; use outbound ports instead.");
    }

    /// <summary>
    /// Tests that <c>Hermes.Infrastructure</c> (outbound adapters) does not reference hosts or sibling adapters.
    /// </summary>
    [Fact]
    public void Infrastructure_Should_Not_Have_Dependency_On_Hosts_Or_Other_Adapters()
    {
        // Act
        TestResult result = Types.InAssembly(_infrastructureAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(NOTIFICATIONS, API, WORKER, WEB_FRONTEND)
            .GetResult();

        // Assert
        AssertSuccessful(result, "Infrastructure adapters must only depend on Application and Domain.");
    }

    /// <summary>
    /// Tests that <c>Hermes.Notifications</c> (outbound adapters) does not reference hosts or sibling adapters.
    /// </summary>
    [Fact]
    public void Notifications_Should_Not_Have_Dependency_On_Hosts_Or_Other_Adapters()
    {
        // Act
        TestResult result = Types.InAssembly(_notificationsAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(INFRASTRUCTURE, API, WORKER, WEB_FRONTEND)
            .GetResult();

        // Assert
        AssertSuccessful(result, "Notification adapters must only depend on Application and Domain.");
    }

    /// <summary>
    /// Tests that the API host does not depend on the worker host or on adapters it does not compose.
    /// Background jobs are triggered through Application ports, so no host-to-host coupling is needed.
    /// </summary>
    [Fact]
    public void Api_Should_Not_Have_Dependency_On_Worker_Or_Notifications()
    {
        // Act
        TestResult result = Types.InAssembly(_apiAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(WORKER, NOTIFICATIONS, WEB_FRONTEND)
            .GetResult();

        // Assert
        AssertSuccessful(result, "Hermes.Api must not depend on Hermes.Worker or Hermes.Notifications.");
        Assert.DoesNotContain(_apiAssembly.GetReferencedAssemblies(), name => name.Name is WORKER or NOTIFICATIONS);
    }

    /// <summary>
    /// Tests that the worker host does not depend on the API host.
    /// </summary>
    [Fact]
    public void Worker_Should_Not_Have_Dependency_On_Api()
    {
        // Act
        TestResult result = Types.InAssembly(_workerAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(API, WEB_FRONTEND)
            .GetResult();

        // Assert
        AssertSuccessful(result, "Hermes.Worker must not depend on Hermes.Api.");
    }

    /// <summary>
    /// Tests that API controllers only talk to the application through inbound ports:
    /// no outbound ports, no concrete application services, no infrastructure.
    /// </summary>
    [Fact]
    public void Controllers_Should_Only_Depend_On_Inbound_Ports()
    {
        // Act
        TestResult result = Types.InAssembly(_apiAssembly)
            .That()
            .ResideInNamespace("Hermes.Api.Controllers")
            .ShouldNot()
            .HaveDependencyOnAny(OUTBOUND_PORTS, "Hermes.Application.Services", INFRASTRUCTURE)
            .GetResult();

        // Assert
        AssertSuccessful(result, "API Controllers must invoke Application inbound ports only.");
    }

    /// <summary>
    /// Tests that inbound ports are implemented exclusively by the application layer (use cases),
    /// never by adapters or hosts.
    /// </summary>
    [Fact]
    public void InboundPorts_Should_Only_Be_Implemented_In_Application()
    {
        // Act
        string[] violations = _adapterAssemblies
            .SelectMany(GetLoadableTypes)
            .Where(type => type is { IsClass: true, IsAbstract: false })
            .SelectMany(type => type.GetInterfaces()
                .Where(contract => IsInNamespace(contract, INBOUND_PORTS))
                .Select(contract => $"{type.FullName} implements {contract.Name}"))
            .ToArray();

        // Assert
        Assert.True(violations.Length == 0, "Inbound ports must be implemented by Application use cases: " + string.Join("; ", violations));
    }

    /// <summary>
    /// Tests that outbound ports are implemented by adapters only, never by the application layer itself.
    /// </summary>
    [Fact]
    public void OutboundPorts_Should_Not_Be_Implemented_In_Application()
    {
        // Act
        string[] violations = GetLoadableTypes(_applicationAssembly)
            .Where(type => type is { IsClass: true, IsAbstract: false })
            .SelectMany(type => type.GetInterfaces()
                .Where(contract => IsInNamespace(contract, OUTBOUND_PORTS))
                .Select(contract => $"{type.FullName} implements {contract.Name}"))
            .ToArray();

        // Assert
        Assert.True(violations.Length == 0, "Outbound ports must be implemented by adapters: " + string.Join("; ", violations));
    }

    /// <summary>
    /// Tests that every interface under <c>Ports</c> lives in either the inbound or the outbound namespace.
    /// </summary>
    [Fact]
    public void Ports_Should_Be_Classified_As_Inbound_Or_Outbound()
    {
        // Act
        string[] unclassified = GetLoadableTypes(_applicationAssembly)
            .Where(type => type.IsInterface && IsInNamespace(type, "Hermes.Application.Ports"))
            .Where(type => !IsInNamespace(type, INBOUND_PORTS) && !IsInNamespace(type, OUTBOUND_PORTS))
            .Select(type => type.FullName!)
            .ToArray();

        // Assert
        Assert.True(unclassified.Length == 0, "Ports must live in Ports.Inbound or Ports.Outbound: " + string.Join("; ", unclassified));
    }

    /// <summary>
    /// Tests that all Domain Event types in <c>Hermes.Domain</c> end with the 'Event' suffix.
    /// </summary>
    [Fact]
    public void DomainEvents_Should_Have_Event_Suffix()
    {
        // Act
        TestResult result = Types.InAssembly(_domainAssembly)
            .That()
            .ResideInNamespace("Hermes.Domain.Events")
            .And()
            .AreClasses()
            .Should()
            .HaveNameEndingWith("Event")
            .GetResult();

        // Assert
        AssertSuccessful(result, "All domain events must end with 'Event' suffix.");
    }

    /// <summary>
    /// Tests that the <see cref="User"/> domain aggregate root inherits from <see cref="AggregateRoot"/>.
    /// </summary>
    [Fact]
    public void AggregateRoots_Should_Inherit_From_AggregateRoot_Base()
    {
        // Act
        TestResult result = Types.InAssembly(_domainAssembly)
            .That()
            .HaveName("User")
            .Should()
            .Inherit(typeof(AggregateRoot))
            .GetResult();

        // Assert
        AssertSuccessful(result, "User aggregate root must inherit from AggregateRoot.");
    }

    /// <summary>
    /// Tests that only the adapter for jobs, the filters of the worker, and the setup of both hosts use Hangfire. So
    /// replacing it would not affect anything else.
    /// </summary>
    [Fact]
    public void Hangfire_Should_Only_Be_Used_In_Its_Adapter_And_The_Hosts()
    {
        // Act
        TestResult result = Types.InAssemblies(_adapterAssemblies)
            .That().DoNotResideInNamespace("Hermes.Infrastructure.Adapters.Outbound.Messaging.Hangfire")
            .And().DoNotResideInNamespace("Hermes.Worker.Filters.Hangfire")
            .And().DoNotResideInNamespace("Hermes.Worker.Hosting")
            .And().DoNotResideInNamespace("Hermes.Api.Hosting")
            .ShouldNot()
            .HaveDependencyOn("Hangfire")
            .GetResult();

        // Assert
        AssertSuccessful(result, "Only the job adapter and the hosts may use Hangfire.");
    }

    /// <summary>
    /// Tests that other projects cannot use the repositories directly, but only their ports.
    /// </summary>
    [Fact]
    public void Repositories_Should_Be_Internal()
    {
        // Act
        TestResult result = Types.InAssembly(_infrastructureAssembly)
            .That().ResideInNamespace("Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories")
            .Or().ResideInNamespace("Hermes.Infrastructure.Adapters.Outbound.Persistence.Outbox")
            .ShouldNot()
            .BePublic()
            .GetResult();

        // Assert
        AssertSuccessful(result, "Other projects must use the ports instead of the repositories.");
    }

    /// <summary>
    /// Tests that projects only reference what they may use. The website and the app only use the API over HTTP, so they
    /// must not reference the backend.
    /// </summary>
    [Fact]
    public void Projects_Should_Only_Have_Allowed_References()
    {
        // Act
        IEnumerable<string> references =
            from project in RepositoryFiles.Find("*.csproj", "src")
            from reference in XDocument.Parse(RepositoryFiles.Read(project)).Descendants("ProjectReference")
            let target = reference.Attribute("Include")!.Value.Replace('\\', '/')
            select $"{Path.GetFileNameWithoutExtension(project)} -> {Path.GetFileNameWithoutExtension(target)}";

        // Assert
        Assert.Equal(
            [
                $"{API} -> {APPLICATION}",
                $"{API} -> {CONTRACTS}",
                $"{API} -> {DOMAIN}",
                $"{API} -> {INFRASTRUCTURE}",
                $"{APPLICATION} -> {CONTRACTS}",
                $"{APPLICATION} -> {DOMAIN}",
                $"{DOMAIN} -> {CONTRACTS}",
                $"{INFRASTRUCTURE} -> {APPLICATION}",
                $"{INFRASTRUCTURE} -> {DOMAIN}",
                $"{NOTIFICATIONS} -> {APPLICATION}",
                $"{WEB_FRONTEND} -> {WEB_FRONTEND}.Client",
                $"{WEB_FRONTEND}.Client -> {CONTRACTS}",
                $"{WORKER} -> {APPLICATION}",
                $"{WORKER} -> {DOMAIN}",
                $"{WORKER} -> {INFRASTRUCTURE}",
                $"{WORKER} -> {NOTIFICATIONS}",
            ],
            references.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Tests that <c>Hermes.Contracts</c> only uses the runtime. The app in the browser loads it and the domain depends on it,
    /// so it must not bring other code along.
    /// </summary>
    [Fact]
    public void Contracts_Should_OnlyDependOnTheRuntime()
    {
        // Act
        AssemblyName[] references = typeof(UserLimitConstants).Assembly.GetReferencedAssemblies();

        // Assert
        Assert.All(references, reference => Assert.StartsWith("System.", reference.Name, StringComparison.Ordinal));
    }

    /// <summary>
    /// Each repository implements exactly one port, and no port combines others. So every use case only depends on what it
    /// needs, and repositories stay small. Before, one class served four ports with 400 lines.
    /// </summary>
    [Fact]
    public void Persistence_ports_Should_EachHaveOneSmallRepository()
    {
        // Arrange
        Type[] ports = [.. GetLoadableTypes(_applicationAssembly).Where(type => type.IsInterface && type.Namespace == PERSISTENCE_PORTS)];
        Type[] repositories =
        [
            .. GetLoadableTypes(_infrastructureAssembly)
                .Where(type => type.IsClass && !type.IsAbstract && type.GetInterfaces().Any(port => ports.Contains(port)))
        ];

        // Assert
        Assert.All(ports, port => Assert.DoesNotContain(port.GetInterfaces(), ports.Contains));
        Assert.All(repositories, repository => Assert.Single(repository.GetInterfaces(), ports.Contains));
        Assert.All(ports, port => Assert.Single(repositories, repository => repository.GetInterfaces().Contains(port)));
    }

    private static bool IsInNamespace(Type type, string ns) =>
        type.Namespace is not null && (type.Namespace == ns || type.Namespace.StartsWith(ns + ".", StringComparison.Ordinal));

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(type => type is not null)!;
        }
    }

    private static void AssertSuccessful(TestResult result, string message)
    {
        string offenders = result.FailingTypeNames is null ? string.Empty : string.Join(", ", result.FailingTypeNames);
        Assert.True(result.IsSuccessful, $"{message} Offending types: {offenders}");
    }
}
