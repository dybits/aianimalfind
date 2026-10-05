using Auth.Api.Features;
using Auth.Api.Hosting;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options =>
{
    options.IncludeScopes = true;
    options.UseUtcTimestamp = true;
    options.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
});

builder.WebHost.ConfigureKestrel(AuthApiHostingExtensions.ConfigureKestrel);
builder.Services.AddAuthApi(builder.Configuration);

var app = builder.Build();

await app.ApplyMigrationsIfEnabledAsync();

app.UseAuthApi();

app.MapAuthHealthChecks();
app.MapAuthApiDocs();
app.MapAuthEndpoints();

await app.RunAsync();
