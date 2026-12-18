using AIAnimalFind.Email;
using Auth.Api.Features.AccountDeletion;
using Auth.Api.Features.CurrentUser;
using Auth.Api.Features.EmailVerification;
using Auth.Api.Features.GoogleSignIn;
using Auth.Api.Features.Jwks;
using Auth.Api.Features.Login;
using Auth.Api.Features.Logout;
using Auth.Api.Features.Refresh;
using Auth.Api.Features.Register;
using Auth.Api.Features.Users;
using Auth.Api.Hosting.KeyVault;
using Auth.Infrastructure;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.EmailVerification;
using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.UnverifiedRemoval;
using FluentValidation;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Auth.Api.Hosting;

/// <summary>Composition of the Auth API: service registration and the middleware pipeline. <c>Program</c> only calls these.</summary>
internal static class AuthApiHostingExtensions
{
    public static IServiceCollection AddAuthApi(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services.AddAuthInfrastructure(configuration);
        services.AddDevelopmentDatabaseOverride(configuration, environment);
        services.AddHttpContextAccessor();
        services.AddSingleton<IClientIpAccessor, HttpContextClientIpAccessor>();
        services.AddAuthJson();
        services.AddAuthProblemDetails();
        services.AddAuthHealthChecks();
        services.AddAuthOpenApi();
        services.AddAuthJwtAuthentication();
        services.AddAuthRateLimiting(configuration);
        services.AddAuthLoginOptions(configuration);
        services.AddAuthForwardedHeaders(configuration);

        // SEC: match the Web app's HSTS (max-age=31536000; includeSubDomains) instead of the framework default (30 days, no subdomains),
        // so every edge of the system advertises the same one-year HTTPS-only policy. UseHsts() (non-Development) emits it.
        services.AddHsts(options =>
        {
            options.MaxAge = TimeSpan.FromDays(365);
            options.IncludeSubDomains = true;
        });

        services.AddAuthHandlers();

        // FEAT-010: finishes the erasure calls to Main that failed right after a deletion. Reads the database only while rows are pending.
        services.AddHostedService<ErasureDeliveryRetrier>();

        // FEAT-040: the automatic removal of accounts whose e-mail address is never verified. Runs only while Auth is awake; the options and the
        // services come with AddAuthInfrastructure. No endpoint starts, lists or skips a removal.
        services.AddHostedService<UnverifiedRemovalWorker>();

        // FEAT-012: the account-deletion confirmation e-mail. The e-mail block (ACS with Auth's ADR-0008 credential chain, or the Pickup folder in
        // Development - which never touches the credential), Auth's share of the managed-domain budget (1 per minute, 2 per hour) and the
        // dispatcher that sleeps while no confirmation is stored. Non-secret settings only; nothing connects to Azure here.
        services.AddEmailSender(configuration, KeyVaultCredentialFactory.Create(environment), environment);
        services.AddEmailSendBudget(configuration);
        services.AddHostedService<DeletionConfirmationDispatcher>();

        // FEAT-013: e-mail verification on password registration. Shares the e-mail sender and Auth's send budget with the deletion confirmation.
        services.AddEmailVerification(configuration);

        return services;
    }

    /// <summary>
    /// Kestrel limits: no <c>Server</c> header (SEC-A-02) and an 8 KB request body limit, which also covers bodies
    /// sent without a <c>Content-Length</c>.
    /// </summary>
    public static void ConfigureKestrel(KestrelServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.AddServerHeader = false;
        options.Limits.MaxRequestBodySize = RequestBodyLimitMiddleware.MaxBodyBytes;
    }

    /// <summary>
    /// The middleware order: forwarded headers first (so HSTS, HTTPS redirection and the rate limiter see the real
    /// scheme and client IP), then security headers, error handling, status pages, body limit, authentication, rate limiter
    /// and authorization. Authentication runs before the rate limiter so that the role management limit can follow the
    /// authenticated caller (<c>sub</c>) instead of the IP; authorization stays after the limiter, so denied calls are throttled
    /// too. The other policies still partition by client IP only.
    /// </summary>
    public static WebApplication UseAuthApi(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        ForwardedHeadersSetup.WarnIfNoTrustedProxy(
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Auth.Api.ForwardedHeaders"),
            app.Environment,
            app.Configuration);
        ForwardedHeadersSetup.LogTrustedSummary(
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Auth.Api.ForwardedHeaders"),
            app.Configuration);

        app.UseForwardedHeaders();
        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.UseExceptionHandler();

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
            app.UseHttpsRedirection();
        }

        app.UseStatusCodePages();
        app.UseMiddleware<RequestBodyLimitMiddleware>();
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();

        return app;
    }

    private static IServiceCollection AddAuthHandlers(this IServiceCollection services)
    {
        services.AddValidatorsFromAssemblyContaining<RegisterRequestValidator>(includeInternalTypes: true);

        services.AddScoped<JwksHandler>();
        services.AddSingleton<DummyPasswordHash>();
        services.AddScoped<RegisterHandler>();
        services.AddScoped<ConfirmEmailVerificationHandler>();
        services.AddScoped<ResendEmailVerificationHandler>();
        services.AddScoped<LoginHandler>();
        services.AddScoped<GoogleSignInHandler>();
        services.AddScoped<RefreshHandler>();
        services.AddScoped<LogoutHandler>();
        services.AddScoped<MeHandler>();
        services.AddScoped<RoleChangeProcessor>();
        services.AddScoped<GrantRoleHandler>();
        services.AddScoped<RevokeRoleHandler>();
        services.AddScoped<ListUsersHandler>();
        services.AddScoped<GetDeletionInfoHandler>();
        services.AddScoped<DeleteAccountHandler>();

        return services;
    }
}
