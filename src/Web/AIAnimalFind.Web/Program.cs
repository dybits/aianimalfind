using AIAnimalFind.Web.Components;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents();

var app = builder.Build();

app.MapStaticAssets();
app.MapRazorComponents<App>();

await app.RunAsync();
return 0;
