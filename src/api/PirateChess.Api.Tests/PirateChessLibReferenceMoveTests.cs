using System.Text.Json;
using piratechess_lib;

namespace PirateChess.Api.Tests;

/// <summary>
/// Züge, die der Autor mitten im Satz nennt. Chessable liefert sie als eigenen Baustein <c>{"key":"M","val":"4.Nxd4"}</c>
/// (neben C = Text, S = Zug, V = Variante). Der Umwandler kannte M nicht und ließ den Zug ersatzlos weg
/// („is simply met by ."). Alle Texte sind erfunden, die Bausteinform stammt aus echten getGame-Antworten.
/// </summary>
public class PirateChessLibReferenceMoveTests
{
    private static readonly string[] Mainline = ["e4", "e5", "Nf3", "Nc6", "Bc4", "Bc5", "c3", "Nf6", "d3", "d6", "O-O", "O-O"];

    private static object C(string text, string state = "") => new { key = "C", state, val = text };
    private static object S(string san, string state = "") => new { key = "S", state, val = san };
    private static object M(string san) => new { key = "M", state = "", val = san };
    private static object V(params object[] items) => new { key = "V", state = "", val = items, line = false };
    private static object Inline(params object[] items) => new { key = "V", state = "VC", val = items, line = false };

    /// <summary>Hauptlinie 1.e4 e5 2.Nf3 Nc6 3.Bc4 Bc5 4.c3 Nf6 5.d3 d6 6.O-O O-O mit <paramref name="data"/> am Halbzug <paramref name="ply"/> (0-basiert).</summary>
    private static string Pgn(int ply, params object[] data) => new Game
    {
        Initial = "",
        Data = [.. Mainline.Select((san, i) => new JsonMove
        {
            Id = i, Move = i / 2 + 1, Col = i % 2 == 0 ? "w" : "b", San = san,
            After = i == ply ? JsonSerializer.Serialize(new { before = "", after = "", data }) : "",
        })],
    }.GeneratePGN(noTrainingMove: true);

    /// <summary>Wie <see cref="Pgn"/>, mit der Stellung vor dem Zug, wie Chessable sie mitliefert.</summary>
    private static string PgnAt(int ply, string before, params object[] data) => new Game
    {
        Initial = "",
        Data = [.. Mainline.Select((san, i) => new JsonMove
        {
            Id = i, Move = i / 2 + 1, Col = i % 2 == 0 ? "w" : "b", San = san,
            After = i == ply ? JsonSerializer.Serialize(new { before, after = "", data }) : "",
        })],
    }.GeneratePGN(noTrainingMove: true);

    private const string BeforeBc5 = "r1bqkbnr/pppp1ppp/2n5/4p3/2B1P3/5N2/PPPP1PPP/RNBQK2R b KQkq - 3 3";
    private const string BeforeC3 = "r1bqk1nr/pppp1ppp/2n5/2b1p3/2B1P3/5N2/PPPP1PPP/RNBQK2R w KQkq - 4 4";
    private const string BeforeD6 = "r1bqk2r/pppp1ppp/2n2n2/2b1p3/2B1P3/2PP1N2/PP3PPP/RNBQK2R b KQkq - 0 5";

    [Fact]
    public void M1_ContinuationBeforeFullStop_BecomesMoveOfTheVariation()
        => Assert.Contains("3. Bc4 Bc5 (3...Nd4 {is simply met by} 4.Nxd4 {.}) 4. c3",
            PgnAt(5, BeforeBc5, V(S("3...Nd4"), C("is simply met by"), M("4.Nxd4"), C("."))));

    [Fact]
    public void M1_ContinuationAsLastItem_BecomesMoveOfTheVariation()
        => Assert.Contains("(3...Nd4 {is simply met by} 4.Nxd4) 4. c3",
            PgnAt(5, BeforeBc5, V(S("3...Nd4"), C("is simply met by"), M("4.Nxd4"))));

    [Fact]
    public void M2_ContinuationFollowedByText_BecomesMoveOfTheVariation()
        => Assert.Contains("(3...h6 {runs into} 4.d4 {. White gets a free centre.}) 4. c3",
            PgnAt(5, BeforeBc5, V(S("3...h6"), C("runs into"), M("4.d4"), C(". White gets a free centre."))));

    [Fact]
    public void M3_AlternativeToTheCommentedMove_StaysTextInTheSentence()
        => Assert.Contains("3. Bc4 Bc5 {There is no deep reason for choosing this over 3...Nf6. Both moves are fine.} ",
            PgnAt(5, BeforeBc5, V(C("There is no deep reason for choosing this over"), M("3...Nf6"), C(". Both moves are fine."))));

    [Fact]
    public void M3_RepetitionOfTheLastVariationMove_StaysTextInTheSentence()
        => Assert.Contains("(3...Nf6 4.Ng5 d5 5.exd5 Nxd5 {is risky. Black should not allow the sacrifice that follows 5...Nxd5.}) 4. c3",
            PgnAt(5, BeforeBc5, V(S("3...Nf6"), S("4.Ng5"), S("d5"), S("5.exd5"), S("Nxd5"),
                C("is risky. Black should not allow the sacrifice that follows"), M("5...Nxd5"), C("."))));

    [Fact]
    public void M4_EarlierMoveOfTheLine_StaysTextAndTheVariationAfterItStaysPlayable()
    {
        Assert.Contains("4. c3 {This was the point of playing 3.Bc4. After 4...Nf6 White is ready for d4.} ",
            PgnAt(6, BeforeC3, V(C("This was the point of playing"), M("3.Bc4"), C(". After 4...Nf6 White is ready for d4."))));
        Assert.Contains("4. c3 ({This was the point of playing 3.Bc4. After} 4.d3 Nf6 {Black is fine.}) ",
            PgnAt(6, BeforeC3, V(C("This was the point of playing"), M("3.Bc4"), C(". After"), S("4.d3"), S("Nf6"), C("Black is fine."))));
    }

    [Fact]
    public void M5_TranspositionReference_StaysTextAndOpensNoVariation()
    {
        var pgn = PgnAt(6, BeforeC3, V(S("4.d3"), S("Nf6"), S("5.c3"), C("transposes to the mainline starting with"), M("4.c3"), C("."),
            S("4.O-O"), S("Nf6"), C("is another move.")));
        Assert.Contains("4. c3 (4.d3 Nf6 5.c3 {transposes to the mainline starting with 4.c3.}) (4.O-O Nf6 {is another move.}) ", pgn);
    }

    [Fact]
    public void M6_VariationsInsideASentence_SentenceStaysWholeInAuthorOrder()
    {
        var pgn = PgnAt(9, BeforeD6,
            C("Black does not let White expand so easily. This time after", "V"),
            Inline(S("6.b4", "VC"), S("Bb6", "VC"), S("7.a4", "VC"), S("a5", "VC"), C("White has to push", "VC"), S("8.b5", "VC")),
            C(". So it is better to play", "V"),
            Inline(S("6.Bb3", "VC"), S("a6", "VC")),
            C("first.", "V"));

        Assert.Contains("5. d3 d6 {Black does not let White expand so easily. This time after 6.b4 Bb6 7.a4 a5 White has to push 8.b5. "
            + "So it is better to play 6.Bb3 a6 first.} 6. O-O", pgn);
        // Zusätzlich bleiben beide Folgen anklickbar, an der Stellung ihrer Zugnummer.
        Assert.Contains("6. O-O (6.b4 Bb6 7.a4 a5 {White has to push} 8.b5) (6.Bb3 a6) 6... O-O", pgn);
    }

    [Fact]
    public void M6_UnplayableVariationInsideASentence_IsNotRepeatedAsSecondComment()
    {
        var pgn = PgnAt(6, BeforeC3, C("The plan", "V"), Inline(S("9.Ra8", "VC")), C("does not work.", "V"));
        Assert.Contains("4. c3 {The plan 9.Ra8 does not work.} ", pgn);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(pgn, "Ra8"));
    }

    [Theory]
    [InlineData("(@@StartFEN@@8/8/8/8/8/8/8/8 w - - 0 1@@EndFEN@@)")]
    [InlineData("@@StartBracket@@ @@StartFEN@@8/8/8/8/8/8/8/8 w - - 0 1@@EndFEN@@ @@EndBracket@@")]
    public void M7_BracketedPositionLink_LeavesNoEmptyBrackets(string link)
    {
        Assert.Contains("4. c3 Nf6 {This position can also arise via 3...Nf6.} ",
            Pgn(7, C("This position", "V"), C(link, "VC"), C("can also arise via 3...Nf6.", "V")));
        Assert.Contains("4. c3 Nf6 {This position can also arise via 3...Nf6.} ",
            Pgn(7, C($"This position {link} can also arise via 3...Nf6.", "V")));
    }

    [Fact]
    public void ReferenceMoveAtTopLevelOrOfUnknownKind_StaysTextInTheComment()
    {
        Assert.Contains("4. c3 {Better than 4.d3. Really.} ", Pgn(6, C("Better than"), M("4.d3"), C(". Really.")));
        Assert.Contains("4. c3 {Better than 4.d3. Really.} ", Pgn(6, C("Better than"), new { key = "X", state = "", val = "4.d3" }, C(". Really.")));
        Assert.Contains("(3...h6 {idea 9.Ra8!}) ", PgnAt(5, BeforeBc5, V(S("3...h6"), C("idea"), new { key = "X", state = "", val = "9.Ra8!" })));
    }

    [Fact]
    public void ReferenceMoveInCommentBeforeTheFirstMove_HasNoSpaceBeforeTheFullStop()
    {
        var game = new Game
        {
            Initial = "",
            Data = [new JsonMove { Id = 0, Move = 1, Col = "w", San = "e4",
                Before = JsonSerializer.Serialize(new { data = new[] { V(C("We start with"), M("1.e4"), C("."), C("...and go on.")) } }) }],
        };
        Assert.StartsWith("{We start with 1.e4. ...and go on.} 1. e4", game.GeneratePGN(noTrainingMove: true));
    }

    [Fact]
    public void ReferenceMove_NotUniquelyPlayable_StaysText()
        // Kein Springer kann nach a5: kein Zug, aber der Satz bleibt ganz.
        => Assert.Contains("(3...h6 {and now 4.Na5.}) ", PgnAt(5, BeforeBc5, V(S("3...h6"), C("and now"), M("4.Na5"), C("."))));

    [Fact]
    public void AuthorsOwnSpacesBeforePunctuation_Stay()
    {
        Assert.Contains("5. d3 {A calm move , but a good one.} ", Pgn(8, C("A calm move , but a good one.")));
        Assert.Contains("(3...d6 {is passive .}) ", PgnAt(5, BeforeBc5, V(S("3...d6"), C("is passive ."))));
    }
}
