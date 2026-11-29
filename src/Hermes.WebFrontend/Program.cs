using Hermes.WebFrontend.Components;
using Hermes.WebFrontend.Hosting;
using Hermes.WebFrontend.Middleware;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveWebAssemblyComponents();

builder.Services.AddAuthorization();
builder.Services.AddHermesForwardedHeaders(builder.Configuration);
builder.Services.AddHermesApiProxy();

var app = builder.Build();

// Must run first, so everything else sees the address of the visitor and whether they use HTTPS.
app.UseForwardedHeaders();
app.UseMiddleware<SecurityHeadersMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapHermesApi();
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(Hermes.WebFrontend.Client._Imports).Assembly)
    // The tokens only exist in the browser, so the server cannot know who is signed in. It serves the app to everyone,
    // because the page contains no user data. The app and the API check the sign-in.
    .AllowAnonymous();

app.Run();
