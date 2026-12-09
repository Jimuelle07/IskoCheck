using System.Collections.Concurrent;
using System.Net;
using IskoCheck.Web.Data;
using IskoCheck.Web.Hubs;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services.Suspensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

[Collection("Integration")]
public class SuspensionPollingTests(DatabaseFixture db)
{
    // The two suspensions in Fixtures/Rss/pup-announcements.xml; its third item is not one.
    private const string PupTodayLink = "http://www.pup.edu.ph/announcements/?go=fRwdbJKyCjk%3d";
    private const string PupTomorrowLink = "http://www.pup.edu.ph/announcements/?go=Wp7bUk4sQ2E%3d";

    private static readonly SuspensionSourceEntry Pup = new()
    {
        Name = "PUP Announcements", SourceKind = SuspensionSource.Pup,
        Url = "https://www.pup.edu.ph/rss/announcements/?go=41", Format = SourceFormat.Rss
    };

    private static readonly SuspensionSourceEntry Pco = new()
    {
        Name = "PCO News Releases", SourceKind = SuspensionSource.Malacanang,
        Url = "https://pco.gov.ph/news_releases/", Format = SourceFormat.Html, ItemSelector = "article h2 a"
    };

    private static readonly SuspensionSourceEntry DisabledPup = new()
    {
        Name = "Disabled", SourceKind = SuspensionSource.Pup,
        Url = "https://disabled.example/feed", Format = SourceFormat.Rss, Enabled = false
    };

    [Fact]
    public async Task Poller_DuplicateItem_InsertedOnce()
    {
        await ClearRowsAsync();
        var p = Poller(Pup, DisabledPup);

        var first = await p.Service.PollOnceAsync(CancellationToken.None);
        var second = await p.Service.PollOnceAsync(CancellationToken.None);

        Assert.Equal(2, first);
        Assert.Equal(0, second);
        Assert.Single(p.Hub.Calls, c => c.Method == StatusHub.SuspensionChanged); // only the first pass broadcasts
        Assert.DoesNotContain(p.Handler.Requests, u => u.Host == "disabled.example");

        var rows = await RowsAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(SuspensionOrigin.AutoIngested, r.Origin));
        Assert.All(rows, r => Assert.Equal(db.Clock.GetUtcNow().UtcDateTime, r.IngestedAtUtc));

        var today = Assert.Single(rows, r => r.SourceUrl == PupTodayLink);
        Assert.Equal(new DateTime(2026, 6, 29, 0, 0, 0), today.PublishedAtUtc);
        Assert.Equal(new DateTime(2026, 6, 28, 16, 0, 0), today.StartsAtUtc); // 29 Jun 00:00 Manila
        Assert.Equal(new DateTime(2026, 6, 29, 16, 0, 0), today.EndsAtUtc);
        Assert.Equal(SuspensionType.ClassesAndWork, today.Type);

        var tomorrow = Assert.Single(rows, r => r.SourceUrl == PupTomorrowLink);
        Assert.Equal(new DateTime(2026, 7, 7, 16, 0, 0), tomorrow.StartsAtUtc); // "bukas": 8 Jul 00:00 Manila
        Assert.Equal(new DateTime(2026, 7, 8, 16, 0, 0), tomorrow.EndsAtUtc);
        Assert.Equal(SuspensionType.Classes, tomorrow.Type);
    }

    [Fact]
    public async Task Poller_SourceFails_LogsAndContinues()
    {
        await ClearRowsAsync();
        // PCO first: its failure must not stop the PUP source after it.
        var p = Poller(Pco, Pup);

        var inserted = await p.Service.PollOnceAsync(CancellationToken.None);

        Assert.Equal(2, inserted);
        Assert.Contains("Suspension source PCO News Releases failed: Forbidden", p.Logger.Messages);
        Assert.Contains(p.Hub.Calls, c => c.Method == StatusHub.SuspensionChanged);
        Assert.Equal(2, (await RowsAsync()).Count);
    }

    [Fact]
    public async Task Poller_Cancellation_StopsTimerLoopCleanly()
    {
        var clock = new FakeTimeProvider(db.Clock.GetUtcNow());
        var p = Poller([Pup], clock);

        await p.Service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => p.Handler.Requests.Count >= 1);   // startup pass

        // Nothing more happens until the interval passes.
        clock.Advance(TimeSpan.FromMinutes(9));
        await Task.Delay(100);
        Assert.Single(p.Handler.Requests);

        // The timer is created after the startup pass, so keep advancing until a tick polls.
        await WaitUntilAsync(() => p.Handler.Requests.Count >= 2, () => clock.Advance(TimeSpan.FromMinutes(10)));

        await p.Service.StopAsync(CancellationToken.None);

        Assert.True(p.Service.ExecuteTask!.IsCompletedSuccessfully, $"ExecuteTask ended {p.Service.ExecuteTask.Status}");
        var requestsAtStop = p.Handler.Requests.Count;
        clock.Advance(TimeSpan.FromMinutes(30));
        await Task.Delay(100);
        Assert.Equal(requestsAtStop, p.Handler.Requests.Count);      // no pass after stop
        Assert.DoesNotContain(p.Logger.Messages, m => m.Contains("failed"));
    }

    [Fact]
    public async Task Poller_OverlappingPolls_InsertEachItemOnce()
    {
        await ClearRowsAsync();
        // Both polls hold at the fetch until the other arrives, then classify and insert at the same time.
        var handler = new RoutingHandler { HoldUntilRequests = 2 };
        var a = Poller([Pup], handler: handler);
        var b = Poller([Pup], handler: handler);

        var results = await Task.WhenAll(
            a.Service.PollOnceAsync(CancellationToken.None),
            b.Service.PollOnceAsync(CancellationToken.None));

        Assert.Equal(2, results.Sum());
        Assert.Equal(2, (await RowsAsync()).Count);
        Assert.DoesNotContain(a.Logger.Messages.Concat(b.Logger.Messages), m => m.Contains("failed"));
    }

    private sealed record Harness(
        SuspensionPollingService Service, RoutingHandler Handler, RecordingHubContext Hub, ListLogger Logger);

    private Harness Poller(params SuspensionSourceEntry[] sources) => Poller(sources, clock: null);

    private Harness Poller(SuspensionSourceEntry[] sources, TimeProvider? clock = null, RoutingHandler? handler = null)
    {
        handler ??= new RoutingHandler();
        var options = Options.Create(new SuspensionsOptions { Sources = [.. sources] });
        var fetcher = new SuspensionSourceFetcher(new StubFactory(handler), options);
        var hub = new RecordingHubContext();
        var logger = new ListLogger();
        object[] broadcastArgs = clock is null ? [hub] : [hub, clock];
        var broadcast = ActivatorUtilities.CreateInstance<BroadcastCoalescer>(db.Factory.Services, broadcastArgs);
        object[] args = clock is null ? [options, fetcher, broadcast, logger] : [options, fetcher, broadcast, logger, clock];
        var service = ActivatorUtilities.CreateInstance<SuspensionPollingService>(db.Factory.Services, args);
        return new Harness(service, handler, hub, logger);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, Action? eachTry = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the poller.");
            eachTry?.Invoke();
            await Task.Delay(20);
        }
    }

    private async Task<List<Suspension>> RowsAsync()
    {
        using var scope = db.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Suspensions.AsNoTracking()
            .Where(s => s.SourceUrl == PupTodayLink || s.SourceUrl == PupTomorrowLink).ToListAsync();
    }

    private async Task ClearRowsAsync()
    {
        using var scope = db.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Suspensions
            .Where(s => s.SourceUrl == PupTodayLink || s.SourceUrl == PupTomorrowLink).ExecuteDeleteAsync();
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    // PUP answers with its fixture; anything else (PCO) is 403.
    private sealed class RoutingHandler : HttpMessageHandler
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ConcurrentQueue<Uri> Requests { get; } = new();

        /// <summary>When set, every request waits until this many have arrived.</summary>
        public int HoldUntilRequests { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Enqueue(request.RequestUri!);
            if (HoldUntilRequests > 0)
            {
                if (Requests.Count >= HoldUntilRequests)
                    _released.TrySetResult();
                await _released.Task.WaitAsync(ct);
            }

            if (request.RequestUri!.Host != "www.pup.edu.ph")
                return new HttpResponseMessage(HttpStatusCode.Forbidden);

            var body = await File.ReadAllBytesAsync(
                Path.Combine(AppContext.BaseDirectory, "Fixtures", "Rss", "pup-announcements.xml"), ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        }
    }

    private sealed class ListLogger : ILogger<SuspensionPollingService>
    {
        public ConcurrentQueue<string> Messages { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Enqueue(formatter(state, exception));
    }
}
