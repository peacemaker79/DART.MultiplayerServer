using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using DART.Multiplayer.Contracts;
using Microsoft.Data.Sqlite;
using static DART.Multiplayer.Server.GameRules;

namespace DART.Multiplayer.Server;

// Single-instance SQLite writer. Every accepted game command + receipt commits atomically.
// Never expose UndoJson or receipts to clients.
public sealed class MatchStore
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    readonly string connectionString;
    readonly object gate = new();
    readonly Dictionary<string, Dictionary<string, string>> gameViews = new();

    public MatchStore(string file)
    {
        Require(Path.IsPathFullyQualified(file), "database_path_must_be_absolute");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = file, Mode = SqliteOpenMode.ReadWriteCreate,
            DefaultTimeout = 5, Pooling = true, ForeignKeys = true
        }.ToString();
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS matches(
                id TEXT PRIMARY KEY, code TEXT NOT NULL UNIQUE,
                status TEXT NOT NULL, version INTEGER NOT NULL,
                state_json TEXT NOT NULL, undo_json TEXT
            );
            CREATE INDEX IF NOT EXISTS matches_status ON matches(status);
            CREATE TABLE IF NOT EXISTS spectator_access(
                room_id TEXT PRIMARY KEY, password_hash TEXT NOT NULL,
                FOREIGN KEY(room_id) REFERENCES matches(id) ON DELETE CASCADE
            );
            CREATE TABLE IF NOT EXISTS board_online_status(
                board_id TEXT PRIMARY KEY,
                status TEXT NOT NULL,
                updated_at_utc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS commands(
                room_id TEXT NOT NULL, command_id TEXT NOT NULL,
                actor TEXT NOT NULL, signature TEXT NOT NULL,
                applied_version INTEGER NOT NULL,
                PRIMARY KEY(room_id,command_id),
                FOREIGN KEY(room_id) REFERENCES matches(id) ON DELETE CASCADE
            );
            """;
        cmd.ExecuteNonQuery();
    }

public bool IsActiveRoomMember(
    string roomId,
    string boardId)
{
    if (string.IsNullOrWhiteSpace(boardId))
        return false;

    if (!Guid.TryParseExact(roomId, "N", out var id) ||
        id == Guid.Empty)
        return false;

    lock (gate)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();

        var row = Load(c, tx, roomId);

        if (row == null)
            return false;

        var state = row.State;

        bool authorized =
            state.Status == "running" &&
            state.Players.Any(p => p.BoardId == boardId);

        tx.Commit();

        return authorized;
    }
}
    public BoardOnlineStatus SetBoardStatus(BoardDefinition board, string status)
    {
        Require(status is "online" or "offline" or "away" or "busy" or "in_game", "invalid_board_status");
        lock (gate)
        {
            var updated = DateTimeOffset.UtcNow;
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                INSERT INTO board_online_status(board_id,status,updated_at_utc)
                VALUES($id,$status,$updated)
                ON CONFLICT(board_id) DO UPDATE SET status=excluded.status,updated_at_utc=excluded.updated_at_utc;
                """;
            cmd.Parameters.AddWithValue("$id", board.Id);
            cmd.Parameters.AddWithValue("$status", status);
            cmd.Parameters.AddWithValue("$updated", updated.ToString("O", CultureInfo.InvariantCulture));
            cmd.ExecuteNonQuery();
            return new BoardOnlineStatus { BoardId = board.Id, Name = board.Name, Status = status, UpdatedAtUtc = updated };
        }
    }

    public List<BoardOnlineStatus> ListBoardStatuses(IEnumerable<BoardDefinition> boards)
    {
        lock (gate)
        {
            var entries = boards.ToDictionary(board => board.Id, board => new BoardOnlineStatus
            {
                BoardId = board.Id, Name = board.Name, Status = "offline"
            }, StringComparer.Ordinal);
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT board_id,status,updated_at_utc FROM board_online_status;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                if (entries.TryGetValue(reader.GetString(0), out var entry))
                {
                    entry.Status = reader.GetString(1);
                    entry.UpdatedAtUtc = DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture);
                }
            return entries.Values.OrderBy(entry => entry.Name).ToList();
        }
    }

    public MatchState Create(BoardDefinition board, CreateRoomRequest request)
    {
        CheckId(request.CommandId);
        Require(request.FirstToLegs is >= 1 and <= 9, "first_to_1_to_9");
        Require(request.StartScore is 180 or 301 or 501 or 701 or 901, "unsupported_start_score");
        Require(request.MaxPlayers is >= 2 and <= 4, "invalid_max_players");
        Require(request.IsPublic || (!string.IsNullOrWhiteSpace(request.SpectatorPassword) && request.SpectatorPassword.Length is >= 8 and <= 128), "private_match_password_required");
        Require(!request.AllowAnonymousSpectators || !string.IsNullOrWhiteSpace(request.SpectatorPassword), "spectator_password_required");
        string name = Name(request.PlayerName, board.Name);
        lock (gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            var existing = Load(c, tx, request.CommandId);
            if (existing is not null)
            {
                var old = existing.State;
                Require(old.HostBoardId == board.Id && old.FirstToLegs == request.FirstToLegs &&
                    old.StartScore == request.StartScore && old.DoubleOut == request.DoubleOut &&
                    old.MaxPlayers == request.MaxPlayers && old.WaitForGameViews == request.WaitForGameViews &&
                    old.IsPublic == request.IsPublic && old.AllowAnonymousSpectators == request.AllowAnonymousSpectators && old.Players[0].Name == name, "command_id_conflict");
                tx.Commit();
                return old;
            }
            EnsureFree(c, tx, board.Id);
            string code;
            do { code = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)); }
            while (FindIdByCode(c, tx, code) != null);
            var state = new MatchState
            {
                RoomId = request.CommandId, RoomCode = code, HostBoardId = board.Id,
                FirstToLegs = request.FirstToLegs, Version = 1,
                StartScore = request.StartScore, DoubleOut = request.DoubleOut, MaxPlayers = request.MaxPlayers,
                WaitForGameViews = request.WaitForGameViews, IsPublic = request.IsPublic,
                AllowAnonymousSpectators = request.AllowAnonymousSpectators,
                UpdatedAtUtc = DateTimeOffset.UtcNow, LastAction = "created"
            };
            state.Players.Add(NewPlayer(board, name));
            state.Players[0].Remaining = state.StartScore;
            using var cmd = Command(c, tx, """
                INSERT INTO matches(id,code,status,version,state_json,undo_json)
                VALUES($id,$code,$status,$version,$state,NULL);
                """);
            BindState(cmd, state);
            cmd.Parameters.AddWithValue("$code", code);
            cmd.ExecuteNonQuery();
            if (!request.IsPublic)
            {
                using var access = Command(c, tx, "INSERT INTO spectator_access(room_id,password_hash) VALUES($room,$hash);");
                access.Parameters.AddWithValue("$room", state.RoomId);
                access.Parameters.AddWithValue("$hash", HashSpectatorPassword(request.SpectatorPassword!));
                access.ExecuteNonQuery();
            }
            tx.Commit();
            return state;
        }
    }

    public MatchState Join(BoardDefinition board, JoinRoomRequest request)
    {
        string code = (request.RoomCode ?? "").Trim().ToUpperInvariant();
        Require(code.Length == 8 && code.All(Uri.IsHexDigit), "invalid_room_code");
        string name = Name(request.PlayerName, board.Name);
        lock (gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            string? id = FindIdByCode(c, tx, code);
            Require(id is not null, "room_not_found");
            var state = Load(c, tx, id!)!.State;
            // Rejoining is safe even if JoinRoom's response was lost.
            if (state.Players.Any(p => p.BoardId == board.Id))
            {
                tx.Commit();
                return state;
            }
            Require(state.Status == "lobby", "not_lobby");
            Require(state.Players.Count < state.MaxPlayers, "room_full");
            EnsureFree(c, tx, board.Id);
            long previous = state.Version;
            state.Players.Add(NewPlayer(board, name));
            state.Players[^1].Remaining = state.StartScore;
            state.LastAction = "joined";
            AdvanceVersion(state);
            Save(c, tx, state, previous, null);
            tx.Commit();
            return state;
        }
    }

    public MatchState Apply(string actor, string operation, MatchCommand request)
    {
        CheckId(request.RoomId);
        CheckId(request.CommandId);
        Require(operation == "dart" || (request.Segment == 0 && request.Multiplier == 0),
            "unexpected_dart_fields");
        string signature = FormattableString.Invariant(
            $"{operation}:{request.ExpectedVersion}:{request.Segment}:{request.Multiplier}");

        lock (gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            var row = Load(c, tx, request.RoomId);
            Require(row is not null, "room_not_found");
            var state = row!.State;
            Require(Member(state, actor), "not_member");

            // Check the receipt BEFORE comparing versions: this resolves a lost ACK.
            using (var receipt = Command(c, tx, """
                SELECT actor,signature FROM commands
                WHERE room_id=$room AND command_id=$command;
                """))
            {
                receipt.Parameters.AddWithValue("$room", request.RoomId);
                receipt.Parameters.AddWithValue("$command", request.CommandId);
                using var reader = receipt.ExecuteReader();
                if (reader.Read())
                {
                    Require(reader.GetString(0) == actor && reader.GetString(1) == signature,
                        "command_id_conflict");
                    reader.Close();
                    tx.Commit();
                    return state;
                }
            }

            Require(state.Version == request.ExpectedVersion, "stale_version");
            long previous = state.Version;
            string? undoJson = null;
            switch (operation)
            {
                case "start":
                    Require(state.HostBoardId == actor, "host_only");
                    Require(!state.WaitForGameViews, "wait_for_game_views");
                    Start(state);
                    break;
                case "dart":
                    undoJson = Serialize(state);
                    Dart(state, actor, request);
                    break;
                case "next":
                    Next(state, actor);
                    break;
                case "undo":
                    // Single last-dart undo, not a multi-step rollback.
                    Require(state.Status == "running", "not_running");
                    Require(state.UndoAllowedBoardId == actor && row.UndoJson is not null,
                        "undo_not_allowed");
                    state = Deserialize(row.UndoJson!);
                    state.Version = previous;
                    state.LastAction = "undo";
                    break;
                case "abort":
                    Require(state.HostBoardId == actor, "host_only");
                    Require(state.Status == "lobby" || state.Status == "running", "match_finished");
                    state.Status = "aborted";
                    state.CurrentPlayerBoardId = null;
                    state.WinnerBoardId = null;
                    state.LastAction = "aborted";
                    break;
                default:
                    throw new GameRuleException("unsupported_command");
            }
            // Final match result is immutable in this MVP. Other leg wins can be undone.
            if (state.Status != "running") undoJson = null;
            state.UndoAllowedBoardId = undoJson is not null ? actor : null;
            AdvanceVersion(state);
            Save(c, tx, state, previous, undoJson);
            using (var cmd = Command(c, tx, """
                INSERT INTO commands(room_id,command_id,actor,signature,applied_version)
                VALUES($room,$command,$actor,$signature,$version);
                """))
            {
                cmd.Parameters.AddWithValue("$room", request.RoomId);
                cmd.Parameters.AddWithValue("$command", request.CommandId);
                cmd.Parameters.AddWithValue("$actor", actor);
                cmd.Parameters.AddWithValue("$signature", signature);
                cmd.Parameters.AddWithValue("$version", state.Version);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
            if (state.Status != "lobby") gameViews.Remove(state.RoomId);
            return state;
        }
    }

    public MatchState EnterGameView(string roomId, string actor, string connectionId)
    {
        CheckId(roomId);
        lock (gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            var state = Load(c, tx, roomId)?.State;
            Require(state is not null, "room_not_found");
            Require(Member(state!, actor), "not_member");
            if (state!.Status == "running") return state;
            Require(state.Status == "lobby", "not_lobby");
            Require(state.Players.Count == (state.WaitForGameViews ? state.MaxPlayers : 2), "need_full_room");

            var waiting = gameViews.TryGetValue(roomId, out var current)
                ? new Dictionary<string, string>(current) : new Dictionary<string, string>();
            waiting[actor] = connectionId;
            long previous = state.Version;
            state.ReadyGameViews = waiting.Count;
            if (state.Players.All(player => waiting.ContainsKey(player.BoardId))) Start(state);
            AdvanceVersion(state);
            Save(c, tx, state, previous, null);
            tx.Commit();
            if (state.Status == "running") gameViews.Remove(roomId);
            else gameViews[roomId] = waiting;
            return state;
        }
    }

    public List<MatchState> LeaveGameViews(string actor, string connectionId)
    {
        lock (gate)
        {
            var rooms = gameViews.Where(room => room.Value.TryGetValue(actor, out var id) && id == connectionId)
                .Select(room => room.Key).ToList();
            var changed = new List<MatchState>();
            foreach (var roomId in rooms)
            {
                var waiting = gameViews[roomId];
                waiting.Remove(actor);
                if (waiting.Count == 0) gameViews.Remove(roomId);
                using var c = Open();
                using var tx = c.BeginTransaction();
                var state = Load(c, tx, roomId)?.State;
                if (state?.Status != "lobby") continue;
                long previous = state.Version;
                state.ReadyGameViews = waiting.Count;
                AdvanceVersion(state);
                Save(c, tx, state, previous, null);
                tx.Commit();
                changed.Add(state);
            }
            return changed;
        }
    }

    public MatchState Get(string roomId, string actor, bool reader)
    {
        CheckId(roomId);
        lock (gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            var row = Load(c, tx, roomId);
            Require(row is not null, "room_not_found");
            Require(reader || Member(row!.State, actor), "not_member");
            tx.Commit();
            return row!.State;
        }
    }

    public MatchState? Active(string actor)
    {
        lock (gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            var state = ActiveStates(c, tx).FirstOrDefault(s => Member(s, actor));
            tx.Commit();
            return state;
        }
    }

    public bool VerifyPrivateSpectatorPassword(string roomCode, string password, out string roomId, out bool allowAnonymous)
    {
        roomId = "";
        allowAnonymous = false;
        string code = (roomCode ?? "").Trim().ToUpperInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(code, "^[0-9A-F]{8}$") || string.IsNullOrEmpty(password) || password.Length > 128) return false;
        lock (gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            using var cmd = Command(c, tx, "SELECT m.id,m.status,m.state_json,a.password_hash FROM matches m JOIN spectator_access a ON a.room_id=m.id WHERE m.code=$code;");
            cmd.Parameters.AddWithValue("$code", code);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return false;
            var id = reader.GetString(0);
            var status = reader.GetString(1);
            var state = Deserialize(reader.GetString(2));
            var hash = reader.GetString(3);
            reader.Close();
            if (status is not ("running" or "completed") || (status == "completed" && DateTimeOffset.UtcNow > state.UpdatedAtUtc.AddHours(2)) || !VerifySpectatorPassword(password, hash)) return false;
            roomId = id;
            allowAnonymous = state.AllowAnonymousSpectators;
            tx.Commit();
            return true;
        }
    }

    static string HashSpectatorPassword(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, 210000, HashAlgorithmName.SHA256, 32);
        return "pbkdf2-sha256$210000$" + Convert.ToBase64String(salt) + "$" + Convert.ToBase64String(hash);
    }

    static bool VerifySpectatorPassword(string password, string encoded)
    {
        try
        {
            var parts = encoded.Split('
    {
        lock (gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            var matches = ActiveStates(c, tx)
                .Where(state => state.Status == "running" && state.IsPublic)
                .OrderByDescending(state => state.UpdatedAtUtc)
                .Take(200)
                .ToList();
            tx.Commit();
            return matches;
        }
    }

    public List<RoomSummary> ListRooms()
    {
        lock (gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            var rooms = ActiveStates(c, tx).Where(s => s.Status == "lobby")
                .Select(s => new RoomSummary
                {
                    RoomId = s.RoomId, RoomCode = s.RoomCode,
                    FirstToLegs = s.FirstToLegs, PlayerCount = s.Players.Count,
                    HostName = s.Players[0].Name
                }).ToList();
            tx.Commit();
            return rooms;
        }
    }

    static bool Member(MatchState state, string actor) =>
        state.Players.Any(p => p.BoardId == actor);

    static void CheckId(string? id) =>
        Require(Guid.TryParseExact(id, "N", out var value) && value != Guid.Empty &&
            string.Equals(id, value.ToString("N"), StringComparison.Ordinal), "invalid_id");

    static string Name(string? requested, string defaultName)
    {
        string name = string.IsNullOrWhiteSpace(requested) ? defaultName : requested.Trim();
        Require(name.Length is > 0 and <= 100 && !name.Any(char.IsControl), "invalid_player_name");
        return name;
    }

    static PlayerState NewPlayer(BoardDefinition board, string name) =>
        new() { BoardId = board.Id, Name = name, PlayerCam = board.PlayerCam, BoardCam = board.BoardCam };

    static void AdvanceVersion(MatchState state)
    {
        state.Version++;
        state.UpdatedAtUtc = DateTimeOffset.UtcNow;
    }

    static List<MatchState> ActiveStates(SqliteConnection c, SqliteTransaction tx)
    {
        using var cmd = Command(c, tx,
            "SELECT state_json FROM matches WHERE status IN ('lobby','running');");
        using var reader = cmd.ExecuteReader();
        var result = new List<MatchState>();
        while (reader.Read()) result.Add(Deserialize(reader.GetString(0)));
        return result;
    }

    static void EnsureFree(SqliteConnection c, SqliteTransaction tx, string boardId) =>
        Require(!ActiveStates(c, tx).Any(s => Member(s, boardId)), "board_busy");

    static string? FindIdByCode(SqliteConnection c, SqliteTransaction tx, string code)
    {
        using var cmd = Command(c, tx, "SELECT id FROM matches WHERE code=$code;");
        cmd.Parameters.AddWithValue("$code", code);
        return cmd.ExecuteScalar() as string;
    }

    sealed record RoomRow(MatchState State, string? UndoJson);

    static RoomRow? Load(SqliteConnection c, SqliteTransaction tx, string id)
    {
        using var cmd = Command(c, tx, "SELECT state_json,undo_json FROM matches WHERE id=$id;");
        cmd.Parameters.AddWithValue("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read()
            ? new RoomRow(Deserialize(reader.GetString(0)), reader.IsDBNull(1) ? null : reader.GetString(1))
            : null;
    }

    static void Save(SqliteConnection c, SqliteTransaction tx,
        MatchState state, long previous, string? undo)
    {
        using var cmd = Command(c, tx, """
            UPDATE matches SET status=$status,version=$version,state_json=$state,undo_json=$undo
            WHERE id=$id AND version=$previous;
            """);
        BindState(cmd, state);
        cmd.Parameters.AddWithValue("$undo", (object?)undo ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$previous", previous);
        Require(cmd.ExecuteNonQuery() == 1, "stale_version");
    }

    static void BindState(SqliteCommand cmd, MatchState state)
    {
        cmd.Parameters.AddWithValue("$id", state.RoomId);
        cmd.Parameters.AddWithValue("$status", state.Status);
        cmd.Parameters.AddWithValue("$version", state.Version);
        cmd.Parameters.AddWithValue("$state", Serialize(state));
    }

    SqliteConnection Open()
    {
        var c = new SqliteConnection(connectionString);
        c.Open();
        return c;
    }
    static SqliteCommand Command(SqliteConnection c, SqliteTransaction tx, string sql)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        return cmd;
    }
    static string Serialize(MatchState state) => JsonSerializer.Serialize(state, Json);
    static MatchState Deserialize(string json) =>
        JsonSerializer.Deserialize<MatchState>(json, Json) ?? throw new InvalidOperationException("Bad snapshot.");
}
);
            if (parts.Length != 4 || parts[0] != "pbkdf2-sha256" || !int.TryParse(parts[1], out int iterations) || iterations != 210000) return false;
            byte[] salt = Convert.FromBase64String(parts[2]);
            byte[] expected = Convert.FromBase64String(parts[3]);
            byte[] actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException) { return false; }
    }
    public List<MatchState> ListPublicRunningMatches()
    {
        lock (gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            var matches = ActiveStates(c, tx)
                .Where(state => state.Status == "running" && state.IsPublic)
                .OrderByDescending(state => state.UpdatedAtUtc)
                .Take(200)
                .ToList();
            tx.Commit();
            return matches;
        }
    }

    public List<RoomSummary> ListRooms()
    {
        lock (gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            var rooms = ActiveStates(c, tx).Where(s => s.Status == "lobby")
                .Select(s => new RoomSummary
                {
                    RoomId = s.RoomId, RoomCode = s.RoomCode,
                    FirstToLegs = s.FirstToLegs, PlayerCount = s.Players.Count,
                    HostName = s.Players[0].Name
                }).ToList();
            tx.Commit();
            return rooms;
        }
    }

    static bool Member(MatchState state, string actor) =>
        state.Players.Any(p => p.BoardId == actor);

    static void CheckId(string? id) =>
        Require(Guid.TryParseExact(id, "N", out var value) && value != Guid.Empty &&
            string.Equals(id, value.ToString("N"), StringComparison.Ordinal), "invalid_id");

    static string Name(string? requested, string defaultName)
    {
        string name = string.IsNullOrWhiteSpace(requested) ? defaultName : requested.Trim();
        Require(name.Length is > 0 and <= 100 && !name.Any(char.IsControl), "invalid_player_name");
        return name;
    }

    static PlayerState NewPlayer(BoardDefinition board, string name) =>
        new() { BoardId = board.Id, Name = name, PlayerCam = board.PlayerCam, BoardCam = board.BoardCam };

    static void AdvanceVersion(MatchState state)
    {
        state.Version++;
        state.UpdatedAtUtc = DateTimeOffset.UtcNow;
    }

    static List<MatchState> ActiveStates(SqliteConnection c, SqliteTransaction tx)
    {
        using var cmd = Command(c, tx,
            "SELECT state_json FROM matches WHERE status IN ('lobby','running');");
        using var reader = cmd.ExecuteReader();
        var result = new List<MatchState>();
        while (reader.Read()) result.Add(Deserialize(reader.GetString(0)));
        return result;
    }

    static void EnsureFree(SqliteConnection c, SqliteTransaction tx, string boardId) =>
        Require(!ActiveStates(c, tx).Any(s => Member(s, boardId)), "board_busy");

    static string? FindIdByCode(SqliteConnection c, SqliteTransaction tx, string code)
    {
        using var cmd = Command(c, tx, "SELECT id FROM matches WHERE code=$code;");
        cmd.Parameters.AddWithValue("$code", code);
        return cmd.ExecuteScalar() as string;
    }

    sealed record RoomRow(MatchState State, string? UndoJson);

    static RoomRow? Load(SqliteConnection c, SqliteTransaction tx, string id)
    {
        using var cmd = Command(c, tx, "SELECT state_json,undo_json FROM matches WHERE id=$id;");
        cmd.Parameters.AddWithValue("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read()
            ? new RoomRow(Deserialize(reader.GetString(0)), reader.IsDBNull(1) ? null : reader.GetString(1))
            : null;
    }

    static void Save(SqliteConnection c, SqliteTransaction tx,
        MatchState state, long previous, string? undo)
    {
        using var cmd = Command(c, tx, """
            UPDATE matches SET status=$status,version=$version,state_json=$state,undo_json=$undo
            WHERE id=$id AND version=$previous;
            """);
        BindState(cmd, state);
        cmd.Parameters.AddWithValue("$undo", (object?)undo ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$previous", previous);
        Require(cmd.ExecuteNonQuery() == 1, "stale_version");
    }

    static void BindState(SqliteCommand cmd, MatchState state)
    {
        cmd.Parameters.AddWithValue("$id", state.RoomId);
        cmd.Parameters.AddWithValue("$status", state.Status);
        cmd.Parameters.AddWithValue("$version", state.Version);
        cmd.Parameters.AddWithValue("$state", Serialize(state));
    }

    SqliteConnection Open()
    {
        var c = new SqliteConnection(connectionString);
        c.Open();
        return c;
    }
    static SqliteCommand Command(SqliteConnection c, SqliteTransaction tx, string sql)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        return cmd;
    }
    static string Serialize(MatchState state) => JsonSerializer.Serialize(state, Json);
    static MatchState Deserialize(string json) =>
        JsonSerializer.Deserialize<MatchState>(json, Json) ?? throw new InvalidOperationException("Bad snapshot.");
}
