using Auth.Api.Hosting;
using Auth.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options => options.IncludeScopes = true);

builder.Services.AddAuthInfrastructure(builder.Configuration);
builder.Services.AddAuthProblemDetails();
builder.Services.AddAuthHealthChecks();
builder.Services.AddAuthOpenApi();

var app = builder.Build();

app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseExceptionHandler();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseStatusCodePages();

app.MapAuthHealthChecks();
app.MapAuthApiDocs();

await app.RunAsync();
