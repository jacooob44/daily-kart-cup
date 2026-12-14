using DailyKartCup.Web;
using DailyKartCup.Web.Game;
using DailyKartCup.Web.Online;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

// This runs inside the browser (WebAssembly). It is the "Main" of the game page.
var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// The API is served from the same address as the game, so no CORS or URL setup is needed.
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddScoped<LocalStore>();
builder.Services.AddScoped<OnlineService>();

await builder.Build().RunAsync();
