namespace Hermes.WebFrontend.Client.Tests.Infrastructure;

/// <summary>
/// Limits how long tests wait until a component shows something. The default of bUnit is only one second. This is sometimes
/// not enough in the CI workflow, because the tests that run at the same time can use all threads there. Successful tests do
/// not take longer, because they only wait as long as necessary.
/// </summary>
internal static class TestWaitTime
{
    [ModuleInitializer]
    internal static void Extend() => BunitContext.DefaultWaitTimeout = TimeSpan.FromSeconds(30);
}
