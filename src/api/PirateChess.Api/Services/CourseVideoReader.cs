using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PirateChess.Api.Data;

namespace PirateChess.Api.Services;

/// <summary>Abschnitt im Kapitelvideo (Variante mit Zeitmarke, Sekunden).</summary>
public sealed record CourseVideoMarker(string? Id, string? Title, double StartSec, double? EndSec);

/// <summary>Ein Kapitel in Kursreihenfolge; ohne <c>VimeoId</c> hat es (laut getCourse) kein Video.</summary>
public sealed record CourseVideoChapter(string ChapterId, string? Title, int No, string? VimeoId, double? DurationSec, List<CourseVideoMarker> Markers);

/// <summary>Video-Angaben eines gecachten Kurses. <c>CachedAt</c> (UTC) braucht rookhub für den Herkunfts-Nachweis.</summary>
public sealed record CourseVideoIndex(DateTime CachedAt, string? CourseName, bool? Owned, List<CourseVideoChapter> Chapters);

/// <summary>
/// Liest die Video-Angaben (Vimeo-Nummer, ungefähre Dauer, Abschnitte) eines Kurses aus dem Kurs-Cache — NUR lesend: kein
/// Chessable-Abruf, keine Selbstheilung (<see cref="RawCourseCache.GetAsync"/> löscht unvollständige Einträge), keine Linien.
/// Entpackt wird im Strom; Linieninhalte werden dabei übersprungen. Die gepackte Spalte selbst wird aber ganz geladen, und alte
/// Einträge sind groß: deshalb läuft immer nur EIN Lesevorgang, weitere warten.
/// <para>Der Cache ist über alle Nutzer geteilt und die Nummern gelten für das Konto, das den Kurs geholt hat: der Aufrufer
/// (rookhub) prüft, WER sie sehen darf. Nummern werden hier nie geloggt.</para>
/// </summary>
public class CourseVideoReader(IServiceScopeFactory scopeFactory, ILogger<CourseVideoReader> logger)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private readonly SemaphoreSlim _oneRead = new(1, 1);

    // Nur die gebrauchten Felder von RestResponseCourse: unbekannte (ResponseLineList) überspringt der Serializer.
    private sealed class LeanCourse { public string? CourseJsonContent { get; set; } public List<LeanChapter>? ChapterList { get; set; } }
    private sealed class LeanChapter { public string? ChapterJsonContent { get; set; } }

    public virtual async Task<CourseVideoIndex?> ReadAsync(string bid, CancellationToken ct = default)
    {
        await _oneRead.WaitAsync(ct);
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.CachedRawCourses.AsNoTracking().Where(c => c.Bid == bid)
                .Select(c => new { c.RestResponseJson, c.CachedAt }).FirstOrDefaultAsync(ct);
            if (row is null || string.IsNullOrEmpty(row.RestResponseJson)) return null;
            using var packed = new MemoryStream(Convert.FromBase64String(row.RestResponseJson));
            await using var gz = new GZipStream(packed, CompressionMode.Decompress);
            var course = await JsonSerializer.DeserializeAsync<LeanCourse>(gz, JsonOpts, ct);
            if (course?.CourseJsonContent is null) return null;
            var chapters = (course.ChapterList ?? []).Select(c => c.ChapterJsonContent).OfType<string>();
            return Build(DateTime.SpecifyKind(row.CachedAt, DateTimeKind.Utc), course.CourseJsonContent, chapters);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Video-Angaben für bid {Bid} nicht lesbar", bid);
            return null;
        }
        finally { _oneRead.Release(); }
    }

    /// <summary>getCourse (Nummer + Dauer je Kapitel) und die getList-Antworten (Abschnitte) → Video-Angaben.</summary>
    internal static CourseVideoIndex? Build(DateTime cachedAt, string courseJson, IEnumerable<string> chapterJsons)
    {
        using var doc = JsonDocument.Parse(courseJson);
        if (Prop(doc.RootElement, "course") is not { ValueKind: JsonValueKind.Object } course
            || Prop(course, "data") is not { ValueKind: JsonValueKind.Array } data) return null;

        var markers = new Dictionary<string, List<CourseVideoMarker>>(StringComparer.Ordinal);
        foreach (var json in chapterJsons)
            if (ReadMarkers(json) is { } m) markers.TryAdd(m.VimeoId, m.Markers);

        var chapters = new List<CourseVideoChapter>();
        foreach (var c in data.EnumerateArray())
        {
            if (Text(c, "id") is not { } id) continue;
            var provider = Text(c, "providerName");
            var vimeo = provider is null || provider.Equals("vimeo", StringComparison.OrdinalIgnoreCase)
                ? VimeoId(Text(c, "videoProviderId")) ?? VimeoId(Text(c, "video")) : null;
            var seconds = vimeo is null ? null : Seconds(c, "vTotal");
            chapters.Add(new CourseVideoChapter(id, Text(c, "title") ?? Text(c, "name"), chapters.Count + 1, vimeo,
                seconds is > 0 ? seconds : null, vimeo != null && markers.TryGetValue(vimeo, out var list) ? list : []));
        }
        bool? owned = Prop(course, "owned") is { } o
            ? o.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number => o.TryGetInt32(out var n) ? n != 0 : null,
                _ => null,
            }
            : null;
        return new CourseVideoIndex(cachedAt, Text(course, "name") ?? Text(course, "title"), owned, chapters);
    }

    private static (string VimeoId, List<CourseVideoMarker> Markers)? ReadMarkers(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (Prop(doc.RootElement, "list") is not { ValueKind: JsonValueKind.Object } list) return null;
            var info = Prop(list, "videoInformation") is { ValueKind: JsonValueKind.Object } i ? i : (JsonElement?)null;
            var id = (info is { } vi ? VimeoId(Text(vi, "providerId")) : null) ?? VimeoId(Text(list, "video"));
            if (id is null || Prop(list, "data") is not { ValueKind: JsonValueKind.Array } data) return null;
            var result = new List<CourseVideoMarker>();
            foreach (var v in data.EnumerateArray())
            {
                if (Seconds(v, "videoStart") is not { } start) continue;
                result.Add(new CourseVideoMarker(Text(v, "id"), Text(v, "name"), start, Seconds(v, "videoEnd") is { } end && end > start ? end : null));
            }
            return (id, result);
        }
        catch (JsonException) { return null; }   // abgeschnittenes Kapitel: dann eben ohne Abschnitte
    }

    private static JsonElement? Prop(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : null;

    private static string? Text(JsonElement e, string name) => Prop(e, name) switch
    {
        { ValueKind: JsonValueKind.String } s when !string.IsNullOrWhiteSpace(s.GetString()) => s.GetString()!.Trim(),
        { ValueKind: JsonValueKind.Number } n => n.GetRawText(),
        _ => null,
    };

    private static string? VimeoId(string? s) => s is { Length: >= 6 and <= 20 } && s.All(char.IsAsciiDigit) ? s : null;

    /// <summary>Sekunden als Zahl, Zahlentext oder „m:ss“ / „h:mm:ss“.</summary>
    private static double? Seconds(JsonElement e, string name)
    {
        if (Text(e, name) is not { } s) return null;
        double total = 0;
        foreach (var part in s.Split(':'))
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || !double.IsFinite(n) || n < 0) return null;
            total = total * 60 + n;
        }
        return total;
    }
}
