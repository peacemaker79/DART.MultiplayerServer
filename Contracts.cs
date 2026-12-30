using System;
using System.Collections.Generic;

namespace DART.Multiplayer.Contracts
{
    public sealed class BoardOnlineStatus
    {
        public string BoardId { get; set; }
        public string Name { get; set; }
        public string Status { get; set; }
        public DateTimeOffset? UpdatedAtUtc { get; set; }
    }

    // One physical board = one player in the first version.
    public sealed class CreateRoomRequest
    {
        public bool WaitForGameViews { get; set; }
        public bool IsPublic { get; set; } = true;
        public bool AllowAnonymousSpectators { get; set; }
        public string SpectatorPassword { get; set; }
        public string CommandId { get; set; }
        public string PlayerName { get; set; }
        public int FirstToLegs { get; set; } = 1;
        public int StartScore { get; set; } = 501;
        public bool DoubleOut { get; set; } = true;
        public int MaxPlayers { get; set; } = 4;
    }

    public sealed class JoinRoomRequest
    {
        public string RoomCode { get; set; }
        public string PlayerName { get; set; }
    }

    // Save this exact request until acknowledged; retry with the SAME CommandId/payload.
    public sealed class MatchCommand
    {
        public string RoomId { get; set; }
        public string CommandId { get; set; }
        public long ExpectedVersion { get; set; }
        public int Segment { get; set; }
        public int Multiplier { get; set; }
    }

    public sealed class PlayerState
    {
        public string BoardId { get; set; }
        public string Name { get; set; }
        public string PlayerCam { get; set; }
        public string BoardCam { get; set; }
        public int Remaining { get; set; } = 501;
        public int LegsWon { get; set; }
        public int DartsThrown { get; set; }
        public int DartsInLeg { get; set; }
    }

    public sealed class DartState
    {
        public string CommandId { get; set; }
        public string BoardId { get; set; }
        public int Segment { get; set; }
        public int Multiplier { get; set; }
        public int Score { get; set; }
        public bool Bust { get; set; }
        public bool LegWon { get; set; }
        public int LegNumber { get; set; }
        public int RemainingAfter { get; set; }
    }

    public sealed class MatchState
    {
        public bool WaitForGameViews { get; set; }
        public bool IsPublic { get; set; }
        public bool AllowAnonymousSpectators { get; set; }
        public int ReadyGameViews { get; set; }
        public string RoomId { get; set; }
        public string RoomCode { get; set; }
        public string HostBoardId { get; set; }
        public string Status { get; set; } = "lobby"; // lobby | running | completed | aborted
        public long Version { get; set; }
        public int StartScore { get; set; } = 501;
        public bool DoubleOut { get; set; } = true;
        public int MaxPlayers { get; set; } = 4;
        public int FirstToLegs { get; set; } = 1;
        public int LegNumber { get; set; }
        public int LegStarterIndex { get; set; }
        public int CurrentPlayerIndex { get; set; }
        public string CurrentPlayerBoardId { get; set; }
        public int VisitStartRemaining { get; set; }
        public int DartsInVisit { get; set; }
        public List<DartState> CurrentVisit { get; set; } = new List<DartState>();
        public List<DartState> LastCompletedVisit { get; set; } = new List<DartState>();
        public List<PlayerState> Players { get; set; } = new List<PlayerState>();
        public DartState LastDart { get; set; }
        public string WinnerBoardId { get; set; }
        public string UndoAllowedBoardId { get; set; }
        public string LastAction { get; set; }
        public DateTimeOffset UpdatedAtUtc { get; set; }
    }

    public sealed class RoomSummary
    {
        public string RoomId { get; set; }
        public string RoomCode { get; set; }
        public string HostName { get; set; }
        public int PlayerCount { get; set; }
        public int FirstToLegs { get; set; }
    }
}
