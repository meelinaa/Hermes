namespace Hermes.UnitTests.TestHelpers;

/// <summary>
/// Both ports for newsletters in one interface, only for tests (see <see cref="IUserPorts"/>).
/// </summary>
public interface INewsletterPorts : INewsletterSubscriptionStore, INewsletterSchedulerStore;
