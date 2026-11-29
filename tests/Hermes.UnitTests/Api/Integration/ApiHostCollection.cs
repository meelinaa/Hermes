using Xunit;

namespace Hermes.UnitTests.Api.Integration;

/// <summary>
/// For tests that start the API. They do not run in parallel, because all hosts in a process share Serilog's static logger,
/// which can only be completed once ("The logger is already frozen").
/// </summary>
[CollectionDefinition(nameof(ApiHostCollection))]
public sealed class ApiHostCollection;
