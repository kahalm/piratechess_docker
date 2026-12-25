using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using piratechess_lib;
using PirateChess.Api.Data;
using PirateChess.Api.Models.Entities;
using PirateChess.Api.Services;

namespace PirateChess.Api.Tests;

/// <summary>Video-Angaben aus dem Kurs-Cache: nur lesend, nur mit Service-Key.</summary>
public class CourseVideosTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;
    public CourseVideosTests(TestWebApplicationFactory factory) => _factory = factory;

    private const string CourseJson = """
        {"course":{"name":"Kurs","owned":true,"data":[
          {"id":0,"title":"Einleitung","video":"1133948494","videoProviderId":"1133948494","providerName":"vimeo","vTotal":1200},
          {"id":1,"title":"Ohne Video","video":null,"videoProviderId":null,"providerName":null,"vTotal":0},
          {"id":2,"title":"Fremd","videoProviderId":"9999999","providerName":"wistia","vTotal":60}]}}
        """;
    private const string ListJson = """
        {"list":{"video":"1133948494","videoInformation":{"providerId":"1133948494","providerName":"vimeo"},"data":[
          {"id":7,"name":"Variante","videoStart":"1:05","videoEnd":130},{"id":8,"name":"Ohne Marke"}]}}
        """;

    private async Task<DateTime> SeedAsync(string bid, string line = "")
    {
        var course = new RestResponseCourse { CourseJsonContent = CourseJson };
        var chapter = new RestResponseChapter { ChapterJsonContent = ListJson };
        chapter.ResponseLineList.Add(new RestResponseLine { Oid = 7, LineJsonContent = line });
        course.ChapterList.Add(chapter);
        var at = new DateTime(2026, 6, 15, 13, 2, 52, DateTimeKind.Utc);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.CachedRawCourses.Add(new CachedRawCourse { Bid = bid, CachedAt = at, RestResponseJson = GzipText.Compress(JsonSerializer.Serialize(course)) });
        await db.SaveChangesAsync();
        return at;
    }

    private HttpClient Client(bool key = true)
    {
        var client = _factory.CreateClient();
        if (key) client.DefaultRequestHeaders.Add("X-Service-Key", "test-service-key");
        return client;
    }

    [Fact]
    public async Task Videos_CachedCourse_ReturnsNumbersDurationsAndMarkers()
    {
        var at = await SeedAsync("700001");

        var body = await Client().GetFromJsonAsync<JsonElement>("/api/chessable/direct/course/700001/videos");

        Assert.True(body.GetProperty("found").GetBoolean());
        Assert.True(body.GetProperty("owned").GetBoolean());
        Assert.Equal(at, body.GetProperty("cachedAt").GetDateTime().ToUniversalTime());
        var chapters = body.GetProperty("chapters");
        Assert.Equal(3, chapters.GetArrayLength());
        Assert.Equal("1133948494", chapters[0].GetProperty("vimeoId").GetString());
        Assert.Equal(1200, chapters[0].GetProperty("durationSec").GetDouble());
        var marker = Assert.Single(chapters[0].GetProperty("markers").EnumerateArray());
        Assert.Equal(65, marker.GetProperty("startSec").GetDouble());
        Assert.Equal(130, marker.GetProperty("endSec").GetDouble());
        Assert.Equal(JsonValueKind.Null, chapters[1].GetProperty("vimeoId").ValueKind);
        Assert.Equal(JsonValueKind.Null, chapters[2].GetProperty("vimeoId").ValueKind);   // anderer Anbieter
    }

    [Fact]
    public async Task Videos_IncompleteCacheEntry_IsReadButNeverDeleted()
    {
        await SeedAsync("700002");   // leere Linie: RawCourseCache.GetAsync könnte den Eintrag wegräumen

        await Client().GetAsync("/api/chessable/direct/course/700002/videos");

        using var scope = _factory.Services.CreateScope();
        Assert.Contains(scope.ServiceProvider.GetRequiredService<AppDbContext>().CachedRawCourses, c => c.Bid == "700002");
    }

    [Fact]
    public async Task Videos_UnknownOrInvalidBid()
    {
        var body = await Client().GetFromJsonAsync<JsonElement>("/api/chessable/direct/course/700099/videos");
        Assert.False(body.GetProperty("found").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await Client().GetAsync("/api/chessable/direct/course/abc/videos")).StatusCode);
    }

    [Fact]
    public async Task Videos_WithoutServiceKey_Returns401()
        => Assert.Equal(HttpStatusCode.Unauthorized, (await Client(false).GetAsync("/api/chessable/direct/course/700001/videos")).StatusCode);

    [Fact]
    public async Task Read_CorruptEntry_ReturnsNull()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.CachedRawCourses.Add(new CachedRawCourse { Bid = "700003", RestResponseJson = "kein base64" });
            await db.SaveChangesAsync();
        }
        Assert.Null(await _factory.Services.GetRequiredService<CourseVideoReader>().ReadAsync("700003"));
    }

    /// <summary>Reicht jeden Scope durch und zählt, wie viele gleichzeitig offen sind; ein Scope bleibt offen, bis der Test ihn freigibt.</summary>
    private sealed class CountingScopeFactory(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        private readonly object _lock = new();
        private int _open;
        public int Max { get; private set; }
        public int Total { get; private set; }

        public IServiceScope CreateScope()
        {
            lock (_lock) { Total++; Max = Math.Max(Max, ++_open); }
            Thread.Sleep(50);   // hält den Lesevorgang offen, damit sich die Aufrufe wirklich überlappen
            return new Scope(inner.CreateScope(), () => { lock (_lock) _open--; });
        }

        private sealed class Scope(IServiceScope scope, Action closed) : IServiceScope
        {
            public IServiceProvider ServiceProvider => scope.ServiceProvider;
            public void Dispose() { scope.Dispose(); closed(); }
        }
    }

    [Fact]
    public async Task Read_ParallelCalls_LoadOnlyOneCourseAtATime()
    {
        await SeedAsync("700004");
        var scopes = new CountingScopeFactory(_factory.Services.GetRequiredService<IServiceScopeFactory>());
        var reader = new CourseVideoReader(scopes, Microsoft.Extensions.Logging.Abstractions.NullLogger<CourseVideoReader>.Instance);

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => reader.ReadAsync("700004"))));

        Assert.All(results, Assert.NotNull);
        Assert.Equal(6, scopes.Total);
        Assert.Equal(1, scopes.Max);
    }

    [Fact]
    public async Task Read_CancelledWhileWaiting_DoesNotBlockLaterCalls()
    {
        await SeedAsync("700005");
        var reader = new CourseVideoReader(_factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<CourseVideoReader>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync("700005", new CancellationToken(true)));

        Assert.NotNull(await reader.ReadAsync("700005").WaitAsync(TimeSpan.FromSeconds(30)));
    }
}
