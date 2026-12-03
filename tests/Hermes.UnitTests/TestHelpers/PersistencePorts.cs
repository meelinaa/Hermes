using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.UnitTests.TestHelpers;

/// <summary>
/// All ports for users in one interface, only for tests: one mock can then stand in for several ports of a service. The
/// application has one class per port.
/// </summary>
public interface IUserPorts : IUserStore, IUserAuthStore, IUserVerificationStore, IUserTimeZoneStore;

/// <summary>
/// Both ports for newsletters in one interface, only for tests (see <see cref="IUserPorts"/>).
/// </summary>
public interface INewsletterPorts : INewsletterSubscriptionStore, INewsletterSchedulerStore;
