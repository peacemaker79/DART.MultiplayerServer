using DART.Multiplayer.Contracts;

namespace DART.Multiplayer.Server;

// These methods are deliberately independent of UWP, networking and SQLite.
public static class GameRules
{
    public static void Start(MatchState state)
    {
        Require(state.Status == "lobby", "not_lobby");
        Require(state.Players.Count is >= 2 and <= 4, "need_2_to_4_players");
        state.Status = "running";
        state.LegNumber = 1;
        state.LegStarterIndex = 0;
        state.WinnerBoardId = null;
        state.LastDart = null;
        state.LastCompletedVisit.Clear();
        foreach (var p in state.Players)
        {
            p.Remaining = state.StartScore;
            p.LegsWon = 0;
            p.DartsThrown = 0;
            p.DartsInLeg = 0;
        }
        BeginVisit(state, 0);
        state.LastAction = "start";
    }

    public static void Dart(MatchState state, string boardId, MatchCommand command)
    {
        RequireTurn(state, boardId);
        Require(ValidDart(command.Segment, command.Multiplier), "invalid_dart");
        var p = state.Players[state.CurrentPlayerIndex];
        int score = command.Segment * command.Multiplier;
        int remaining = p.Remaining - score;
        bool legWon = remaining == 0 && (!state.DoubleOut || command.Multiplier == 2);
        bool bust = remaining < 0 || (state.DoubleOut && (remaining == 1 || (remaining == 0 && !legWon)));
        p.DartsThrown++;
        p.DartsInLeg++;
        state.DartsInVisit++;
        p.Remaining = bust ? state.VisitStartRemaining : remaining;
        var dart = new DartState
        {
            BoardId = boardId,
            CommandId = command.CommandId,
            Segment = command.Segment,
            Multiplier = command.Multiplier,
            Score = score,
            Bust = bust,
            LegWon = legWon,
            LegNumber = state.LegNumber,
            RemainingAfter = p.Remaining
        };
        state.LastDart = dart;
        state.CurrentVisit.Add(dart);
        state.LastAction = bust ? "bust" : legWon ? "leg_won" : "dart";

        if (legWon)
        {
            p.LegsWon++;
            CompleteVisit(state);
            if (p.LegsWon >= state.FirstToLegs)
            {
                state.Status = "completed";
                state.WinnerBoardId = p.BoardId;
                state.CurrentPlayerBoardId = null;
                state.LastAction = "match_won";
                return;
            }
            state.LegNumber++;
            state.LegStarterIndex = (state.LegStarterIndex + 1) % state.Players.Count;
            foreach (var player in state.Players)
            {
                player.Remaining = state.StartScore;
                player.DartsInLeg = 0;
            }
            BeginVisit(state, state.LegStarterIndex);
        }
        else if (bust || state.DartsInVisit == 3)
        {
            CompleteVisit(state);
            BeginVisit(state, (state.CurrentPlayerIndex + 1) % state.Players.Count);
        }
    }

    // A deliberate early end/pass by the current board (e.g. IR acknowledgement after 1–2 darts).
    public static void Next(MatchState state, string boardId)
    {
        RequireTurn(state, boardId);
        CompleteVisit(state);
        BeginVisit(state, (state.CurrentPlayerIndex + 1) % state.Players.Count);
        state.LastAction = "next_player";
    }

    public static bool ValidDart(int segment, int multiplier) =>
        (segment == 0 && multiplier == 0) ||
        (segment is >= 1 and <= 20 && multiplier is >= 1 and <= 3) ||
        (segment == 25 && multiplier is 1 or 2);

    static void RequireTurn(MatchState state, string boardId)
    {
        Require(state.Status == "running", "not_running");
        Require(state.CurrentPlayerBoardId == boardId, "not_your_turn");
    }
    static void CompleteVisit(MatchState state)
    {
        state.LastCompletedVisit = new List<DartState>(state.CurrentVisit);
        state.CurrentVisit = new List<DartState>();
        state.DartsInVisit = 0;
    }
    static void BeginVisit(MatchState state, int index)
    {
        state.CurrentPlayerIndex = index;
        state.CurrentPlayerBoardId = state.Players[index].BoardId;
        state.VisitStartRemaining = state.Players[index].Remaining;
        state.DartsInVisit = 0;
        state.CurrentVisit = new List<DartState>();
    }

    public static void Require(bool condition, string error)
    {
        if (!condition) throw new GameRuleException(error);
    }
}
