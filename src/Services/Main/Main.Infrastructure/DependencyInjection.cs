using AIAnimalFind.Email;
using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.ContactRequests.Expiry;
using Main.Application.Email;
using Main.Application.Erasure;
using Main.Application.Listings;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Delete;
using Main.Application.Listings.Matches;
using Main.Application.Listings.Retention;
using Main.Application.Listings.Search;
using Main.Application.MatchEmails;
using Main.Application.Moderation.MatchFeedback;
using Main.Application.Observability;
using Main.Application.Photos;
using Main.Application.Removal;
using Main.Infrastructure.Auth;
using Main.Infrastructure.ContactRequests;
using Main.Infrastructure.Email;
using Main.Infrastructure.Erasure;
using Main.Infrastructure.Identity;
using Main.Infrastructure.Imaging;
using Main.Infrastructure.MatchEmails;
using Main.Infrastructure.Outbox;
using Main.Infrastructure.Persistence;
using Main.Infrastructure.Retention;
using Main.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;

namespace Main.Infrastructure;

/// <summary>Registers the Main infrastructure services.</summary>
public static class DependencyInjection
{
    /// <summary>
    /// Adds the Main database context, the persistence ports, the photo store, the image pipeline, the Auth key retrieval and the
    /// validated options. Application start fails when a required setting is missing or carries a credential. Nothing connects to
    /// the database, to Blob Storage, to Auth or to the e-mail provider here.
    /// </summary>
    public static IServiceCollection AddMainInfrastructure(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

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

        services.AddOptions<MatchDisplayOptions>()
            .Bind(configuration.GetSection(MatchDisplayOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<MatchDisplayOptions>, MatchDisplayOptionsValidator>());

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

        services.AddOptions<ErasureOptions>()
            .Bind(configuration.GetSection(ErasureOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ErasureOptions>, ErasureOptionsValidator>());

        services.AddOptions<RetentionOptions>()
            .Bind(configuration.GetSection(RetentionOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<RetentionOptions>, RetentionOptionsValidator>());

        services.AddOptions<ContactRequestsOptions>()
            .Bind(configuration.GetSection(ContactRequestsOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ContactRequestsOptions>, ContactRequestsOptionsValidator>());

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
        services.AddScoped<IMatchConfirmations, EfMatchConfirmations>();
        services.AddScoped<IMatchSeen, EfMatchSeen>();
        services.AddScoped<IAuthorDirectory, EfAuthorDirectory>();
        services.AddScoped<IReportRepository, EfReportRepository>();
        services.AddScoped<IModerationQueries, EfModerationQueries>();
        services.AddScoped<IMatchFeedbackQueries, EfMatchFeedbackQueries>();
        services.AddScoped<IModerationAuditWriter, EfModerationAuditWriter>();
        services.AddScoped<OutboxWriter>();
        services.AddScoped<IOutbox>(provider => provider.GetRequiredService<OutboxWriter>());
        services.AddScoped<IListingStateOutboxStore, EfListingStateOutboxStore>();
        services.AddScoped<ListingStatePublisher>();
        services.AddScoped<IListingStatePass>(provider => provider.GetRequiredService<ListingStatePublisher>());
        services.AddScoped<IQuotaCounter, EfQuotaCounter>();
        services.AddScoped<IContactRequestRepository, EfContactRequestRepository>();
        services.AddScoped<IContactRequestQueries, EfContactRequestQueries>();
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();

        // Account erasure (FEAT-010): the data steps, the pending photo folders and the in-process retrier that finishes them.
        services.AddScoped<IUserErasureStore, EfUserErasureStore>();
        services.AddScoped<IRemovalCheckStore, EfRemovalCheckStore>();
        services.AddScoped<IPhotoFolderErasureStore, EfPhotoFolderErasureStore>();
        services.AddScoped<IPhotoFolderErasureProcessor, PhotoFolderErasureProcessor>();
        services.AddSingleton<PhotoFolderErasureSignal>();
        services.AddSingleton<IPhotoFolderErasureSignal>(provider => provider.GetRequiredService<PhotoFolderErasureSignal>());
        services.AddHostedService<PhotoFolderErasureRetrier>();
        services.AddEmailDispatch(configuration, environment);

        // Listing purge (FEAT-028, ADR-0039): deletes soft-deleted listings for good while Main is awake; no timer wakes a sleeping service.
        services.AddScoped<IListingPurgeStore, EfListingPurgeStore>();
        services.AddScoped<ListingPurgePass>();
        services.AddScoped<IListingPurgePass>(provider => provider.GetRequiredService<ListingPurgePass>());

        // Retention (FEAT-028): the same worker also dates old Closed listings, queues the warning e-mail and soft-deletes what is due before the purge.
        services.AddScoped<IRetentionStore, EfRetentionStore>();
        services.AddScoped<ListingDeletion>();
        services.AddScoped<RetentionPass>();
        services.AddScoped<IListingRetentionPass>(provider => provider.GetRequiredService<RetentionPass>());
        services.AddSingleton<ListingRetentionSignal>();
        services.AddSingleton<IListingRetentionSignal>(provider => provider.GetRequiredService<ListingRetentionSignal>());
        services.AddHostedService<ListingRetentionWorker>();

        // Contact request expiry (FEAT-011): stores overdue requests, purges old ones, sleeps without a timer while nothing is open.
        services.AddScoped<IContactRequestExpiryStore, EfContactRequestExpiryStore>();
        services.AddScoped<ContactRequestExpiryService>();
        services.AddScoped<IContactRequestExpiryPass>(provider => provider.GetRequiredService<ContactRequestExpiryService>());
        services.AddSingleton<ContactRequestExpirySignal>();
        services.AddSingleton<IContactRequestExpirySignal>(provider => provider.GetRequiredService<ContactRequestExpirySignal>());
        services.AddHostedService<ContactRequestExpiryWorker>();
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

    /// <summary>
    /// The match e-mails (FEAT-025, ADR-0037): the options, the ledger store, the eligibility queries, the blob lister of the AI result documents, the planner state and the
    /// hosted planner that sleeps between polls. Nothing connects to Azure here.
    /// </summary>
    private static IServiceCollection AddMatchEmailPlanner(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<MatchEmailOptions>()
            .Bind(configuration.GetSection(MatchEmailOptions.SectionName))
            .ValidateOnStart();
        services.AddMatchEmails();
        services.AddScoped<IMatchNoticeStore, EfMatchNoticeStore>();
        services.AddScoped<IMatchEligibilityQueries, EfMatchEligibilityQueries>();
        services.AddSingleton<IAiResultsChangeFeed>(provider => BlobPhotoStoreFactory.CreateAiResultsChangeFeed(
            provider.GetRequiredService<IOptions<StorageOptions>>().Value,
            provider.GetRequiredService<IHostEnvironment>(),
            provider.GetRequiredService<ILogger<BlobAiResultsChangeFeed>>()));
        services.AddSingleton<MatchMailSignal>();
        services.AddSingleton<IMatchMailSignal>(provider => provider.GetRequiredService<MatchMailSignal>());
        services.AddHostedService<MatchMailPlanner>();
        return services;
    }

    /// <summary>
    /// The outgoing e-mail of Main (FEAT-011, ADR-0023): the sender of the building block (ACS with the ADR-0008 credential chain, or the
    /// Pickup folder in Development - which never touches the credential), the dispatcher options, the outbox store, the address lookup, the
    /// templates, the send budget and the in-process dispatcher that sleeps while the outbox is empty. Nothing connects to Azure here.
    /// </summary>
    private static IServiceCollection AddEmailDispatch(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddEmailSender(configuration, AzureCredentialFactory.Create(environment), environment);
        services.AddEmailSendBudget(configuration);

        services.AddOptions<EmailOptions>()
            .Bind(configuration.GetSection(EmailOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<EmailOptions>, EmailOptionsValidator>());

        services.AddScoped<IEmailOutboxStore, EfEmailOutboxStore>();
        services.AddScoped<IEmailAddressLookup, EfEmailAddressLookup>();
        services.AddScoped<IEmailContextLookup, EfEmailContextLookup>();
        services.AddScoped<IMatchMailContextLookup, EfMatchMailContextLookup>();
        services.AddScoped<IRetentionMailContextLookup, EfRetentionMailContextLookup>();
        services.AddScoped<IRetentionNoticeStore, EfRetentionNoticeStore>();
        services.AddScoped<IEmailOutboxWriter, EfEmailOutboxWriter>();
        services.AddSingleton<EmailTemplateRenderer>();
        services.AddScoped<EmailDispatchService>();
        services.AddScoped<IEmailDispatchPass>(provider => provider.GetRequiredService<EmailDispatchService>());
        services.AddSingleton<EmailDispatchSignal>();
        services.AddSingleton<IEmailDispatchSignal>(provider => provider.GetRequiredService<EmailDispatchSignal>());
        services.AddHostedService<EmailDispatcher>();
        services.AddMatchEmailPlanner(configuration);

        return services;
    }
}
