using System.Diagnostics;
using AIAnimalFind.Observability;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace AIAnimalFind.Observability.UnitTests;

public sealed class TelemetryPrivacyProcessorTests
{
    // The listener compares with a constant, never with the static field: a listener is called for every ActivitySource created
    // anywhere in the test process, also while this type's static field is still being initialised (CI run on PR 18).
    private const string SourceName = "AIAnimalFind.Tests.Privacy";
    private static readonly ActivitySource _source = new(SourceName);

    [Theory]
    [InlineData("client.address")]
    [InlineData("client.port")]
    [InlineData("network.peer.address")]
    [InlineData("network.peer.port")]
    [InlineData("http.client_ip")]
    [InlineData("net.peer.ip")]
    [InlineData("net.sock.peer.addr")]
    [Trait("AC", "FEAT-021/US-3/S1")]
    public void Client_address_tags_are_removed(string key)
    {
        var scrubbed = Run(ActivityKind.Server, (key, "203.0.113.7"), ("keep.me", "x"));

        scrubbed.GetTagItem(key).ShouldBeNull();
        scrubbed.GetTagItem("keep.me").ShouldBe("x");
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-3/S1")]
    public void User_agent_headers_query_and_identity_are_removed()
    {
        var scrubbed = Run(
            ActivityKind.Server,
            ("user_agent.original", "Mozilla/5.0"),
            ("http.request.header.authorization", "Bearer abc"),
            ("http.request.header.cookie", "a=b"),
            ("http.response.header.set-cookie", "a=b"),
            ("url.query", "token=secret"),
            ("enduser.id", "user-1"),
            ("enduser.role", "Admin"),
            ("http.route", "/listings/{id:guid}"),
            ("url.path", "/listings/1"));

        foreach (var key in new[] { "user_agent.original", "http.request.header.authorization", "http.request.header.cookie", "http.response.header.set-cookie", "url.query", "enduser.id", "enduser.role" })
        {
            scrubbed.GetTagItem(key).ShouldBeNull(key);
        }

        scrubbed.GetTagItem("http.route").ShouldBe("/listings/{id:guid}");
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-3/S2")]
    public void A_server_span_without_a_route_gets_the_unmatched_path()
    {
        var scrubbed = Run(ActivityKind.Server, ("url.path", "/wp-login.php?x=person@example.com"));

        scrubbed.GetTagItem("url.path").ShouldBe("/_unmatched");
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-3/S2")]
    public void A_server_span_with_a_route_keeps_its_path()
    {
        var scrubbed = Run(ActivityKind.Server, ("url.path", "/listings/3fa85f64"), ("http.route", "listings/{id:guid}"));

        scrubbed.GetTagItem("url.path").ShouldBe("/listings/3fa85f64");
    }

    [Theory]
    [InlineData("/not-found", 404)]
    [InlineData("not-found", 404)]
    [InlineData("/error", 500)]
    [InlineData("listings/{id:guid}", 404)]
    [Trait("AC", "FEAT-021/US-3/S2")]
    public void A_reexecuted_or_not_found_request_has_its_typed_path_replaced_but_keeps_the_route(string route, int status)
    {
        var scrubbed = Run(
            ActivityKind.Server,
            ("url.path", "/no-such/abc@example.com"),
            ("http.target", "/no-such/abc@example.com"),
            ("http.route", route),
            ("http.response.status_code", status));

        scrubbed.GetTagItem("url.path").ShouldBe("/_unmatched");
        scrubbed.GetTagItem("http.target").ShouldBe("/_unmatched");
        scrubbed.GetTagItem("http.route").ShouldBe(route);
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-3/S2")]
    public void A_matched_route_with_a_success_status_keeps_its_path()
    {
        var scrubbed = Run(ActivityKind.Server, ("url.path", "/listings/3fa85f64"), ("http.route", "listings/{id:guid}"), ("http.response.status_code", 200));

        scrubbed.GetTagItem("url.path").ShouldBe("/listings/3fa85f64");
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-3/S2")]
    public void A_client_span_path_is_not_replaced_by_the_unmatched_path()
    {
        var scrubbed = Run(ActivityKind.Client, ("url.path", "/api/x"));

        scrubbed.GetTagItem("url.path").ShouldBe("/api/x");
    }

    [Theory]
    [InlineData("https://gw.internal.example.azurecontainerapps.io/api/listings/1?x=1#frag", "https://gw.internal.example.azurecontainerapps.io/api/listings/1")]
    [InlineData("https://acct.blob.core.windows.net/photos/a.jpg?sig=SECRET", "https://acct.blob.core.windows.net/photos/a.jpg")]
    [InlineData("https://kv.vault.azure.net/secrets/x?api-version=7", "https://kv.vault.azure.net/secrets/x")]
    [InlineData("https://acs.communication.azure.com/emails:send", "https://acs.communication.azure.com/emails:send")]
    [InlineData("https://s.database.windows.net/x", "https://s.database.windows.net/x")]
    [InlineData("https://login.microsoftonline.com/tenant/oauth2/v2.0/token", "https://login.microsoftonline.com/tenant/oauth2/v2.0/token")]
    [InlineData("http://localhost:5001/api/x?q=1", "http://localhost:5001/api/x")]
    [Trait("AC", "FEAT-021/US-3/S3")]
    public void Platform_hosts_keep_their_path_without_query_or_fragment(string url, string expected)
    {
        Run(ActivityKind.Client, ("url.full", url)).GetTagItem("url.full").ShouldBe(expected);
    }

    [Theory]
    [InlineData("https://nominatim.openstreetmap.org/search?q=Main+Street+5&format=json", "https://nominatim.openstreetmap.org/")]
    [InlineData("https://tile.openstreetmap.org/12/2200/1343.png", "https://tile.openstreetmap.org/")]
    [InlineData("https://accounts.google.com/o/oauth2/v2/auth?client_id=x", "https://accounts.google.com/")]
    [InlineData("https://example.org:8443/a/b?c=d", "https://example.org:8443/")]
    [Trait("AC", "FEAT-021/US-3/S3")]
    public void External_hosts_are_reduced_to_scheme_host_and_port(string url, string expected)
    {
        Run(ActivityKind.Client, ("url.full", url)).GetTagItem("url.full").ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-3/S3")]
    public void A_lookalike_host_is_not_a_platform_host()
    {
        var scrubbed = Run(ActivityKind.Client, ("url.full", "https://evilazurecontainerapps.io/a?b=c"));

        scrubbed.GetTagItem("url.full").ShouldBe("https://evilazurecontainerapps.io/");
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-3/S3")]
    public void The_legacy_http_url_tag_follows_the_same_rule()
    {
        Run(ActivityKind.Client, ("http.url", "https://nominatim.openstreetmap.org/search?q=x")).GetTagItem("http.url")
            .ShouldBe("https://nominatim.openstreetmap.org/");
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-3/S3")]
    public void A_url_that_cannot_be_parsed_is_replaced()
    {
        Run(ActivityKind.Client, ("url.full", "not a url?secret=1")).GetTagItem("url.full").ShouldBe("invalid-url");
    }

    [Theory]
    [InlineData("db.query.text")]
    [InlineData("db.statement")]
    [Trait("AC", "FEAT-021/US-3/S1")]
    public void Sql_text_is_truncated_to_2048(string key)
    {
        var scrubbed = Run(ActivityKind.Client, (key, new string('x', 5000)));

        ((string)scrubbed.GetTagItem(key)!).Length.ShouldBe(TelemetryPrivacyProcessor.MaxSqlTextLength);
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-3/S1")]
    public void Short_sql_text_is_kept_and_parameters_are_removed()
    {
        var scrubbed = Run(
            ActivityKind.Client,
            ("db.query.text", "SELECT 1"),
            ("db.query.parameter.email", "a@b.c"),
            ("db.query.parameter.0", "x"),
            ("db.namespace", "main"),
            ("server.address", "sql.database.windows.net"));

        scrubbed.GetTagItem("db.query.text").ShouldBe("SELECT 1");
        scrubbed.GetTagItem("db.query.parameter.email").ShouldBeNull();
        scrubbed.GetTagItem("db.query.parameter.0").ShouldBeNull();
        scrubbed.GetTagItem("db.namespace").ShouldBe("main");
        scrubbed.GetTagItem("server.address").ShouldBe("sql.database.windows.net");
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-2/S1")]
    public void The_status_description_is_cleared_but_the_status_stays_error()
    {
        using var listener = Listen();
        using var activity = _source.StartActivity("x", ActivityKind.Server)!;
        activity.SetStatus(ActivityStatusCode.Error, "Person p@example.com not found");

        TelemetryPrivacyProcessor.Scrub(activity);

        activity.Status.ShouldBe(ActivityStatusCode.Error);
        activity.StatusDescription.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-3/S1")]
    public void Unknown_tags_are_left_alone()
    {
        var scrubbed = Run(ActivityKind.Server, ("http.response.status_code", 404), ("custom.thing", "value"), ("http.request.method", "GET"));

        scrubbed.GetTagItem("http.response.status_code").ShouldBe(404);
        scrubbed.GetTagItem("custom.thing").ShouldBe("value");
        scrubbed.GetTagItem("http.request.method").ShouldBe("GET");
    }

    [Fact]
    public void An_activity_without_tags_is_fine_and_null_is_ignored()
    {
        using var listener = Listen();
        using var activity = _source.StartActivity("x")!;
        var processor = new TelemetryPrivacyProcessor();

        Should.NotThrow(() => processor.OnEnd(activity));
        Should.NotThrow(() => processor.OnEnd(null!));
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-3/S1")]
    public void The_recorded_exception_event_has_type_and_stack_trace_but_no_message_when_exported()
    {
        var exported = new List<ActivityEvent>();
        using var provider = Sdk.CreateTracerProviderBuilder()
            .AddSource(_source.Name)
            .AddProcessor(new TelemetryPrivacyProcessor())
            .AddProcessor(new SimpleActivityExportProcessor(new CapturingExporter(a => exported.AddRange(a.Events))))
            .Build();

        using (var activity = _source.StartActivity("request", ActivityKind.Server)!)
        {
            try
            {
                throw new InvalidOperationException("Chip 985112345678901 belongs to person@example.com");
            }
            catch (InvalidOperationException ex)
            {
                ExceptionEvent.Record(activity, ex);
            }
        }

        var recorded = exported.ShouldHaveSingleItem();
        recorded.Name.ShouldBe("exception");
        var tags = recorded.Tags.ToDictionary(t => t.Key, t => t.Value);
        tags["exception.type"].ShouldBe(typeof(InvalidOperationException).FullName);
        tags["exception.stacktrace"].ShouldBeOfType<string>().ShouldNotContain("person@example.com");
        tags.ShouldNotContainKey("exception.message");
    }

    [Fact]
    public void Recording_without_an_activity_does_nothing() =>
        Should.NotThrow(() => ExceptionEvent.Record(null, new InvalidOperationException("x")));

    private static Activity Run(ActivityKind kind, params (string Key, object Value)[] tags)
    {
        using var listener = Listen();
        var activity = _source.StartActivity("span", kind)!;
        foreach (var (key, value) in tags)
        {
            activity.SetTag(key, value);
        }

        new TelemetryPrivacyProcessor().OnEnd(activity);
        activity.Stop();
        return activity;
    }

    private static ActivityListener Listen()
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private sealed class CapturingExporter(Action<Activity> capture) : BaseExporter<Activity>
    {
        public override ExportResult Export(in Batch<Activity> batch)
        {
            foreach (var activity in batch)
            {
                capture(activity);
            }

            return ExportResult.Success;
        }
    }
}
