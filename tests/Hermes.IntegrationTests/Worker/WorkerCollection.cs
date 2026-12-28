namespace Hermes.IntegrationTests.Worker;

/// <summary>
/// The worker tests never run in parallel with other tests, because Hangfire keeps its storage and job activator in
/// static fields that all hosts in the process share.
/// </summary>
[CollectionDefinition(nameof(WorkerCollection), DisableParallelization = true)]
public sealed class WorkerCollection : ICollectionFixture<WorkerContainersFixture>
{
}
