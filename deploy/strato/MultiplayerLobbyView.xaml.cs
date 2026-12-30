using DART.Multiplayer.Client;
using DART.Multiplayer.Contracts;
using DART_PROJEKT.Manager;
using Microsoft.AspNetCore.SignalR;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace DART_PROJEKT.Views
{
    public sealed partial class MultiplayerLobbyView : Page
    {
        private readonly ApplicationDataContainer settings = ApplicationData.Current.LocalSettings;
        private DartMultiplayerClient client;
        private Action<MatchState> stateHandler;
        private Action<string> connectionHandler;
        private CancellationTokenSource navigationCancellation;
        private CreateRoomRequest pendingCreate;
        private string boardId;
        private string configuredHubUrl;
        private string configuredBoardId;
        private bool active;
        private bool busy;
        private bool keepLobbyInSession;
        private string invitationRoomId;

        public DartMultiplayerClient Client => client;

        public MultiplayerLobbyView()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Disabled;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            navigationCancellation = new CancellationTokenSource();
            active = true;
            var hub = settings.Values["MultiplayerHubUrl"] as string;
            var id = settings.Values["MultiplayerBoardId"] as string;
            var selection = e.Parameter as string[];
            keepLobbyInSession = selection == null;
            if (selection != null && selection.Length == 3)
            {
                if (!string.IsNullOrWhiteSpace(selection[0])) hub = selection[0];
                if (!string.IsNullOrWhiteSpace(selection[1])) id = selection[1];
            }
            configuredHubUrl = string.IsNullOrWhiteSpace(hub) ? BoardRegistrationClient.DefaultHubUrl : hub.Trim();
            configuredBoardId = (id ?? "").Trim();
            if (e.Parameter is string roomCode && roomCode.Length == 8 && roomCode.All(Uri.IsHexDigit))
                RoomCodeBox.Text = roomCode;
            PlayerNameBox.Text = selection != null && selection.Length == 3 && !string.IsNullOrWhiteSpace(selection[2])
                ? selection[2] : settings.Values["UserName"] as string ?? "";
            if (keepLobbyInSession)
            {
                var existing = CurrentSession.GetMultiplayerLobbyClient(out boardId);
                if (existing != null)
                {
                    configuredHubUrl = existing.HubUri.AbsoluteUri;
                    configuredBoardId = boardId;
                    PlayerNameBox.Text = existing.CurrentState?.Players.FirstOrDefault(player => player.BoardId == boardId)?.Name ??
                        PlayerNameBox.Text;
                    AttachClient(existing);
                    ConnectionText.Text = existing.IsReady ? "Verbunden" : "Verbindung wird wiederhergestellt";
                }
            }
            Render();
            // Opening the lobby (including via an invitation) uses the same connection
            // workflow as the manual button. A ready session is reused.
            _ = ConnectToServerAsync();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            active = false;
            navigationCancellation?.Cancel();
            var old = DetachClient();
            if (old != null && (!keepLobbyInSession ||
                !ReferenceEquals(old, CurrentSession.GetMultiplayerLobbyClient(out _))))
                _ = CloseQuietlyAsync(old);
            base.OnNavigatedFrom(e);
        }

        private void AttachClient(DartMultiplayerClient value)
        {
            client = value;
            stateHandler = state => { _ = OnUiAsync(value, () => Render()); };
            connectionHandler = status => { _ = OnUiAsync(value, () =>
            {
                switch (status)
                {
                    case "connected": ConnectionText.Text = "Verbunden"; break;
                    case "reconnecting": ConnectionText.Text = "Verbindung wird wiederhergestellt"; break;
                    case "sync_failed": ConnectionText.Text = "Synchronisierung fehlgeschlagen"; break;
                    default: ConnectionText.Text = "Nicht verbunden"; break;
                }
                Render();
                // SignalR may be reconnecting while the page is opened. Load the rooms
                // when that connection has recovered rather than starting a second one.
                if (status == "connected" && !busy)
                    _ = RunAsync(RefreshRoomsAsync);
            }); };
            value.StateChanged += stateHandler;
            value.ConnectionStatus += connectionHandler;
        }

        private DartMultiplayerClient DetachClient()
        {
            var old = client;
            if (old != null)
            {
                old.StateChanged -= stateHandler;
                old.ConnectionStatus -= connectionHandler;
            }
            stateHandler = null;
            connectionHandler = null;
            client = null;
            return old;
        }

        private async Task OnUiAsync(DartMultiplayerClient source, Action action)
        {
            try
            {
                await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    if (active && ReferenceEquals(source, client)) action();
                });
            }
            catch (Exception)
            {
                // The page/window can disappear before a queued UI callback runs.
            }
        }

        private async Task RunAsync(Func<CancellationToken, Task> action)
        {
            if (!active || busy) return;
            busy = true;
            MessageText.Text = "";
            Render();
            var ct = navigationCancellation.Token;
            try
            {
                await action(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Back navigation cancels the UI operation, not a committed server action.
            }
            catch (Exception ex)
            {
                if (active)
                {
                    MessageText.Text = DescribeError(ex);
                    // A missing ACK does not prove that a server action failed.
                    // Recover the selected board's latest authoritative state.
                    if (client != null && client.IsReady)
                    {
                        try { await client.RestoreActiveMatchAsync(ct); }
                        catch { /* manual reconnect/refresh remains available */ }
                    }
                }
            }
            finally
            {
                busy = false;
                if (active) Render();
            }
        }

        private static string DescribeError(Exception error)
        {
            if (DartMultiplayerClient.IsLobbyVisibilityUnsupported(error))
                return "Bitte den Multiplayer-Server aktualisieren. Diese Serverversion unterstützt Public/Private noch nicht.";
            var http = DartMultiplayerClient.DescribeHttpFailure(error);
            if (http != null) return http;
            if (error is HubException)
            {
                var message = error.Message;
                if (message.IndexOf("LeaveRoom", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    (message.IndexOf("Method does not exist", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     message.IndexOf("Unknown hub method", StringComparison.OrdinalIgnoreCase) >= 0))
                    return "Der verbundene Multiplayer-Server unterstützt „Raum verlassen“ noch nicht. Bitte den Server aktualisieren.";
                if (message.Contains("board_busy")) return "Dieser Automat ist bereits in einem Spielraum. Bitte synchronisieren.";
                if (message.Contains("room_not_found")) return "Der Raumcode ist nicht mehr verfügbar.";
                if (message.Contains("host_must_close_room")) return "Als Gastgeber kannst du den Raum über „Lobby schließen“ beenden.";
                if (message.Contains("not_member")) return "Dieser Automat gehört nicht mehr zum Spielraum. Bitte die Lobby aktualisieren.";
                if (message.Contains("invalid_id")) return "Die Spielraum-ID ist ungültig. Bitte die Lobby neu öffnen.";
                if (message.Contains("room_full")) return "Der Spielraum ist bereits voll.";
                if (message.Contains("not_lobby")) return "Das Spiel wurde bereits gestartet oder geschlossen.";
                if (message.Contains("host_only")) return "Nur der Gastgeber darf diese Aktion ausführen.";
                if (message.Contains("need_2_to_4_players")) return "Für Online-X01 werden zwei bis vier Spieler benötigt.";
                if (message.Contains("need_full_room")) return "Es müssen erst alle vorgesehenen Spieler beitreten.";
                if (message.Contains("stale_version")) return "Der Spielstand hat sich geändert. Bitte Aktion erneut prüfen.";
                if (message.Contains("board_required")) return "Zum Spielen ist ein Automaten-API-Key erforderlich, kein Reader-Key.";
                if (message.Contains("invalid_player_name")) return "Bitte einen gültigen Spielernamen eingeben.";
                return "Der Server hat die Aktion abgelehnt. Bitte Spielraum aktualisieren.";
            }
            if (error is ArgumentException) return "Bitte Hub-Adresse (HTTPS), Automaten-ID, API-Key und Eingaben prüfen.";
            // Do not display exception URLs, credentials or raw response bodies.
            return "Verbindung oder Aktion nicht bestätigt. Bitte Verbindung, API-Key und Serverstatus prüfen; bei Bedarf erneut verbinden.";
        }

        private static async Task CloseQuietlyAsync(DartMultiplayerClient old)
        {
            try { await old.CloseAsync(); }
            catch { }
        }

        internal static async Task ShowSavedBoardKeyAsync(string hubUrl, string id)
        {
            var dialog = new ContentDialog { Title = "Gespeicherter Board-API-Key", CloseButtonText = "Schließen" };
            TextBox keyBox = null;
            try
            {
                var key = BoardRegistrationClient.GetSavedKey(hubUrl, id);
                if (!string.IsNullOrEmpty(key))
                    dialog.Content = keyBox = new TextBox { Header = id, Text = key, IsReadOnly = true };
                else
                    dialog.Content = string.IsNullOrWhiteSpace(id) ? "Bitte zuerst die Automaten-ID eingeben." :
                        "Für diese Automaten-ID und Hub-Adresse ist kein Key gespeichert.";
            }
            catch (Exception)
            {
                dialog.Content = "Der Key konnte nicht gelesen werden. Prüfe die Hub-Adresse und den Windows-Anmeldeinformationsspeicher.";
            }

            try { await dialog.ShowAsync(); }
            finally { if (keyBox != null) keyBox.Text = ""; }
        }

        private async void Connect_Click(object sender, RoutedEventArgs e)
        {
            await ConnectToServerAsync();
        }

        private Task ConnectToServerAsync()
        {
            return RunAsync(async ct =>
            {
                if (client == null)
                {
                    var id = configuredBoardId;
                    if (id.Length == 0)
                    {
                        MessageText.Text = "Bitte hinterlege deine Automaten-ID unter Einstellungen → Online / Board-ID.";
                        return;
                    }
                    string token = BoardRegistrationClient.GetSavedKey(configuredHubUrl, id) ?? "";
                    if (token.Length == 0)
                    {
                        MessageText.Text = "Für diesen Automaten ist kein API-Key gespeichert. Bitte unter Einstellungen → Online / Board-ID hinterlegen.";
                        return;
                    }
                    boardId = id;
                    var created = new DartMultiplayerClient(configuredHubUrl, token);
                    AttachClient(created);
                    ConnectionText.Text = "Verbindung wird aufgebaut";
                    try
                    {
                        await created.ConnectAsync(ct);
                        await created.RestoreActiveMatchAsync(ct);
                        ct.ThrowIfCancellationRequested();
                        // Configuration is managed in OnlineSettings. Test-page
                        // navigation overrides must not change the stored board.
                        if (keepLobbyInSession)
                            CurrentSession.KeepMultiplayerLobby(created, boardId);
                    }
                    catch
                    {
                        if (keepLobbyInSession) CurrentSession.ReleaseMultiplayerLobby(created);
                        if (ReferenceEquals(client, created)) DetachClient();
                        await CloseQuietlyAsync(created);
                        if (active) ConnectionText.Text = "Nicht verbunden";
                        throw;
                    }
                }
                else if (!client.IsReady)
                {
                    if (client.IsReconnecting) return;
                    await client.ConnectAsync(ct);
                    await client.RestoreActiveMatchAsync(ct);
                }

                ct.ThrowIfCancellationRequested();
                ConnectionText.Text = "Verbunden";
                await RefreshRoomsAsync(ct);
            });
        }

        private async void Disconnect_Click(object sender, RoutedEventArgs e)
        {
            await RunAsync(async ct =>
            {
                var old = DetachClient();
                if (keepLobbyInSession) CurrentSession.ReleaseMultiplayerLobby(old);
                if (old != null) await CloseQuietlyAsync(old);
                if (ct.IsCancellationRequested) return;
                pendingCreate = null;
                RoomsList.ItemsSource = null;
                RoomCodeBox.Text = "";
                EmptyRoomsText.Text = "Verbinde dich mit dem Server.";
                ConnectionText.Text = "Nicht verbunden";
                MessageText.Text = "Getrennt. Ein offenes Spiel bleibt auf dem Server bestehen.";
            });
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            await RunAsync(async ct =>
            {
                await client.RestoreActiveMatchAsync(ct);
                await RefreshRoomsAsync(ct);
            });
        }

        private async Task RefreshRoomsAsync(CancellationToken ct)
        {
            var connectedClient = client;
            var rooms = await connectedClient.ListRoomsAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (!active || !ReferenceEquals(client, connectedClient)) return;
            RoomsList.ItemsSource = rooms ?? new List<RoomSummary>();
            EmptyRoomsText.Text = rooms != null && rooms.Count > 0
                ? rooms.Count + " offene Spielräume"
                : "Keine offenen Spielräume";
        }

        private string PlayerName()
        {
            var name = PlayerNameBox.Text.Trim();
            if (name.Length == 0 || name.Length > 100 || name.Any(char.IsControl))
                throw new ArgumentException("Invalid name.");
            return name;
        }

        private async void Create_Click(object sender, RoutedEventArgs e)
        {
            await RunAsync(async ct =>
            {
                string name = PlayerName();
                int legs = LegsBox.SelectedIndex + 1;
                int startScore = int.Parse((string)StartScoreBox.SelectedItem);
                bool doubleOut = DoubleOutBox.IsChecked == true;
                bool isPublic = LobbyVisibilityBox.SelectedIndex == 0;
                string spectatorPassword = isPublic ? null : SpectatorPasswordBox.Password;
                bool allowAnonymousSpectators = !isPublic && AllowAnonymousSpectatorsBox.IsChecked == true;
                if (!isPublic && (spectatorPassword.Length < 8 || spectatorPassword.Length > 128))
                    throw new ArgumentException("Für private Matches muss das Zuschauerpasswort 8 bis 128 Zeichen lang sein.");
                int maxPlayers = int.Parse((string)PlayerCountBox.SelectedItem);
                // Reuse the same request if a response was lost; every payload field must match.
                if (pendingCreate == null || pendingCreate.PlayerName != name || pendingCreate.FirstToLegs != legs ||
                    pendingCreate.StartScore != startScore || pendingCreate.DoubleOut != doubleOut || pendingCreate.IsPublic != isPublic ||
                    pendingCreate.MaxPlayers != maxPlayers || pendingCreate.SpectatorPassword != spectatorPassword ||
                    pendingCreate.AllowAnonymousSpectators != allowAnonymousSpectators)
                {
                    pendingCreate = new CreateRoomRequest
                    {
                        CommandId = Guid.NewGuid().ToString("N"),
                        PlayerName = name,
                        FirstToLegs = legs,
                        StartScore = startScore,
                        DoubleOut = doubleOut,
                        IsPublic = isPublic,
                        SpectatorPassword = spectatorPassword,
                        AllowAnonymousSpectators = allowAnonymousSpectators,
                        MaxPlayers = maxPlayers,
                        WaitForGameViews = true
                    };
                }
                await client.CreateRoomAsync(pendingCreate, ct);
                ct.ThrowIfCancellationRequested();
                pendingCreate = null;
                Render();
                await InviteFriendsAsync(ct);
                ct.ThrowIfCancellationRequested();
                await RefreshRoomsAsync(ct);
            });
        }

        private bool CanInviteFriends(MatchState state)
        {
            return active && client?.IsReady == true && state?.Status == "lobby" &&
                string.Equals(state.HostBoardId, boardId, StringComparison.Ordinal) &&
                !string.IsNullOrWhiteSpace(state.RoomId) && !string.IsNullOrWhiteSpace(state.RoomCode) &&
                state.Players != null && state.Players.Count < state.MaxPlayers;
        }

        private async void InviteFriends_Click(object sender, RoutedEventArgs e)
        {
            await RunAsync(InviteFriendsAsync);
        }

        private void SetInvitationStatus(string message)
        {
            if (!active) return;
            InvitationStatusText.Text = message;
            InvitationStatusText.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }

        private async Task InviteFriendsAsync(CancellationToken ct)
        {
            var state = client?.CurrentState;
            if (!CanInviteFriends(state)) return;

            // Use the same NDE user ID for the Friendslist and outgoing messages.
            var id = HttpManager.GetMultiplayerInvitationSenderId();
            var fromUser = id;
            if (string.IsNullOrWhiteSpace(id))
            {
                SetInvitationStatus("Bitte melde dich zuerst beim NDE-Nachrichtendienst an.");
                return;
            }

            try
            {
                SetInvitationStatus("Freundesliste wird geladen ...");
                var friends = await HttpManager.GetFriendsList(id);
                ct.ThrowIfCancellationRequested();
                if (friends == null)
                {
                    SetInvitationStatus("Die Freundesliste konnte nicht geladen werden. Bitte erneut versuchen.");
                    return;
                }

                if (!CanInviteFriends(client?.CurrentState) || client.CurrentState.RoomId != state.RoomId)
                {
                    SetInvitationStatus("Der Spielraum hat keinen freien Platz mehr oder ist nicht verfügbar.");
                    return;
                }

                var list = new ListView { SelectionMode = ListViewSelectionMode.Multiple, MaxHeight = 320 };
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { id, fromUser };
                foreach (var friend in friends.Where(friend => friend != null))
                {
                    var recipientId = string.IsNullOrWhiteSpace(friend.friend_user_id) ? friend.user_id : friend.friend_user_id;
                    if (string.IsNullOrWhiteSpace(recipientId) || !seen.Add(recipientId)) continue;
                    var name = string.IsNullOrWhiteSpace(friend.friend_name) ? friend.DisplayName : friend.friend_name;
                    list.Items.Add(new ListViewItem
                    {
                        Content = string.IsNullOrWhiteSpace(name) ? recipientId : name,
                        Tag = recipientId,
                        MinHeight = 46
                    });
                }

                if (list.Items.Count == 0)
                {
                    SetInvitationStatus("Deine Freundesliste enthält noch keine einladbaren Freunde.");
                    return;
                }

                var content = new StackPanel { Spacing = 12 };
                content.Children.Add(new TextBlock
                {
                    Text = "Raumcode: " + state.RoomCode + "\nFreie Plätze: " + (state.MaxPlayers - (client.CurrentState.Players?.Count ?? 0)) +
                        "\nWähle einen oder mehrere Freunde aus. Die Plätze werden beim Beitritt vergeben.",
                    TextWrapping = TextWrapping.Wrap
                });
                content.Children.Add(list);
                var dialog = new ContentDialog
                {
                    Title = "Freunde zum Online-Spiel einladen",
                    Content = content,
                    PrimaryButtonText = "Einladungen senden",
                    CloseButtonText = "Später",
                    IsPrimaryButtonEnabled = false,
                    DefaultButton = ContentDialogButton.Close
                };
                list.SelectionChanged += (sender, args) => dialog.IsPrimaryButtonEnabled = list.SelectedItems.Count > 0;
                SetInvitationStatus("");
                if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
                ct.ThrowIfCancellationRequested();

                var selected = list.SelectedItems.OfType<ListViewItem>().ToList();
                int sent = 0;
                var unconfirmed = new List<string>();
                foreach (var recipient in selected)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!CanInviteFriends(client?.CurrentState) || client.CurrentState.RoomId != state.RoomId) break;
                    try
                    {
                        await HttpManager.SendMultiplayerInvitationAsync(fromUser, (string)recipient.Tag, state);
                        sent++;
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine("Online-Einladung: " + ex.GetType().Name);
                        unconfirmed.Add(recipient.Content.ToString());
                    }
                }

                ct.ThrowIfCancellationRequested();
                var result = sent + " von " + selected.Count + " Einladungen gesendet.";
                if (unconfirmed.Count > 0) result += " Versand nicht bestätigt für: " + string.Join(", ", unconfirmed) + ".";
                if (sent + unconfirmed.Count < selected.Count) result += " Die übrigen Einladungen wurden nicht gesendet, da der Spielraum nicht mehr verfügbar ist.";
                SetInvitationStatus(result);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Online-Einladung: " + ex.GetType().Name);
                SetInvitationStatus("Freunde konnten nicht eingeladen werden. Dein Spielraum bleibt bestehen.");
            }
        }

        private async void Join_Click(object sender, RoutedEventArgs e)
        {
            await RunAsync(async ct =>
            {
                var code = RoomCodeBox.Text.Trim().ToUpperInvariant();
                if (code.Length != 8 || !code.All(Uri.IsHexDigit))
                    throw new ArgumentException("Invalid room code.");
                var rooms = await client.ListRoomsAsync(ct);
                ct.ThrowIfCancellationRequested();
                if (rooms != null && rooms.Any(room => string.Equals(room.RoomCode, code, StringComparison.OrdinalIgnoreCase) &&
                    room.PlayerCount >= room.MaxPlayers))
                {
                    MessageText.Text = "Dieser Raum ist bereits voll.";
                    return;
                }
                await client.JoinRoomAsync(code, PlayerName(), ct);
                ct.ThrowIfCancellationRequested();
                pendingCreate = null;
                await RefreshRoomsAsync(ct);
            });
        }

        private void Start_Click(object sender, RoutedEventArgs e) => OpenGameStart();

        private async void Abort_Click(object sender, RoutedEventArgs e)
        {
            await RunAsync(async ct =>
            {
                var dialog = new ContentDialog
                {
                    Title = "Spielraum schließen?",
                    Content = "Das laufende oder wartende Spiel wird für alle Teilnehmer beendet.",
                    PrimaryButtonText = "Spiel beenden",
                    CloseButtonText = "Zurück",
                    DefaultButton = ContentDialogButton.Close
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
                ct.ThrowIfCancellationRequested();
                await client.EndMatchAsync(client.NewCommand(Guid.NewGuid()), ct);
                ct.ThrowIfCancellationRequested();
                await RefreshRoomsAsync(ct);
            });
        }

        private async void LeaveRoom_Click(object sender, RoutedEventArgs e)
        {
            await RunAsync(async ct =>
            {
                var state = client?.CurrentState;
                if (state?.Status != "lobby" || state.HostBoardId == boardId ||
                    !state.Players.Any(player => player.BoardId == boardId)) return;

                await client.LeaveRoomAsync(state.RoomId, ct);
                ct.ThrowIfCancellationRequested();
                await RefreshRoomsAsync(ct);
                MessageText.Text = "Du hast den Raum verlassen.";
            });
        }

        private void OpenMatch_Click(object sender, RoutedEventArgs e) => OpenGameStart();

        private void OpenGameStart()
        {
            var state = client?.CurrentState;
            if (busy || client == null || !client.IsReady || state?.Players == null ||
                !state.Players.Any(player => player.BoardId == boardId))
                return;
            if (state.Status != "running" && (state.Status != "lobby" || state.Players.Count != (state.WaitForGameViews ? state.MaxPlayers : 2)))
                return;

            try
            {
                CurrentSession.KeepMultiplayerLobby(client, boardId);
                keepLobbyInSession = true;
                var root = Window.Current.Content as Frame ?? Frame;
                if (root == null || !root.Navigate(typeof(Touchscreen.GameStartView), new MultiplayerSession(client, boardId)))
                    MessageText.Text = "Die Spielstartseite konnte nicht geöffnet werden.";
            }
            catch (Exception ex)
            {
                MessageText.Text = DescribeError(ex);
            }
        }

        private void RoomsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var room = RoomsList.SelectedItem as RoomSummary;
            if (room != null) RoomCodeBox.Text = room.RoomCode;
        }

        private void RoomCodeBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (active) Render();
        }

        private void LobbyVisibilityBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            bool isPrivate = LobbyVisibilityBox.SelectedIndex == 1;
            if (PrivateSpectatorOptions != null)
                PrivateSpectatorOptions.Visibility = isPrivate ? Visibility.Visible : Visibility.Collapsed;
            if (!isPrivate)
            {
                if (SpectatorPasswordBox != null) SpectatorPasswordBox.Password = "";
                if (AllowAnonymousSpectatorsBox != null) AllowAnonymousSpectatorsBox.IsChecked = false;
            }
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (!busy && Frame != null && Frame.CanGoBack) Frame.GoBack();
        }

        private void Render()
        {
            if (!active) return;
            var state = client?.CurrentState;
            var players = state?.Players;
            bool ready = client != null && client.IsReady;
            bool isActiveRoom = state != null && (state.Status == "lobby" || state.Status == "running");
            bool host = state != null && string.Equals(state.HostBoardId, boardId, StringComparison.Ordinal);
            bool free = ready && !busy && !isActiveRoom;

            BusyRing.IsActive = busy;
            BackButton.IsEnabled = !busy;
            BoardLabel.Text = string.IsNullOrWhiteSpace(configuredBoardId) ? "Keine Board-ID" : "Board " + configuredBoardId;
            ConnectionIndicator.Fill = new Windows.UI.Xaml.Media.SolidColorBrush(
                ready ? Windows.UI.Colors.LimeGreen : client?.IsReconnecting == true || busy
                    ? Windows.UI.Colors.Gold : Windows.UI.Colors.SlateGray);
            PlayerNameBox.IsEnabled = !busy && !isActiveRoom;
            ConnectButton.Content = client == null ? "Verbinden" : "Neu verbinden";
            ConnectButton.IsEnabled = !busy && !ready && client?.IsReconnecting != true;
            DisconnectButton.IsEnabled = !busy && client != null;
            RefreshButton.IsEnabled = ready && !busy;
            RoomsList.IsEnabled = free;
            RoomCodeBox.IsEnabled = free;
            CreateButton.IsEnabled = free;
            LegsBox.IsEnabled = free;
            StartScoreBox.IsEnabled = free;
            DoubleOutBox.IsEnabled = free;
            LobbyVisibilityBox.IsEnabled = free;
            SpectatorPasswordBox.IsEnabled = free && LobbyVisibilityBox.SelectedIndex == 1;
            AllowAnonymousSpectatorsBox.IsEnabled = free && LobbyVisibilityBox.SelectedIndex == 1;
            PlayerCountBox.IsEnabled = free;
            JoinButton.IsEnabled = free && RoomCodeBox.Text.Trim().Length == 8 && RoomCodeBox.Text.Trim().All(Uri.IsHexDigit);
            StartButton.IsEnabled = ready && !busy && state?.Status == "lobby" && players?.Count == (state.WaitForGameViews ? state.MaxPlayers : 2) &&
                players.Any(player => player.BoardId == boardId);
            OpenMatchButton.IsEnabled = ready && !busy && state?.Status == "running" &&
                players?.Any(player => player.BoardId == boardId) == true;
            AbortButton.IsEnabled = ready && !busy && host && isActiveRoom;
            bool canLeaveRoom = !host && state?.Status == "lobby" &&
                players?.Any(player => player.BoardId == boardId) == true;
            AbortButton.Visibility = canLeaveRoom ? Visibility.Collapsed : Visibility.Visible;
            LeaveRoomButton.Visibility = canLeaveRoom ? Visibility.Visible : Visibility.Collapsed;
            LeaveRoomButton.IsEnabled = ready && !busy && canLeaveRoom;
            InviteFriendsButton.IsEnabled = !busy && CanInviteFriends(state);
            if (invitationRoomId != state?.RoomId)
            {
                invitationRoomId = state?.RoomId;
                SetInvitationStatus("");
            }

            ParticipantsList.ItemsSource = players;
            CurrentCodeText.Text = state?.RoomCode ?? "—";
            LobbyVisibilityText.Visibility = state == null ? Visibility.Collapsed : Visibility.Visible;
            LobbyVisibilityText.Text = state?.IsPublic == true ? "Public" : "Private";
            if (state == null)
            {
                RoomStatusText.Text = "Noch kein Spielraum";
                TurnText.Text = "";
                return;
            }

            if (isActiveRoom) pendingCreate = null;
            if (state.Status == "lobby")
            {
                int playerCount = players?.Count ?? 0;
                int requiredPlayers = state.WaitForGameViews ? state.MaxPlayers : 2;
                RoomStatusText.Text = playerCount + " von " + state.MaxPlayers + " Spielern · " + state.StartScore +
                    (state.DoubleOut ? " Double Out" : " Single Out") + " · First to " + state.FirstToLegs;
                if (playerCount > requiredPlayers)
                {
                    TurnText.Text = "Die Teilnehmerzahl passt nicht zu den Startbedingungen. Der Gastgeber kann den Raum schließen und neu erstellen.";
                    return;
                }
                int missingPlayers = requiredPlayers - playerCount;
                TurnText.Text = missingPlayers == 0 ? "Alle Spieler können die Spielstartseite öffnen." :
                    missingPlayers == 1 ? "Warten auf einen weiteren Spieler." : "Warten auf " + missingPlayers + " weitere Spieler.";
            }
            else if (state.Status == "running")
            {
                RoomStatusText.Text = "Spiel läuft · Leg " + state.LegNumber;
                TurnText.Text = "Am Wurf: " + (players?.FirstOrDefault(p => p.BoardId == state.CurrentPlayerBoardId)?.Name ?? "—");
            }
            else if (state.Status == "completed")
            {
                RoomStatusText.Text = "Spiel beendet";
                TurnText.Text = "Sieger: " + (players?.FirstOrDefault(p => p.BoardId == state.WinnerBoardId)?.Name ?? "—");
            }
            else
            {
                RoomStatusText.Text = "Spielraum geschlossen";
                TurnText.Text = "";
            }
            if (isActiveRoom && players?.Any(p => p.BoardId == boardId) == false)
                TurnText.Text += " · Automaten-ID stimmt nicht mit der registrierten Spielraum-ID überein.";
        }
    }
}
