using System.Xml.Linq;
using AIAnimalFind.Web.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Hosting;

/// <summary>
/// The Data Protection key ring of Web (FEAT-018 T8, US-7): credential plan, options, wiring, the start-up check and its decisions, the Development
/// fallback. No network: a fake wrap/unwrap pair and an in-memory store stand in for Key Vault and Blob Storage.
/// </summary>
public sealed class DataProtectionTests
{
    private const string BlobUri = "https://staianimalfinddevsdc2.blob.core.windows.net/dataprotection/web/keys.xml";
    private const string KeyUri = "https://kv-aianimalfind-dev-sdc2.vault.azure.net/keys/web-dataprotection";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IHostEnvironment Environment(string name)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns(name);
        return environment.Object;
    }

    private static IConfiguration Configuration(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(pair => new KeyValuePair<string, string?>(pair.Key, pair.Value))).Build();

    private static IConfiguration Both() => Configuration((WebDataProtectionOptions.BlobUriKey, BlobUri), (WebDataProtectionOptions.KeyUriKey, KeyUri));

    // ---- credential plan ----

    [Fact]
    [Trait("AC", "FEAT-018/US-5/S2")]
    public void CredentialPlan_Development_IsTheCliOnly() =>
        WebCredentialFactory.Plan(Environment("Development")).ShouldBe([WebCredentialKind.AzureCli]);

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [Trait("AC", "FEAT-018/US-5/S2")]
    public void CredentialPlan_Hosted_IsTheCliThenTheSystemAssignedIdentity(string environment) =>
        WebCredentialFactory.Plan(Environment(environment)).ShouldBe([WebCredentialKind.AzureCli, WebCredentialKind.ManagedIdentitySystemAssigned]);

    [Fact]
    [Trait("AC", "FEAT-018/US-5/S2")]
    public void CredentialPlan_NullEnvironment_Throws() => Should.Throw<ArgumentNullException>(() => WebCredentialFactory.Plan(null!));

    [Fact]
    [Trait("AC", "FEAT-018/US-5/S2")]
    public void CredentialPlan_FromAFlag_MatchesTheEnvironmentForm()
    {
        WebCredentialFactory.Plan(true).ShouldBe([WebCredentialKind.AzureCli]);
        WebCredentialFactory.Plan(false).Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-5/S2")]
    public void NoWebSourceFile_UsesTheDefaultAzureCredential()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Web", "AIAnimalFind.Web"));
        Directory.Exists(root).ShouldBeTrue();

        var offenders = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => File.ReadAllText(path).Contains("new DefaultAzureCredential", StringComparison.Ordinal))
            .ToList();

        offenders.ShouldBeEmpty();
    }

    // ---- options ----

    private static ValidateOptionsResult Validate(string environment, string? blob, string? key) =>
        new WebDataProtectionOptionsValidator(Environment(environment)).Validate(null, new WebDataProtectionOptions { BlobUri = blob, KeyUri = key });

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S7")]
    public void Options_DevelopmentWithNothingSet_IsValid() => Validate("Development", null, null).Succeeded.ShouldBeTrue();

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S7")]
    public void Options_DevelopmentWithBothSet_IsValid() => Validate("Development", BlobUri, KeyUri).Succeeded.ShouldBeTrue();

    [Theory]
    [InlineData(BlobUri, null)]
    [InlineData(null, KeyUri)]
    [Trait("AC", "FEAT-018/US-7/S7")]
    public void Options_DevelopmentWithOnlyOneSet_IsRefused(string? blob, string? key) =>
        Validate("Development", blob, key).Failures.ShouldBe(["DataProtection:BlobUri and DataProtection:KeyUri must be set together or both left out."]);

    [Fact]
    [Trait("AC", "FEAT-018/US-5/S4")]
    public void Options_HostedMissing_IsRefused_NamingBothKeys() =>
        Validate("Production", null, null).Failures.ShouldBe(["DataProtection:BlobUri is required outside Development.", "DataProtection:KeyUri is required outside Development."]);

    [Theory]
    [InlineData("http://staianimalfind.blob.core.windows.net/dataprotection/keys.xml")]
    [InlineData("/dataprotection/keys.xml")]
    [InlineData("https://user:pw@staianimalfind.blob.core.windows.net/dataprotection/keys.xml")]
    [InlineData("https://staianimalfind.blob.core.windows.net/dataprotection/keys.xml?sig=abc")]
    [InlineData("https://staianimalfind.blob.core.windows.net/")]
    [Trait("AC", "FEAT-018/US-5/S4")]
    public void Options_HostedBadBlobAddress_IsRefused_WithoutPrintingTheValue(string blob)
    {
        var result = Validate("Production", blob, KeyUri);

        result.Failures.ShouldHaveSingleItem().ShouldBe("DataProtection:BlobUri must be an absolute https address with a path, without credentials, query or fragment.");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S3")]
    public void Options_HostedComplete_IsValid() => Validate("Production", BlobUri, KeyUri).Succeeded.ShouldBeTrue();

    [Fact]
    public void Options_WithoutAnEnvironment_CountsAsDevelopment()
    {
        new WebDataProtectionOptionsValidator().Validate(null, new WebDataProtectionOptions()).Succeeded.ShouldBeTrue();
        Should.Throw<ArgumentNullException>(() => new WebDataProtectionOptionsValidator().Validate(null, null!));
    }

    // ---- wiring ----

    private static KeyManagementOptions KeyOptions(IConfiguration configuration, string environment)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddWebDataProtection(configuration, Environment(environment));
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<KeyManagementOptions>>().Value;
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S7")]
    public void Wiring_DevelopmentWithNothingConfigured_KeepsTheLocalRing_AndTouchesNoAzureResource()
    {
        var options = KeyOptions(Configuration(), "Development");

        options.XmlRepository.ShouldBeNull();
        options.XmlEncryptor.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S1")]
    public void Wiring_Hosted_PersistsToBlobStorage_AndWrapsWithTheVaultKey()
    {
        var options = KeyOptions(Both(), "Production");

        options.XmlRepository.ShouldNotBeNull().GetType().Name.ShouldBe("AzureBlobXmlRepository");
        options.XmlEncryptor.ShouldNotBeNull().GetType().Name.ShouldContain("KeyVault");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S4")]
    public void Wiring_DevelopmentWithAzureConfigured_WrapsTheStoreInTheFallback()
    {
        var options = KeyOptions(Both(), "Development");

        options.XmlRepository.ShouldBeOfType<FallbackXmlRepository>();
        options.XmlEncryptor.ShouldBeOfType<FallbackXmlEncryptor>();
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S3")]
    public void Wiring_HostedWithNothingConfigured_UsesNoAzureStore_AndTheOptionsValidationEndsTheStart()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddWebDataProtection(Configuration(), Environment("Production"));
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlRepository.ShouldBeNull();
        var failure = Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<WebDataProtectionOptions>>().Value);
        failure.Failures.ShouldBe(["DataProtection:BlobUri is required outside Development.", "DataProtection:KeyUri is required outside Development."]);
    }

    [Fact]
    public void Wiring_NullArguments_Throw()
    {
        Should.Throw<ArgumentNullException>(() => DataProtectionSetup.AddWebDataProtection(null!, Configuration()));
        Should.Throw<ArgumentNullException>(() => new ServiceCollection().AddWebDataProtection(null!));
    }

    // ---- the check against the real framework (fake wrap/unwrap, in-memory store) ----

    private sealed class Wrap
    {
        public bool CanUnwrap { get; set; } = true;
    }

    private sealed class FakeEncryptor : IXmlEncryptor
    {
        public EncryptedXmlInfo Encrypt(XElement plaintextElement) =>
            new(new XElement("wrapped", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(plaintextElement.ToString()))), typeof(FakeDecryptor));
    }

    private sealed class FakeDecryptor(IServiceProvider services) : IXmlDecryptor
    {
        public XElement Decrypt(XElement encryptedElement) =>
            services.GetRequiredService<Wrap>().CanUnwrap
                ? XElement.Parse(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(encryptedElement.Value)))
                : throw new InvalidOperationException("the wrapping key cannot be used");
    }

    private sealed class MemoryStore : IXmlRepository
    {
        public List<XElement> Items { get; } = [];

        public bool Unreachable { get; set; }

        public IReadOnlyCollection<XElement> GetAllElements() =>
            Unreachable ? throw new IOException("storage unreachable") : [.. Items];

        public void StoreElement(XElement element, string friendlyName)
        {
            if (Unreachable)
            {
                throw new IOException("storage unreachable");
            }

            Items.Add(element);
        }
    }

    private static ServiceProvider Ring(MemoryStore store, Wrap wrap)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(wrap);
        services.AddDataProtection().SetApplicationName("test").AddKeyManagementOptions(o =>
        {
            o.XmlRepository = store;
            o.XmlEncryptor = new FakeEncryptor();
        });
        services.AddSingleton<IKeyRingCheck, KeyRingCheck>();
        return services.BuildServiceProvider();
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S1")]
    public async Task Check_EmptyStore_CreatesTheRing_AndRoundTrips()
    {
        var store = new MemoryStore();
        await using var provider = Ring(store, new Wrap());

        await provider.GetRequiredService<IKeyRingCheck>().CheckAsync(Ct);

        store.Items.Count.ShouldBe(1, "the first key is written to the store by the round trip");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S1")]
    public async Task Check_StoredRingThatCanBeUnwrapped_PassesWithoutANewKey()
    {
        var store = new MemoryStore();
        var wrap = new Wrap();
        await using (var first = Ring(store, wrap))
        {
            await first.GetRequiredService<IKeyRingCheck>().CheckAsync(Ct);
        }

        await using var restarted = Ring(store, wrap);
        await restarted.GetRequiredService<IKeyRingCheck>().CheckAsync(Ct);

        store.Items.Count.ShouldBe(1, "a restart reads the stored ring and creates nothing");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S6")]
    public async Task Check_StoredRingThatCannotBeUnwrapped_Fails_AndCreatesNoNewKey()
    {
        var store = new MemoryStore();
        var wrap = new Wrap();
        await using (var first = Ring(store, wrap))
        {
            await first.GetRequiredService<IKeyRingCheck>().CheckAsync(Ct);
        }

        wrap.CanUnwrap = false;
        await using var restarted = Ring(store, wrap);
        var failure = await Should.ThrowAsync<KeyRingUnusableException>(() => restarted.GetRequiredService<IKeyRingCheck>().CheckAsync(Ct));

        failure.Reason.ShouldBe(KeyRingFailure.KeysNotUnwrappable);
        store.Items.Count.ShouldBe(1, "the framework would have silently created a second key here; the check stops before that");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S4")]
    public async Task Check_StorageUnreachable_Fails_WithAFixedCode()
    {
        var store = new MemoryStore { Unreachable = true };
        await using var provider = Ring(store, new Wrap());

        var failure = await Should.ThrowAsync<KeyRingUnusableException>(() => provider.GetRequiredService<IKeyRingCheck>().CheckAsync(Ct));

        failure.Reason.ShouldBe(KeyRingFailure.StorageUnreachable);
        failure.Message.ShouldNotContain("unreachable storage");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S4")]
    public async Task Check_Cancellation_Propagates()
    {
        await using var provider = Ring(new MemoryStore(), new Wrap());
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => provider.GetRequiredService<IKeyRingCheck>().CheckAsync(cts.Token));
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S6")]
    public async Task Check_AllKeysRevoked_IsNotAnUnwrapFailure_ANewKeyIsFine()
    {
        var keys = new Mock<IKeyManager>();
        var revoked = new Mock<IKey>();
        revoked.SetupGet(k => k.IsRevoked).Returns(true);
        keys.Setup(k => k.GetAllKeys()).Returns([revoked.Object]);
        var check = new KeyRingCheck(keys.Object, new EphemeralDataProtectionProvider(), NullLogger<KeyRingCheck>.Instance);

        await check.CheckAsync(Ct);
        revoked.Verify(k => k.CreateEncryptor(), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S6")]
    public async Task Check_SomeKeysUnwrappable_Passes()
    {
        var good = new Mock<IKey>();
        good.SetupGet(k => k.IsRevoked).Returns(false);
        good.Setup(k => k.CreateEncryptor()).Returns(Mock.Of<Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption.IAuthenticatedEncryptor>());
        var bad = new Mock<IKey>();
        bad.SetupGet(k => k.IsRevoked).Returns(false);
        bad.Setup(k => k.CreateEncryptor()).Throws<InvalidOperationException>();
        var keys = new Mock<IKeyManager>();
        keys.Setup(k => k.GetAllKeys()).Returns([bad.Object, good.Object]);

        await new KeyRingCheck(keys.Object, new EphemeralDataProtectionProvider(), NullLogger<KeyRingCheck>.Instance).CheckAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S4")]
    public async Task Check_RoundTripReturningSomethingElse_Fails()
    {
        var keys = new Mock<IKeyManager>();
        keys.Setup(k => k.GetAllKeys()).Returns([]);
        var wrong = new Mock<IDataProtector>();
        wrong.Setup(p => p.CreateProtector(It.IsAny<string>())).Returns(wrong.Object);
        wrong.Setup(p => p.Protect(It.IsAny<byte[]>())).Returns([1, 2, 3]);
        wrong.Setup(p => p.Unprotect(It.IsAny<byte[]>())).Returns([9, 9, 9]);
        var provider = new Mock<IDataProtectionProvider>();
        provider.Setup(p => p.CreateProtector(It.IsAny<string>())).Returns(wrong.Object);

        var failure = await Should.ThrowAsync<KeyRingUnusableException>(() => new KeyRingCheck(keys.Object, provider.Object, NullLogger<KeyRingCheck>.Instance).CheckAsync(Ct));

        failure.Reason.ShouldBe(KeyRingFailure.RoundTripFailed);
    }

    // ---- the start-up decision (IKeyRingCheck mocked) ----

    private static ServiceProvider Decision(Mock<IKeyRingCheck> check)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(check.Object);
        return services.BuildServiceProvider();
    }

    private static Mock<IKeyRingCheck> Failing(KeyRingFailure reason)
    {
        var check = new Mock<IKeyRingCheck>(MockBehavior.Strict);
        check.Setup(c => c.CheckAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new KeyRingUnusableException(reason));
        return check;
    }

    [Theory]
    [InlineData("StorageUnreachable")]
    [InlineData("KeysNotUnwrappable")]
    [Trait("AC", "FEAT-018/US-7/S4")]
    public async Task Startup_Hosted_CheckFailure_EndsTheStart_WithAValueFreeLine(string code)
    {
        var reason = Enum.Parse<KeyRingFailure>(code);
        await using var provider = Decision(Failing(reason));

        var failure = await Should.ThrowAsync<StartupConfigurationException>(() => provider.EnsureKeyRingIsUsableAsync(Environment("Production"), Both(), Ct));

        failure.Message.ShouldContain(reason.ToString());
        failure.Message.ShouldContain("DataProtection:BlobUri");
        failure.Message.ShouldNotContain("blob.core.windows.net");
        failure.Message.ShouldNotContain("vault.azure.net");
        StartupFailureReporter.TryDescribe(failure, out var line).ShouldBeTrue();
        line.ShouldBe(failure.Message);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S3")]
    public async Task Startup_Hosted_RunsTheCheck_AndPassesWhenItPasses()
    {
        var check = new Mock<IKeyRingCheck>(MockBehavior.Strict);
        check.Setup(c => c.CheckAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        await using var provider = Decision(check);

        await provider.EnsureKeyRingIsUsableAsync(Environment("Production"), Both(), Ct);

        check.Verify(c => c.CheckAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S7")]
    public async Task Startup_DevelopmentWithNothingConfigured_NeverRunsTheCheck()
    {
        var check = new Mock<IKeyRingCheck>(MockBehavior.Strict);
        await using var provider = Decision(check);

        await provider.EnsureKeyRingIsUsableAsync(Environment("Development"), Configuration(), Ct);

        check.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S4")]
    public async Task Startup_DevelopmentWithAzureConfigured_CheckFailure_LogsAnError_AndContinues()
    {
        var logs = new CapturingLoggerFactory();
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(logs);
        services.AddSingleton(Failing(KeyRingFailure.StorageUnreachable).Object);
        await using var provider = services.BuildServiceProvider();

        await provider.EnsureKeyRingIsUsableAsync(Environment("Development"), Both(), Ct);

        logs.Entries.ShouldHaveSingleItem().ShouldBe((LogLevel.Error, 7703));
    }

    [Fact]
    public async Task Startup_NullArguments_Throw()
    {
        await using var provider = new ServiceCollection().BuildServiceProvider();

        await Should.ThrowAsync<ArgumentNullException>(() => DataProtectionSetup.EnsureKeyRingIsUsableAsync(null!, Environment("Production"), Configuration(), Ct));
        await Should.ThrowAsync<ArgumentNullException>(() => provider.EnsureKeyRingIsUsableAsync(null!, Configuration(), Ct));
        await Should.ThrowAsync<ArgumentNullException>(() => provider.EnsureKeyRingIsUsableAsync(Environment("Production"), null!, Ct));
    }

    // ---- the Development fallback ----

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S4")]
    public void Fallback_StoreFailure_MovesTheRingToMemory_AndLogsOnce()
    {
        var store = new MemoryStore { Unreachable = true };
        var logs = new CapturingLoggerFactory();
        var fallback = new FallbackXmlRepository(store, logs.CreateLogger("x"));

        fallback.GetAllElements().ShouldBeEmpty();
        fallback.StoreElement(new XElement("key"), "k");
        fallback.StoreElement(new XElement("key2"), "k2");

        fallback.FailedOver.ShouldBeTrue();
        fallback.GetAllElements().Count.ShouldBe(2);
        logs.Entries.Count.ShouldBe(1, "the error is logged once, not per call");
        store.Items.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S4")]
    public void Fallback_WorkingStore_IsUsedAsIs()
    {
        var store = new MemoryStore();
        var fallback = new FallbackXmlRepository(store, NullLogger.Instance);

        fallback.StoreElement(new XElement("key"), "k");

        fallback.FailedOver.ShouldBeFalse();
        store.Items.Count.ShouldBe(1);
        fallback.GetAllElements().Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S4")]
    public void Fallback_Encryptor_WrapsWhileTheStoreWorks_AndStoresPlainAfterAFailover()
    {
        var store = new MemoryStore { Unreachable = true };
        var fallback = new FallbackXmlRepository(store, NullLogger.Instance);
        var encryptor = new FallbackXmlEncryptor(new FakeEncryptor(), fallback);

        encryptor.Encrypt(new XElement("a")).DecryptorType.ShouldBe(typeof(FakeDecryptor));
        _ = fallback.GetAllElements();
        encryptor.Encrypt(new XElement("a")).DecryptorType.ShouldBe(typeof(NullXmlDecryptor));
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S4")]
    public void Fallback_Encryptor_WhenTheVaultKeyCannotWrap_StoresPlainInMemoryOnly()
    {
        var failing = new Mock<IXmlEncryptor>();
        failing.Setup(e => e.Encrypt(It.IsAny<XElement>())).Throws<InvalidOperationException>();
        var store = new MemoryStore();
        var repository = new FallbackXmlRepository(store, NullLogger.Instance);
        var encryptor = new FallbackXmlEncryptor(failing.Object, repository);

        var info = encryptor.Encrypt(new XElement("a"));
        repository.StoreElement(info.EncryptedElement, "key");

        info.DecryptorType.ShouldBe(typeof(NullXmlDecryptor));
        repository.FailedOver.ShouldBeTrue("the ring moves to memory before the unwrapped key is stored");
        store.Items.ShouldBeEmpty("SEC-018-01: a plaintext key never reaches the working store");
        repository.GetAllElements().Count.ShouldBe(1);
    }

    // ---- a cookie from another ring ----

    private static ServiceProvider WebWithRing(MemoryStore store)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddWeb(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AuthApi:BaseUrl"] = "https://localhost:7101/",
            ["MainApi:BaseUrl"] = "https://localhost:7301/",
        }).Build());
        services.Configure<KeyManagementOptions>(o =>
        {
            o.XmlRepository = store;
            o.XmlEncryptor = null;
        });
        return services.BuildServiceProvider();
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-7/S5")]
    public void Cookie_ProtectedByAKeyThatIsNotInTheRing_IsNoTicket_NoException()
    {
        using var oldRevision = WebWithRing(new MemoryStore());
        var format = oldRevision.GetRequiredService<IOptionsMonitor<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>>()
            .Get(AIAnimalFind.Web.Auth.SessionCookie.Scheme).TicketDataFormat;
        var principal = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([new System.Security.Claims.Claim("sub", "user")], AIAnimalFind.Web.Auth.SessionCookie.Scheme));
        var cookie = format.Protect(new Microsoft.AspNetCore.Authentication.AuthenticationTicket(principal, AIAnimalFind.Web.Auth.SessionCookie.Scheme));

        // A new revision with another ring (a vault key or a storage change): the cookie cannot be unprotected, which means no ticket.
        using var newRevision = WebWithRing(new MemoryStore());
        var otherFormat = newRevision.GetRequiredService<IOptionsMonitor<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>>()
            .Get(AIAnimalFind.Web.Auth.SessionCookie.Scheme).TicketDataFormat;

        otherFormat.Unprotect(cookie).ShouldBeNull();
        format.Unprotect(cookie).ShouldNotBeNull("the same ring still reads its own cookie");
    }

    private sealed class CapturingLoggerFactory : ILoggerFactory
    {
        public List<(LogLevel Level, int Id)> Entries { get; } = [];

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) => new Capturing(Entries);

        public void Dispose()
        {
        }

        private sealed class Capturing(List<(LogLevel Level, int Id)> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                entries.Add((logLevel, eventId.Id));
        }
    }
}
