namespace PirateChess.Api.Models.DTOs;

public record SaveCredentialRequest(bool UseBearer, string? Bearer, string? Email, string? Password);
public record CredentialResponse(int Id, bool UseBearer, bool HasCredentials, string? MaskedBearer, string? MaskedEmail, string? MaskedPassword);
public record CourseListItem(string Bid, string Name);

// Service-to-service (rookhub → piratechess) DTOs for the stateless
// /api/chessable/direct/* endpoints. The caller passes the Chessable bearer
// per request; piratechess never persists it.
// TunnelIndex (optional, 0-basiert): wenn gesetzt, läuft der Test-Request fix über GENAU diesen
// VPN-Tunnel (gezielter „über diesen VPN testen") statt über das round-robin. Nur vom /test-Endpoint
// ausgewertet; /courses ignoriert ihn. Fehlt das Feld → null → bisheriges Verhalten.
public record DirectBearerRequest(string Bearer, int? TunnelIndex = null);
// Bei gepinntem Test zusätzlich, welcher Tunnel genutzt wurde + dessen Exit-IP (best-effort).
public record DirectTestResponse(string Uid, int CourseCount, int? TunnelIndex = null, string? TunnelProxy = null, string? ExitIp = null);

// Tiefer Kurs-Abruf für den rookhub-Import. Mode steuert die Trainingsannotation im PGN:
//   "None"         → reines Repertoire-PGN (kein Trainingszug)         → rookhub-Repertoire
//   "FirstKeyMove" → erster Key-Zug je Linie trainierbar ([%tqu ...])  → rookhub-Buch (default)
//   "AllKeyMoves"  → alle Key-Züge trainierbar
// ForceRefresh: UMGEHT den Rohdaten-Cache (Kurs-Struktur + Linien) und holt den Kurs wirklich neu
// von Chessable; die alten Einträge werden erst nach erfolgreichem Abruf per Upsert ersetzt.
// Bewusst umgehen statt vorher löschen: scheitert der Abruf (Chessable-Block, totes Bearer), bliebe
// sonst NICHTS übrig — CachedRawLines ist der einzige dauerhafte Linien-Speicher (das Audit hat nur
// 14 Tage Retention). Ohne das Flag bedient jeder Cache-Treffer den Stand des Erst-Imports (ein vom
// Autor aktualisierter Kurs käme nie an). Braucht zwingend einen Bearer.
// HINWEIS: rookhub setzt das Flag derzeit NIRGENDS — ein Erzwingen für jeden „Aktualisieren"-Lauf
// würde alle Kurse erneut über die VPN-IPs ziehen (Ban-Risiko). Siehe rookhub/TODO.md,
// „## Code-Review 2026-08-07".
public record DirectCourseRequest(string Bearer, string Bid, string? Mode, bool ForceRefresh = false);
/// <summary>Wartung: Cache eines bids aus gespeicherten Rohdaten rekonstruieren (kein Bearer nötig).</summary>
public record DirectCourseReconstructRequest(string Bid);
public record DirectCourseResponse(string Bid, string Name, string Mode, int ChapterCount, int LineCount, string Pgn);

// Fetch-freier Parse: bereits (vom Browser/RepCheck) erfasstes rohes Chessable-JSON → PGN, OHNE
// Chessable-Abruf/VPN und OHNE Bearer. Der Browser hat die Kurs-/Kapitel-/Linien-Antworten als echte
// eingeloggte Session geholt (passiert Cloudflare); piratechess parst nur. Je Kapitel die getList-Antwort
// (ChapterJson) + die getGame-Antworten (Lines) in getList-Reihenfolge. Mode wie bei DirectCourseRequest.
// Browser-Import. LineOids (je Linie ihre Chessable-oid, parallel zu Lines) ordnet die Linien über die oid
// statt über ihre Position zu; eine Linie ohne Inhalt (null) kommt dann aus dem geteilten Linien-Cache.
// CourseJson (echte getCourse-Antwort) + Complete=true markieren einen VOLLSTÄNDIG geholten Kurs, der als
// Ganzes in den Kurs-Cache darf. Alte Clients schicken beides nicht → positionsbasiert wie bisher.
public record DirectCourseParseRequest(string Bid, string? Mode, List<DirectParseChapter>? Chapters,
    string? CourseJson = null, bool Complete = false);
public record DirectParseChapter(string? ChapterJson, List<string?>? Lines, List<string>? LineOids = null);
// Welche Linien (oids) liegen schon im geteilten Rohdaten-Cache — nur die Existenz, nie der Inhalt. Bid (optional):
// nur Linien dieses Kurses (oder Altbestand ohne Kurs) — genau die, mit denen course/parse einen Import füllt.
public record DirectCachedLinesRequest(List<string>? Oids, string? Bid = null);
public record DirectCachedLinesResponse(List<string> Oids);
// Wartung des Linien-Caches: ungültige Linien markieren statt löschen, reparierte wieder freigeben.
public record DirectInvalidLine(string Oid, string Reason);
public record DirectLineRevalidationResponse(bool Applied, int Checked, int NewlyInvalid, int Cleared, int StillInvalid,
    List<DirectInvalidLine> NewlyInvalidLines, List<string> ClearedOids);

// Async-Variante mit Fortschritt: /course/start liefert eine JobId, /course/{jobId} pollt
// den Fortschritt (Kapitel/Linien) und liefert bei Status "completed" das fertige Pgn.
public record DirectCourseStartResponse(string JobId);
// Diagnose: eine einzelne Linie (getGame) über den echten Abruf-Pfad testen.
public record DirectLineDebugRequest(string Bearer, int Oid);
public record DirectLineDebugResponse(int Oid, string Uid, bool Ok, int Bytes, long Ms, string? Error, string Snippet);
// Leichte Vorab-Schätzung (ohne tiefen Abruf): Gesamt-Linienzahl eines Kurses. Cached=true → aus dem
// Rohdaten-Cache (kein Chessable-Call); sonst aus einem einzelnen getCourse?includeVariations.
public record DirectCourseInfoResponse(string Bid, int TotalLines, bool Cached);
/// <summary>Video-Angaben eines gecachten Kurses (<c>GET course/{bid}/videos</c>).</summary>
public record DirectCourseVideosResponse(bool Found, DateTime? CachedAt, string? CourseName, bool? Owned,
    List<PirateChess.Api.Services.CourseVideoChapter> Chapters);
public record DirectCourseProgressResponse(
    string Status,
    int ChaptersDone,
    int ChaptersTotal,
    int LinesDone,
    int LinesTotal,
    int ChapterCount,
    int LineCount,
    string? CourseName,
    string? Pgn,
    string? Error);
public record StartExportRequest(string Bid, string CourseName, string TrainingMode);
public record ExportStatusResponse(
    int Id,
    string Status,
    string ChessableBid,
    string CourseName,
    string TrainingMode,
    int ChapterCount,
    int LineCount,
    DateTime StartedAt,
    DateTime? CompletedAt);
public record ExportProgressMessage(
    int ExportId,
    string Phase,
    string Detail,
    int ChaptersDone,
    int ChaptersTotal,
    int LinesDone);
