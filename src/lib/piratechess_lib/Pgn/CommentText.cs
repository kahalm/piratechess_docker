using System.Text;
using System.Text.RegularExpressions;

namespace piratechess_lib
{
    /// <summary>Bereinigt Chessable-Kommentartext für einen PGN-Kommentar <c>{…}</c> (Marker, HTML, Klammern, Leerraum).
    /// Aus <c>JsonMoveItemList</c> herausgelöst (Zerlegung Z48).</summary>
    internal static partial class CommentText
    {
        /// <summary>Platzhalter für die Klammern geprüfter [%csl]/[%cal]-Marken, solange Clean fremde eckige Klammern ersetzt
        /// (zwei Zeichen aus dem privaten Unicode-Bereich).</summary>
        private const char OpenMark = (char)0xE000, CloseMark = (char)0xE001;

        /// <summary>Bereinigt EIN Textstück aus der Chessable-Antwort. Nicht auf ein Ergebnis von <see cref="Clean"/> anwenden — die
        /// darin erzeugten [%csl]/[%cal]-Marken würden zu runden Klammern; Teile fügt <see cref="JoinCleaned"/> zusammen.</summary>
        internal static string Clean(string comment)
        {
            comment = comment.Replace(OpenMark, ' ').Replace(CloseMark, ' ');
            comment = AltDelimiterRegex().Replace(comment, "@@$1@@");
            comment = ResolveDrawings(comment, OpenMark, CloseMark);
            comment = comment.Replace("@@StartBracket@@", "(").Replace("@@EndBracket@@", ")");
            comment = BracketedFenRegex().Replace(comment, "");
            comment = findFenTags().Replace(comment, "");
            // Absatz-Grenzen (Zeilenumbruch, Zitat-/Überschrift-Block, Block-HTML) werden zu einem Leerzeichen, nicht
            // zu nichts: Chessable schreibt Absätze oft ohne Leerraum („…next few moves.<br><br>In comparison…",
            // „…umwandeln.@@EndBlockQuote@@Sollte…"), sonst klebten die Sätze aneinander („moves.In",
            // gemeldet 2026-11-10). Mehrfach-Leerraum fasst findWhitespace unten zusammen.
            comment = comment.Replace("@@StartBlockQuote@@", " ").Replace("@@EndBlockQuote@@", " ");
            comment = comment.Replace("@@LinkStart@@", "").Replace("@@LinkEnd@@", "");
            comment = comment.Replace("@@SANStart@@", "").Replace("@@SANEnd@@", "");
            comment = comment.Replace("@@HeaderStart@@", " ").Replace("@@HeaderEnd@@", " ");
            // Zuletzt, was nicht exakt geschrieben war („…html)LinkEnd@@@@.“, „@@StartBracket@Nf1“), und die Klammern
            // @@StartSquare@@…@@EndSquare@@ um normalen Text.
            comment = LooseMarkerRegex().Replace(comment, MarkerReplacement);
            comment = findBlockTags().Replace(comment, " ");
            comment = comment.Replace("</strong>", "").Replace("<strong>", "");
            comment = comment.Replace("</bold>", "").Replace("<bold>", "");
            comment = findHtmltags().Replace(comment, "");

            // Geschweifte Klammern aus dem Chessable-Text neutralisieren: der Kommentar wird später in
            // PGN als {…} gewrappt — ein „}" im Text beendet den Kommentar vorzeitig und der Rest rutscht
            // als Müll in den Movetext (Linie/Kurs wird beim Import unlesbar). PGN kennt kein Escaping
            // innerhalb von {…}, also durch runde Klammern ersetzen (die kommen dort ohnehin vor,
            // siehe @@StartBracket@@ oben).
            comment = comment.Replace('{', '(').Replace('}', ')');

            // Eckige Klammern ebenso (S2-017): aus Kommentartext dürfen weder PGN-Tags („[Event …]",
            // „[ChessableOid …]" — rookhub zerlegt an „[Event " und liest die oid je Block) noch Kommandos
            // („[%tqu", „[%info", „[%alt", „[%cal", „[%csl") entstehen. Mehrere Teile vor einem Zug werden mit
            // Zeilenumbruch verbunden, „[Event" stünde dann sogar am Zeilenanfang. Die selbst erzeugten Marker
            // kommen erst in GeneratePGN dazu, NACH dieser Ersetzung, und bleiben unberührt.
            comment = comment.Replace('[', '(').Replace(']', ')');
            comment = comment.Replace(OpenMark, '[').Replace(CloseMark, ']');

            // Leerraum wie im Chessable-Export: Chessable schreibt Absätze als „ <br/><br/> ", und entfernte
            // FEN-Marker hinterlassen Leerzeichen am Rand — sonst doppelte Leerzeichen und „Zugfolge }".
            comment = findWhitespace().Replace(comment, " ").Trim();

            return comment;
        }

        /// <summary>Fügt schon bereinigte Teile EINES Eintrags (Text, Zugverweis, Text …) zu fortlaufendem Text zusammen.</summary>
        internal static string JoinCleaned(IEnumerable<string> parts)
        {
            var sb = new StringBuilder();
            foreach (var part in parts)
                if (part != "") Append(sb, part);
            return findWhitespace().Replace(sb.ToString(), " ").Trim();
        }

        /// <summary>Hängt ein Textstück an. Kein Leerzeichen vor einem Satzzeichen: der Text entsteht aus Zügen und Textstücken,
        /// und ein Stück, das mit „." oder „," beginnt, gehört an das Wort davor („1.d4 . And maybe this is true." →
        /// „1.d4. And maybe this is true."). Auslassungspunkte („...d5") beginnen dagegen ein neues Wort.</summary>
        internal static void Append(StringBuilder sb, string s)
        {
            bool punctuation = s.Length > 0 && ",.;:!?)".Contains(s[0]) && !s.StartsWith("..", StringComparison.Ordinal);
            if (sb.Length > 0 && !punctuation) sb.Append(' ');
            sb.Append(s);
        }

        /// <summary>Platzhalter-Namen von Chessable — ausgeschrieben, weil sie verschieden aufgebaut sind (LinkStart, aber StartBracket).</summary>
        private const string MarkerNames = "StartBracket|EndBracket|StartSquare|EndSquare|LinkStart|LinkEnd|SANStart|SANEnd|HeaderStart|HeaderEnd|"
            + "StartBlockQuote|EndBlockQuote|StartFEN|EndFEN|StartCAL|EndCAL";

        /// <summary>Feldmarkierungen/Pfeile: <c>@@StartSquare@@%csl Gc4,Gd4@@EndSquare@@</c> (Chessable schreibt auch <c>%c@l</c>) und
        /// <c>@@StartCAL@@%cal Ge1b4@@EndCAL@@</c> → <c>[%csl …]</c>/<c>[%cal …]</c>, mit <paramref name="open"/>/<paramref name="close"/>
        /// als Klammern. Übernommen werden nur Einträge aus Farbe G/R/B/Y und gültigen Feldern, neu zusammengesetzt; ohne
        /// gültigen Eintrag (auch <c>%mdl</c>, <c>%emt</c> …) entfällt die Marke. So kann daraus nie ein Tag oder anderes Kommando werden.</summary>
        private static string ResolveDrawings(string comment, char open, char close)
            => DrawingRegex().Replace(comment, m =>
            {
                if (m.Groups["cmd"].Value.ToLowerInvariant() is not ("csl" or "cal" or "c@l")) return "";
                var squares = new List<string>();
                var arrows = new List<string>();
                foreach (var raw in m.Groups["args"].Value.Split(','))
                {
                    var e = DrawingEntryRegex().Match(raw.Trim());
                    if (!e.Success) continue;
                    var entry = e.Groups[1].Value.ToUpperInvariant() + e.Groups[2].Value.ToLowerInvariant();
                    (e.Groups[2].Length == 2 ? squares : arrows).Add(entry);
                }
                return (arrows.Count > 0 ? $"{open}%cal {string.Join(",", arrows)}{close}" : "")
                     + (squares.Count > 0 ? $"{open}%csl {string.Join(",", squares)}{close}" : "");
            });

        /// <summary>Ersatz für einen übrig gebliebenen oder verstümmelten Platzhalter („LinkEnd@@@@“, „@@StartBracket@“).</summary>
        private static string MarkerReplacement(Match m) => m.Groups["name"].Value.ToLowerInvariant() switch
        {
            "startbracket" or "startsquare" => "(",
            "endbracket" or "endsquare" => ")",
            "startblockquote" or "endblockquote" or "headerstart" or "headerend" => " ",
            _ => "",
        };

        /// <summary>Zweite Schreibweise der Platzhalter: <c>îîStartBracketîî</c>.</summary>
        [GeneratedRegex("îî(" + MarkerNames + ")îî", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex AltDelimiterRegex();

        [GeneratedRegex(@"@@Start(?<kind>Square|CAL)@@\s*%(?<cmd>[a-z@]{1,8}?)(?:\s(?<args>(?:(?!@@).)*))?@@End\k<kind>@@", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline)]
        private static partial Regex DrawingRegex();

        [GeneratedRegex(@"\A([GRBY])((?:[a-h][1-8]){1,2})\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex DrawingEntryRegex();

        /// <summary>Name nur zusammen mit mindestens einem @ bzw. îî davor oder dahinter — als bloßes Wort bleibt er stehen.</summary>
        [GeneratedRegex("(?:@{1,8}|(?:îî){1,4})(?<name>" + MarkerNames + ")(?:@{1,8}|(?:îî){1,4})?|(?<name>" + MarkerNames + ")(?:@{1,8}|(?:îî){1,4})",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex LooseMarkerRegex();

        [GeneratedRegex(@"<\s*/?\s*(br|p|div|li|ul|ol|blockquote|h[1-6]|tr|td|table|hr)\b[^>]*>", RegexOptions.IgnoreCase)]
        private static partial Regex findBlockTags();

        [GeneratedRegex("<[^>]*>")]
        private static partial Regex findHtmltags();

        [GeneratedRegex(@"\s+")]
        private static partial Regex findWhitespace();

        /// <summary>Stellungs-Link allein in Klammern — auf Chessable ein Symbol; ohne ihn bliebe „()" stehen. Folgt ein Satzzeichen,
        /// geht das Leerzeichen davor mit („time (Link)." → „time.").</summary>
        [GeneratedRegex(@"\s{1,8}\(\s*(?:@@StartFEN@@(?:(?!@@).)+@@EndFEN@@\s*)+\)(?=[,.;:!?](?!\.))|\(\s*(?:@@StartFEN@@(?:(?!@@).)+@@EndFEN@@\s*)+\)", RegexOptions.Singleline)]
        private static partial Regex BracketedFenRegex();

        [GeneratedRegex(@"@@StartFEN@@(.+?)@@EndFEN@@")]
        private static partial Regex findFenTags();

    }
}
