using Hermes.WebFrontend.Client;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

WebAssemblyHostBuilder? builder = WebAssemblyHostBuilder.CreateDefault(args);

// The website forwards API requests, so the app only needs its address.
builder.Services.AddHermesClientServices(new Uri(builder.HostEnvironment.BaseAddress));

await builder.Build().RunAsync();
