using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Wren.Web;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<MainPage>("#app");
await builder.Build().RunAsync();
