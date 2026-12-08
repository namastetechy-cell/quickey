using System.Net;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using Quickey.Core.Licensing;
using Quickey.Core.Operations;

namespace Quickey.Core.Tests;

public class LicensingTests : IDisposable
{
    private static readonly LicenseServer Server = new(LicenseServer.Test, ["pdt_ours", "pdt_ours_india"]);

    private readonly TempFolder _temp = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 10, 23, 9, 0, 0, TimeSpan.Zero));
    private readonly FakeHandler _server = new();
    private readonly MemoryStore _store = new();

    public void Dispose() => _temp.Dispose();

    private LicenseManager Manager() => new(new DodoLicenseClient(new HttpClient(_server), Server, _clock), _store, _clock);

    private static string Activated(string product) => $$$"""
        {"id":"lki_1","business_id":"bus_1","name":"My-PC","license_key_id":"lic_1","created_at":"2026-10-23T09:00:00Z",
         "product":{"product_id":"{{{product}}}","name":"Quickey Pro"},
         "customer":{"customer_id":"cus_1","email":"buyer@example.com","name":"Asha"}}
        """;

    [Theory]
    [InlineData("pdt_ours")]
    [InlineData("pdt_ours_india")]
    public async Task Activating_a_good_key_makes_the_pc_pro(string product)
    {
        _server.Reply(Activated(product), HttpStatusCode.Created);
        var manager = Manager();

        var result = await manager.ActivateAsync("  KEY-123 ", "My-PC");

        Assert.True(result.Success);
        Assert.True(manager.IsPro);
        Assert.Equal(new LicenseRecord("KEY-123", "lki_1", "buyer@example.com", _clock.GetUtcNow()), _store.Record);
        Assert.Equal("https://test.dodopayments.com/licenses/activate", _server.Paths[0]);
        Assert.Contains("\"license_key\":\"KEY-123\"", _server.Bodies[0]);
        Assert.Contains("\"name\":\"My-PC\"", _server.Bodies[0]);
    }

    [Fact]
    public async Task Rejects_and_releases_a_key_from_another_product()
    {
        _server.Reply(Activated("pdt_someone_else"), HttpStatusCode.Created);
        _server.Reply("{}");
        var manager = Manager();

        var result = await manager.ActivateAsync("OTHER", "My-PC");

        Assert.False(result.Success);
        Assert.False(manager.IsPro);
        Assert.EndsWith("/licenses/deactivate", _server.Paths[1]);
        Assert.Contains("\"license_key_instance_id\":\"lki_1\"", _server.Bodies[1]);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "wasn't found")]
    [InlineData(HttpStatusCode.Forbidden, "isn't active")]
    [InlineData(HttpStatusCode.UnprocessableEntity, "2 PCs")]
    public async Task Explains_why_a_key_was_refused(HttpStatusCode status, string expected)
    {
        _server.Reply("""{"code":"NOT_FOUND","message":"The requested resource could not be found."}""", status);

        var result = await Manager().ActivateAsync("NOPE", "My-PC");

        Assert.False(result.Success);
        Assert.Contains(expected, result.Error);
    }

    [Fact]
    public async Task A_still_valid_key_stays_pro_after_the_daily_check()
    {
        _store.Record = new LicenseRecord("KEY", "lki_1", null, _clock.GetUtcNow());
        var manager = Manager();
        _server.Reply("""{"valid":true}""");

        _clock.Advance(TimeSpan.FromDays(20));
        await manager.RefreshAsync();

        Assert.True(manager.IsPro);
        Assert.Contains("\"license_key_instance_id\":\"lki_1\"", _server.Bodies[0]);
    }

    [Fact]
    public async Task A_server_error_counts_as_offline_not_as_revoked()
    {
        _store.Record = new LicenseRecord("KEY", "lki_1", null, _clock.GetUtcNow());
        var manager = Manager();
        _server.Reply("oops", HttpStatusCode.TooManyRequests);

        _clock.Advance(TimeSpan.FromDays(2));
        await manager.RefreshAsync();

        Assert.True(manager.IsPro);
        Assert.NotNull(_store.Record);
    }

    [Fact]
    public async Task Keeps_working_offline_within_the_grace_period_then_lapses()
    {
        _store.Record = new LicenseRecord("KEY", "lki_1", null, _clock.GetUtcNow());
        var manager = Manager();
        _server.Fail();

        _clock.Advance(TimeSpan.FromDays(10));
        await manager.RefreshAsync();
        Assert.True(manager.IsPro);

        _clock.Advance(TimeSpan.FromDays(5));
        await manager.RefreshAsync();
        Assert.False(manager.IsPro);
    }

    [Fact]
    public async Task A_revoked_key_is_forgotten_on_the_next_check()
    {
        _store.Record = new LicenseRecord("KEY", "lki_1", null, _clock.GetUtcNow());
        var manager = Manager();
        _server.Reply("""{"valid":false}""");

        _clock.Advance(TimeSpan.FromDays(2));
        await manager.RefreshAsync();

        Assert.False(manager.IsPro);
        Assert.Null(_store.Record);
    }

    [Fact]
    public async Task Does_not_recheck_more_than_once_a_day()
    {
        _store.Record = new LicenseRecord("KEY", "lki_1", null, _clock.GetUtcNow());
        var manager = Manager();

        _clock.Advance(TimeSpan.FromHours(5));
        await manager.RefreshAsync();

        Assert.Empty(_server.Paths);
    }

    [Fact]
    public void Free_tier_allows_five_files_a_day_and_resets_at_midnight()
    {
        var usage = new UsageTracker(_temp.File("usage.json"), _clock);

        Assert.True(usage.TryConsume(3));
        Assert.False(usage.TryConsume(3));
        Assert.Equal(2, usage.RemainingToday);
        Assert.True(usage.TryConsume(2));
        Assert.Equal(0, usage.RemainingToday);

        _clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(UsageTracker.FreeDailyConversions, usage.RemainingToday);
    }

    [Fact]
    public void Actions_are_free_and_pro_is_unlimited()
    {
        var usage = new UsageTracker(_temp.File("usage.json"), _clock);
        usage.TryConsume(UsageTracker.FreeDailyConversions);
        var free = new Entitlements(Manager(), usage);
        var convert = new StubOperation(countsTowardLimit: true);
        var action = new StubOperation(countsTowardLimit: false);

        Assert.False(free.CanRun(convert, 1));
        Assert.True(free.CanRun(action, 50));

        _store.Record = new LicenseRecord("KEY", "lki_1", null, _clock.GetUtcNow());
        var pro = new Entitlements(Manager(), usage);
        Assert.True(pro.CanRun(convert, 500));
    }

    [Fact]
    public void Testing_builds_are_unlimited()
    {
        var usage = new UsageTracker(_temp.File("usage.json"), _clock);
        usage.TryConsume(UsageTracker.FreeDailyConversions);
        var testing = new Entitlements(Manager(), usage, unlimited: true);

        Assert.True(testing.IsPro);
        Assert.True(testing.CanRun(new StubOperation(countsTowardLimit: true), 1000));
    }

    [Fact]
    public void Charges_only_succeeded_files_and_never_past_the_allowance()
    {
        var usage = new UsageTracker(_temp.File("usage.json"), _clock);
        var free = new Entitlements(Manager(), usage);
        var convert = new StubOperation(countsTowardLimit: true);

        free.Charge(convert, 2);
        Assert.Equal(3, usage.RemainingToday);

        free.Charge(convert, 50);
        Assert.Equal(0, usage.RemainingToday);
        Assert.Equal(UsageTracker.FreeDailyConversions, usage.UsedToday);
    }

    private sealed class MemoryStore : ILicenseStore
    {
        public LicenseRecord? Record;
        public LicenseRecord? Load() => Record;
        public void Save(LicenseRecord record) => Record = record;
        public void Clear() => Record = null;
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpResponseMessage>> _replies = new();
        private bool _down;
        public List<string> Paths { get; } = [];
        public List<string> Bodies { get; } = [];

        public void Reply(string json, HttpStatusCode status = HttpStatusCode.OK) =>
            _replies.Enqueue(() => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });

        public void Fail() => _down = true;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Paths.Add(request.RequestUri!.AbsoluteUri);
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            if (_down)
                throw new HttpRequestException("offline");
            return _replies.Dequeue()();
        }
    }

    private sealed class StubOperation(bool countsTowardLimit) : IOperation
    {
        public string Id => "stub";
        public string Label => "Stub";
        public string Glyph => "";
        public OperationCategory Category => OperationCategory.Convert;
        public bool CountsTowardLimit => countsTowardLimit;
        public bool AppliesTo(IReadOnlyList<string> files) => true;
        public Task<OperationResult> RunAsync(IReadOnlyList<string> files, OperationContext context, CancellationToken cancellationToken) =>
            Task.FromResult(new OperationResult(Label));
    }
}
