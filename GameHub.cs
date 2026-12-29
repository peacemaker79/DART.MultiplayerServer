using System.Security.Claims;
using DART.Multiplayer.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace DART.Multiplayer.Server;

[Authorize]
public sealed class GameHub : Hub
{
    readonly RoomProofService roomProofService;
    readonly BoardRegistry registry;
    readonly MatchStore store;
    public GameHub(BoardRegistry registry, MatchStore store, RoomProofService roomProofService)
    {
        this.registry = registry;
        this.store = store;
        this.roomProofService = roomProofService;
    }

    string Actor => Context.User!.FindFirst(ClaimTypes.NameIdentifier)!.Value;
    bool IsReader => Context.User!.IsInRole("reader");
    BoardDefinition Board()
    {
        if (!Context.User!.IsInRole("board")) throw new HubException("board_required");
        return Guard(() => registry.FindBoard(Actor));
    }

    public List<RoomSummary> ListRooms() => store.ListRooms();

    public List<BoardOnlineStatus> ListBoardStatuses() => store.ListBoardStatuses(registry.Boards);

public StreamingAuthorization GetStreamingAuthorization(
    string roomId)
{
    // Bestehende Board-Authentifizierung verwenden
    var board = Board();

    // Tatsächliche Raumzugehörigkeit überprüfen
    bool authorized = store.IsActiveRoomMember(
        roomId,
        board.Id);

    if (!authorized)
    {
        throw new HubException(
            "streaming_not_authorized");
    }

    // Signierten RoomProof erzeugen
    string proof = roomProofService.GenerateProof(
        roomId,
        board.Id);

    return new StreamingAuthorization
    {
        RoomId = roomId,
        BoardId = board.Id,
        RoomProof = proof,
        ExpiresIn = 120
    };
}

    public async Task<BoardOnlineStatus> SetBoardStatus(string status)
    {
        var board = Board();
        var state = Guard(() => store.SetBoardStatus(board, status));
        await Clients.All.SendAsync("BoardStatusChanged", state);
        return state;
    }

    public async Task<MatchState> CreateRoom(CreateRoomRequest request)
    {
        var state = Guard(() => store.Create(Board(), request));
        return await SubscribeAndRefresh(state.RoomId);
    }

    public async Task<MatchState> JoinRoom(JoinRoomRequest request)
    {
        var state = Guard(() => store.Join(Board(), request));
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(state.RoomId));
        var latest = Guard(() => store.Get(state.RoomId, Actor, false));
        await Broadcast(latest);
        return latest;
    }

    public Task<MatchState> GetMatchState(string roomId) => SubscribeAndRefresh(roomId);
    public Task<MatchState> ReconnectMatch(string roomId) => SubscribeAndRefresh(roomId);

    public async Task<MatchState?> GetActiveMatch()
    {
        Board();
        var state = store.Active(Actor);
        return state is null ? null : await SubscribeAndRefresh(state.RoomId);
    }

    public Task<MatchState> StartMatch(MatchCommand command) => Apply("start", command);
    public Task<MatchState> RegisterDart(MatchCommand command) => Apply("dart", command);
    public Task<MatchState> NextPlayer(MatchCommand command) => Apply("next", command);
    public Task<MatchState> UndoDart(MatchCommand command) => Apply("undo", command);
    public Task<MatchState> EndMatch(MatchCommand command) => Apply("abort", command);

    public async Task<MatchState> EnterGameView(string roomId)
    {
        Board();
        await SubscribeAndRefresh(roomId);
        var state = Guard(() => store.EnterGameView(roomId, Actor, Context.ConnectionId));
        await Broadcast(state);
        return state;
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.User?.IsInRole("board") == true)
            foreach (var state in store.LeaveGameViews(Actor, Context.ConnectionId))
                await Broadcast(state);
        await base.OnDisconnectedAsync(exception);
    }

    async Task<MatchState> Apply(string operation, MatchCommand command)
    {
        Board();
        var state = Guard(() => store.Apply(Actor, operation, command));
        // The state is already committed; an interrupted broadcast/ACK cannot duplicate a dart.
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(state.RoomId));
        await Broadcast(state);
        return state;
    }

    async Task<MatchState> SubscribeAndRefresh(string roomId)
    {
        Guard(() => store.Get(roomId, Actor, IsReader));
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(roomId));
        // Fetch again after group subscription so no version is missed at the handoff.
        return Guard(() => store.Get(roomId, Actor, IsReader));
    }

    public Task Unsubscribe(string roomId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, Group(roomId));

    Task Broadcast(MatchState state) =>
        Clients.Group(Group(state.RoomId)).SendAsync("MatchStateChanged", state);
    static string Group(string id) => "match:" + id;

    static T Guard<T>(Func<T> action)
    {
        try { return action(); }
        catch (GameRuleException ex) { throw new HubException(ex.Message); }
    }
}
