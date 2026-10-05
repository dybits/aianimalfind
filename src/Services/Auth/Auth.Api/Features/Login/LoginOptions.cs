using Microsoft.Extensions.Options;

namespace Auth.Api.Features.Login;

/// <summary>Login settings, bound from the <c>Login</c> configuration section.</summary>
internal sealed class LoginOptions
{
    public const string SectionName = "Login";
    public const string MinResponseDurationKey = SectionName + ":MinResponseDuration";

    /// <summary>The lowest accepted <see cref="MinResponseDuration"/>.</summary>
    public static readonly TimeSpan MinimumFloor = TimeSpan.FromMilliseconds(100);

    /// <summary>The highest accepted <see cref="MinResponseDuration"/>.</summary>
    public static readonly TimeSpan MaximumFloor = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The shortest time a login answers (a 200 or a 401, never a 400). Every outcome waits until this time has passed,
    /// so the response time does not tell an unknown email, a wrong password and a locked account apart. It must be
    /// above the slowest real outcome (hashing plus the database writes), or the padding does not hide the difference.
    /// </summary>
    public TimeSpan MinResponseDuration { get; set; } = TimeSpan.FromMilliseconds(300);
}

/// <summary>Start-up validation of <see cref="LoginOptions"/>; the message names the key only.</summary>
internal sealed class LoginOptionsValidator : IValidateOptions<LoginOptions>
{
    public ValidateOptionsResult Validate(string? name, LoginOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.MinResponseDuration < LoginOptions.MinimumFloor || options.MinResponseDuration > LoginOptions.MaximumFloor
            ? ValidateOptionsResult.Fail($"Configuration '{LoginOptions.MinResponseDurationKey}' must be between 00:00:00.100 and 00:00:02.")
            : ValidateOptionsResult.Success;
    }
}

internal static class LoginOptionsSetup
{
    public static IServiceCollection AddAuthLoginOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<LoginOptions>()
            .Bind(configuration.GetSection(LoginOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<LoginOptions>, LoginOptionsValidator>();

        return services;
    }
}
