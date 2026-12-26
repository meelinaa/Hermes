WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// The same limit as in the API (H10).
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 64 * 1024);

builder.Services.AddRazorComponents()
    .AddInteractiveWebAssemblyComponents();

builder.Services.AddAuthorization();
builder.Services.AddHermesForwardedHeaders(builder.Configuration);
builder.Services.AddHermesApiProxy();
builder.Services.AddHermesSession();

WebApplication app = builder.Build();

// Must run first, so everything else sees the address of the visitor and whether they use HTTPS.
app.UseForwardedHeaders();
app.UseMiddleware<SecurityHeadersMiddleware>();

// The language that the visitor chose (hermes-language.js), or else the one of their browser.
app.UseRequestLocalization(options => options
    .SetDefaultCulture(AppLanguages.All[0])
    .AddSupportedCultures([.. AppLanguages.All])
    .AddSupportedUICultures([.. AppLanguages.All]));

if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}
else
{
    // Not a Blazor page. After an error, Blazor runs all components on the server, where the services of the app are missing.
    app.UseExceptionHandler(errors => errors.Run(context =>
    {
        context.Response.ContentType = "text/html; charset=utf-8";
        return context.Response.SendFileAsync(app.Environment.WebRootFileProvider.GetFileInfo("error.html"));
    }));
    app.UseHsts();
}

// Must run before the status code pages. Otherwise, they would replace its empty error responses.
app.UseMiddleware<AccessTokenMiddleware>();
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapHermesSession();
app.MapHermesApi();
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(Hermes.WebFrontend.Client._Imports).Assembly)
    // Everyone gets the app, because the page itself contains no user data. The app and the API check who is signed in.
    .AllowAnonymous();

app.Run();
