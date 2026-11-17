using Main.Application.Abstractions;
using Main.Application.Listings;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Matches;
using Main.Application.Listings.Search;
using Main.Application.Observability;
using Main.Application.Photos;
using Main.Infrastructure.Auth;
using Main.Infrastructure.Imaging;
using Main.Infrastructure.Outbox;
using Main.Infrastructure.Persistence;
using Main.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;

namespace Main.Infrastructure;

/// <summary>Registers the Main infrastructure services.</summary>
public static class DependencyInjection
{
    /// <summary>
    /// Adds the Main database context, the persistence ports, the photo store, the image pipeline, the Auth key retrieval and the
    /// validated options. Application start fails when a required setting is missing or carries a credential. Nothing connects to
    /// the database, to Blob Storage or to Auth here.
    /// </summary>
    public static IServiceCollection AddMainInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);
        services.AddMetrics();
        services.TryAddSingleton<MainMetrics>();

        services.AddOptions<MainDatabaseOptions>()
            .Configure(options => options.ConnectionString = configuration.GetConnectionString(MainDatabaseOptions.ConnectionStringName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<MainDatabaseOptions>, MainConnectionStringValidator>());

        services.AddOptions<DatabaseOptions>()
            .Bind(configuration.GetSection(DatabaseOptions.SectionName));

        services.AddOptions<ListingsOptions>()
            .Bind(configuration.GetSection(ListingsOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ListingsOptions>, ListingsOptionsValidator>());

        services.AddOptions<ChipMatchingOptions>()
            .Bind(configuration.GetSection(ChipMatchingOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ChipMatchingOptions>, ChipMatchingOptionsValidator>());

        services.AddOptions<StorageOptions>()
            .Bind(configuration.GetSection(StorageOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<StorageOptions>, StorageOptionsValidator>());

        services.AddOptions<AuthApiOptions>()
            .Bind(configuration.GetSection(AuthApiOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AuthApiOptions>, AuthApiOptionsValidator>());

        services.AddOptions<MainJwtOptions>()
            .Bind(configuration.GetSection(MainJwtOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<MainJwtOptions>, MainJwtOptionsValidator>());

        services.AddDbContext<MainDbContext>((serviceProvider, options) =>
        {
            var database = serviceProvider.GetRequiredService<IOptions<MainDatabaseOptions>>().Value;
            options.UseMainSqlServer(database.ConnectionString);
        });

        services.AddSingleton<ISequentialIdGenerator, EfSequentialIdGenerator>();
        services.AddScoped<IMainDatabaseProbe, MainDatabaseProbe>();
        services.AddScoped<IListingRepository, EfListingRepository>();
        services.AddScoped<IListingQueries, EfListingQueries>();
        services.AddScoped<IListingSearch, EfListingSearch>();
        services.AddScoped<IChipMatchQueries, EfChipMatchQueries>();
        services.AddScoped<IAiSignals, EfAiSignals>();
        services.AddScoped<IMatchDismissals, EfMatchDismissals>();
        services.AddScoped<IMatchSeen, EfMatchSeen>();
        services.AddScoped<IAuthorDirectory, EfAuthorDirectory>();
        services.AddScoped<IReportRepository, EfReportRepository>();
        services.AddScoped<IModerationQueries, EfModerationQueries>();
        services.AddScoped<IModerationAuditWriter, EfModerationAuditWriter>();
        services.AddScoped<IOutbox, OutboxWriter>();
        services.AddScoped<IListingStateOutboxStore, EfListingStateOutboxStore>();
        services.AddScoped<ListingStatePublisher>();
        services.AddScoped<IQuotaCounter, EfQuotaCounter>();
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
        services.AddScoped<IDatabaseMigrator, EfDatabaseMigrator>();
        services.AddScoped<MigrationRunner>();

        // Photos: one processing gate for the whole process, a private container reached with Entra only.
        services.AddSingleton<ImageProcessingGate>();
        services.AddSingleton<IImageProcessor, SkiaImageProcessor>();
        services.AddSingleton<IPhotoStore>(provider => BlobPhotoStoreFactory.Create(
            provider.GetRequiredService<IOptions<StorageOptions>>().Value,
            provider.GetRequiredService<IHostEnvironment>()));

        // The listing state documents (ADR-0016): one dispatcher is both the signal handlers call and the hosted service that delivers.
        services.AddSingleton<IListingStateWriter>(provider => BlobPhotoStoreFactory.CreateListingStateWriter(
            provider.GetRequiredService<IOptions<StorageOptions>>().Value,
            provider.GetRequiredService<IHostEnvironment>()));
        services.AddSingleton<IAiResultsReader>(provider => BlobPhotoStoreFactory.CreateAiResultsReader(
            provider.GetRequiredService<IOptions<StorageOptions>>().Value,
            provider.GetRequiredService<IHostEnvironment>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<BlobAiResultsReader>>()));
        services.AddSingleton<ListingStateDispatcher>();
        services.AddSingleton<IListingStateSignal>(provider => provider.GetRequiredService<ListingStateDispatcher>());
        services.AddHostedService(provider => provider.GetRequiredService<ListingStateDispatcher>());

        // Auth's signing keys: fetched lazily (Main starts without Auth), only from the configured address, no redirect, 64 KB cap.
        services.AddHttpClient(AuthJwksDocumentRetriever.ClientName, AuthJwksDocumentRetriever.Configure)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                UseCookies = false,
                AllowAutoRedirect = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(15),
            });
        services.AddSingleton<IDocumentRetriever, AuthJwksDocumentRetriever>();
        services.AddSingleton<AuthJwksRetriever>();

        // The live staff role check (ADR-0012 section 2): the caller's own token goes to Auth me - no redirect, no cookie, 64 KB cap, 5 s, no retry.
        services.AddHttpContextAccessor();
        services.AddHttpClient(AuthMeClient.ClientName, AuthMeClient.Configure)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                UseCookies = false,
                AllowAutoRedirect = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(15),
            });
        services.AddScoped<IAuthMeClient, AuthMeClient>();
        services.AddScoped<ICurrentStaffRoleChecker, CurrentStaffRoleChecker>();

        return services;
    }
}
