namespace Hermes.BrowserTests;

/// <summary>
/// Shares the servers and the browser between all tests.
/// </summary>
[CollectionDefinition(nameof(BrowserCollection))]
public sealed class BrowserCollection : ICollectionFixture<BrowserFixture>
{
}
