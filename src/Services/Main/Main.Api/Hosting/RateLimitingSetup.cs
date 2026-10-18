using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Main.Api.Hosting;

/// <summary>Registers the in-memory, per-instance rate limiter (risk R-10 in the design).</summary>
internal static class RateLimitingSetup
{
    public static IServiceCollection AddMainRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RateLimitingOptions>()
            .Bind(configuration.GetSection(RateLimitingOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<RateLimitingOptions>, RateLimitingOptionsValidator>();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = RateLimitRejectionWriter.WriteAsync;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(
                context => RateLimitPolicies.CreateContactPerIp(context, Settings(context)));
            options.AddPolicy(RateLimitPolicies.Write, context => RateLimitPolicies.CreateWrite(context, Settings(context)));
            options.AddPolicy(RateLimitPolicies.Upload, context => RateLimitPolicies.CreateUpload(context, Settings(context)));
            options.AddPolicy(RateLimitPolicies.Contact, context => RateLimitPolicies.CreateContact(context, Settings(context)));
            options.AddPolicy(RateLimitPolicies.Read, context => RateLimitPolicies.CreateRead(context, Settings(context)));
            options.AddPolicy(RateLimitPolicies.Search, context => RateLimitPolicies.CreateSearch(context, Settings(context)));
            options.AddPolicy(RateLimitPolicies.Photos, context => RateLimitPolicies.CreatePhotos(context, Settings(context)));
            options.AddPolicy(RateLimitPolicies.Moderation, context => RateLimitPolicies.CreateModeration(context, Settings(context)));
        });

        return services;
    }

    private static RateLimitingOptions Settings(HttpContext context) =>
        context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value;
}
