using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Auth.Api.Hosting;

/// <summary>Registers the in-memory, per-instance rate limiter (risk R5 in the design).</summary>
internal static class RateLimitingSetup
{
    public static IServiceCollection AddAuthRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RateLimitingOptions>()
            .Bind(configuration.GetSection(RateLimitingOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = RateLimitRejectionWriter.WriteAsync;
            options.AddPolicy(RateLimitPolicies.Register, context => RateLimitPolicies.CreateRegister(context, Settings(context)));
            options.AddPolicy(RateLimitPolicies.Login, context => RateLimitPolicies.CreateLogin(context, Settings(context)));
            options.AddPolicy(RateLimitPolicies.Refresh, context => RateLimitPolicies.CreateRefresh(context, Settings(context)));
            options.AddPolicy(RateLimitPolicies.Google, context => RateLimitPolicies.CreateGoogle(context, Settings(context)));
            options.AddPolicy(RateLimitPolicies.RoleManagement, context => RateLimitPolicies.CreateRoleManagement(context, Settings(context)));
            options.AddPolicy(RateLimitPolicies.AccountDeletion, context => RateLimitPolicies.CreateAccountDeletion(context, Settings(context)));
            options.AddPolicy(RateLimitPolicies.AccountDeletionInfo, context => RateLimitPolicies.CreateAccountDeletionInfo(context, Settings(context)));
            options.AddPolicy(RateLimitPolicies.EmailVerificationConfirm, context => RateLimitPolicies.CreateEmailVerificationConfirm(context, Settings(context)));
            options.AddPolicy(RateLimitPolicies.EmailVerificationResend, context => RateLimitPolicies.CreateEmailVerificationResend(context, Settings(context)));
        });

        return services;
    }

    private static RateLimitingOptions Settings(HttpContext context) =>
        context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value;
}
