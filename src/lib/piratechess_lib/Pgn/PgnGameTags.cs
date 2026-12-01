using System.Text.RegularExpressions;

namespace piratechess_lib
{
    /// <summary>
    /// Werte der Kopfzeilen, die aus dem fertigen Movetext bzw. aus Chessables Linien-Daten folgen: das Ergebnis
    /// (<c>[Result]</c> = Marker am Ende des Movetexts) und die Halbzugzahl der Hauptlinie (<c>[PlyCount]</c>).
    /// Gemeldet 2026-12-01 aus ChessBase 18 (Desktop 0.38): Spalte „Result" zeigte bei den Musterpartien
    /// „Line" (= „*") statt 0-1, Spalte „Moves" blieb bei jeder Partie leer.
    /// </summary>
    internal static partial class PgnGameTags
    {
        /// <summary>Chessables <c>game.result</c> als PGN-Ergebnis. Repertoire-Linien tragen „*", Musterpartien
        /// das echte Ergebnis. Alles Unbekannte (leer, null, Müll aus dem geteilten Cache) wird „*" — der Wert
        /// landet roh im Header UND als letztes Token im Movetext.</summary>
        internal static string NormalizeResult(string? result)
            => (result ?? "").Trim().Replace(" ", "") switch
            {
                "1-0" => "1-0",
                "0-1" => "0-1",
                "1/2-1/2" or "½-½" or "1/2" or "½" => "1/2-1/2",
                _ => "*",
            };

        /// <summary>Halbzüge der Hauptlinie im fertigen Movetext: Kommentare und (verschachtelte) Varianten fallen
        /// weg, gezählt werden die SAN-Züge ohne Zugnummern, NAGs, Null-Zug „--" und Ergebnis-Marker.</summary>
        internal static int CountMainlinePlies(string? moveText)
        {
            if (string.IsNullOrEmpty(moveText)) return 0;
            int plies = 0, depth = 0, i = 0, n = moveText.Length;
            var token = new System.Text.StringBuilder();
            void Flush()
            {
                if (token.Length == 0) return;
                var t = MoveNumberPrefix().Replace(token.ToString(), "");
                token.Clear();
                if (t != "--" && PgnTokenGuard.IsSan(t)) plies++;
            }
            while (i < n)
            {
                char c = moveText[i];
                if (c == '{')
                {
                    Flush();
                    int close = moveText.IndexOf('}', i + 1);
                    i = close < 0 ? n : close + 1;
                }
                else if (c == '(') { Flush(); depth++; i++; }
                else if (c == ')') { Flush(); if (depth > 0) depth--; i++; }
                else if (char.IsWhiteSpace(c)) { Flush(); i++; }
                else { if (depth == 0) token.Append(c); i++; }
            }
            Flush();
            return plies;
        }

        // „12." / „12..." / „12…" vor dem Zug (auch angeklebt: „12.e4").
        [GeneratedRegex(@"\A\d+(?:\.+|…)")]
        private static partial Regex MoveNumberPrefix();
    }
}
