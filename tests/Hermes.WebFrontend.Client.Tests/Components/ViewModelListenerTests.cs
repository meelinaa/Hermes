using System.Net;
using System.Reflection;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Components;

/// <summary>
/// bUnit tests verifying that closed components no longer listen to their view model (F9). Most view models live as long as
/// the app. Otherwise, each visit to a page would leave one more closed component in memory, which is rendered again and
/// again.
/// </summary>
public sealed class ViewModelListenerTests : BunitContext, IAsyncLifetime
{
    private const string EVENT = "StateChanged";

    /// <summary>All components that get such a view model. They are found automatically, so this includes new ones.</summary>
    public static TheoryData<Type> AllComponents =>
        [.. typeof(_Imports).Assembly.GetTypes().Where(type => typeof(IComponent).IsAssignableFrom(type) && FindModel(type) is not null)];

    /// <summary>Nobody is signed in, and all API requests fail.</summary>
    private sealed class FakeWebsite : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(
                request.RequestUri!.AbsolutePath == "/session" ? HttpStatusCode.NoContent : HttpStatusCode.BadGateway));
    }

    public ViewModelListenerTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddHermesClientServices(new Uri("http://localhost/"));
        Services.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(() => new FakeWebsite()));
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    /// <summary>One of the view models can only be disposed asynchronously.</summary>
    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    /// <summary>
    /// Tests that there is exactly one listener while the component is open and none afterwards.
    /// </summary>
    [Theory]
    [MemberData(nameof(AllComponents))]
    public Task Component_Should_StopListening_When_Closed(Type component) =>
        (Task)GetType().GetMethod(nameof(OpenAndCloseAsync), BindingFlags.Instance | BindingFlags.NonPublic)!
            .MakeGenericMethod(component)
            .Invoke(this, null)!;

    private async Task OpenAndCloseAsync<TComponent>() where TComponent : IComponent
    {
        IRenderedComponent<TComponent> component = Render<TComponent>();
        object model = FindModel(typeof(TComponent))!.GetValue(component.Instance)!;
        Assert.Equal(1, CountListeners(model));

        await DisposeComponentsAsync();
        Assert.Equal(0, CountListeners(model));
    }

    private static PropertyInfo? FindModel(Type component) =>
        component.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(property => property.IsDefined(typeof(InjectAttribute)) && property.PropertyType.GetEvent(EVENT) is not null);

    private static int CountListeners(object model) =>
        (model.GetType().GetField(EVENT, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(model) as Delegate)
            ?.GetInvocationList().Length ?? 0;
}
