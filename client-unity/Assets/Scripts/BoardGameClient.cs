using System;
using System.Collections;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace BoardGame.Client
{
    public sealed class BoardGameClient : MonoBehaviour
    {
        public event Action<GuestIdentity> Authenticated;
        public event Action<bool, string> ConnectionChanged;
        public event Action<RoomSnapshot, string[]> RoomChanged;
        public event Action<string, string> CommandFailed;

        public GuestIdentity Identity { get; private set; }
        public RoomSnapshot Room { get; private set; }
        public bool IsConnected => _socket != null && _socket.State == WebSocketState.Open;

        private readonly ConcurrentQueue<Action> _mainThreadActions = new();
        private readonly SemaphoreSlim _sendLock = new(1, 1);
        private ClientWebSocket _socket;
        private CancellationTokenSource _connectionCancellation;
        private string _baseUrl;
        private float _nextPingAt;

        private void Update()
        {
            while (_mainThreadActions.TryDequeue(out var action))
            {
                action();
            }

            if (IsConnected && Time.unscaledTime >= _nextPingAt)
            {
                _nextPingAt = Time.unscaledTime + 15f;
                Send("ping", new EmptyPayload());
            }
        }

        private void OnDestroy()
        {
            _connectionCancellation?.Cancel();
            _socket?.Abort();
            _socket?.Dispose();
            _sendLock.Dispose();
        }

        public void Authenticate(string baseUrl, string displayName, string avatarId)
        {
            _baseUrl = NormalizeBaseUrl(baseUrl);
            StartCoroutine(AuthenticateCoroutine(displayName, avatarId));
        }

        public void CreateRoom(int maxPlayers) =>
            Send("room.create", new CreateRoomPayload { maxPlayers = maxPlayers });

        public void JoinRoom(string roomCode) =>
            Send("room.join", new JoinRoomPayload { code = (roomCode ?? string.Empty).Trim().ToUpperInvariant() });

        public void SetReady(bool ready) => Send("room.ready", new ReadyPayload { ready = ready });
        public void ChangeSeat(int seatIndex) =>
            Send("room.changeSeat", new ChangeSeatPayload { seatIndex = seatIndex });
        public void StartMatch() => Send("room.start", new EmptyPayload());
        public void Rematch() => Send("room.rematch", new EmptyPayload());
        public void LeaveRoom()
        {
            Send("room.leave", new EmptyPayload());
            Room = null;
            RoomChanged?.Invoke(null, Array.Empty<string>());
        }

        public void DrawCard()
        {
            if (Room?.game == null)
            {
                return;
            }

            Send("game.draw", new DrawPayload { expectedVersion = Room.game.version });
        }

        public void PassTurn()
        {
            if (Room?.game == null)
            {
                return;
            }

            Send("game.pass", new DrawPayload { expectedVersion = Room.game.version });
        }

        public void PlayCard(string cardId, string chosenColor, bool declareUno)
        {
            if (Room?.game == null || string.IsNullOrWhiteSpace(cardId))
            {
                return;
            }

            Send("game.play", new PlayPayload
            {
                cardId = cardId,
                chosenColor = chosenColor,
                declareUno = declareUno,
                expectedVersion = Room.game.version
            });
        }

        public void ChallengeUno(string targetPlayerId)
        {
            if (Room?.game == null || string.IsNullOrWhiteSpace(targetPlayerId))
            {
                return;
            }

            Send("game.challengeUno", new ChallengeUnoPayload
            {
                targetPlayerId = targetPlayerId,
                expectedVersion = Room.game.version
            });
        }

        public void RequestEndMatch()
        {
            if (Room?.game == null)
            {
                return;
            }

            Send("game.requestEnd", new DrawPayload { expectedVersion = Room.game.version });
        }

        public void VoteToEndMatch(bool approve)
        {
            if (Room?.game == null)
            {
                return;
            }

            Send("game.voteEnd", new VoteEndPayload
            {
                approve = approve,
                expectedVersion = Room.game.version
            });
        }

        private IEnumerator AuthenticateCoroutine(string displayName, string avatarId)
        {
            ConnectionChanged?.Invoke(false, "正在验证身份");
            var savedToken = PlayerPrefs.GetString("boardgame.token", string.Empty);
            var requestBody = JsonUtility.ToJson(new GuestRequest
            {
                token = string.IsNullOrWhiteSpace(savedToken) ? null : savedToken,
                name = displayName?.Trim(),
                avatarId = avatarId
            });

            using var request = new UnityWebRequest(_baseUrl + "/api/guest", UnityWebRequest.kHttpVerbPOST);
            request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(requestBody));
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            request.timeout = 12;
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                var details = $"{request.error}（HTTP {request.responseCode}）";
                Debug.LogError($"Guest authentication failed for {_baseUrl}: {details}");
                ConnectionChanged?.Invoke(false, "无法连接服务器");
                CommandFailed?.Invoke("network_error", details);
                yield break;
            }

            Identity = JsonUtility.FromJson<GuestIdentity>(request.downloadHandler.text);
            if (Identity == null || string.IsNullOrWhiteSpace(Identity.token))
            {
                CommandFailed?.Invoke("invalid_response", "服务器返回了无效身份信息。");
                yield break;
            }

            PlayerPrefs.SetString("boardgame.token", Identity.token);
            PlayerPrefs.SetString("boardgame.name", Identity.name);
            PlayerPrefs.SetString("boardgame.avatar", Identity.avatarId);
            PlayerPrefs.SetString("boardgame.server", _baseUrl);
            PlayerPrefs.Save();
            Authenticated?.Invoke(Identity);
            StartConnectionLoop();
        }

        private void StartConnectionLoop()
        {
            _connectionCancellation?.Cancel();
            _socket?.Abort();
            _connectionCancellation = new CancellationTokenSource();
            _ = ConnectionLoopAsync(_connectionCancellation.Token);
        }

        private async Task ConnectionLoopAsync(CancellationToken cancellationToken)
        {
            var retrySeconds = 1;
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    var socket = new ClientWebSocket();
                    _socket = socket;
                    var uri = BuildSocketUri(_baseUrl, Identity.token);
                    Enqueue(() => ConnectionChanged?.Invoke(false, retrySeconds == 1 ? "正在连接" : "正在重连"));
                    await socket.ConnectAsync(uri, cancellationToken);
                    retrySeconds = 1;
                    Enqueue(() =>
                    {
                        _nextPingAt = Time.unscaledTime + 15f;
                        ConnectionChanged?.Invoke(true, "已连接");
                    });
                    await ReceiveLoopAsync(socket, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    Enqueue(() => ConnectionChanged?.Invoke(false, "连接中断"));
                    Debug.LogWarning($"WebSocket connection failed: {exception.Message}");
                }
                finally
                {
                    _socket?.Dispose();
                    _socket = null;
                }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(retrySeconds), cancellationToken);
                    retrySeconds = Math.Min(retrySeconds * 2, 10);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        private async Task ReceiveLoopAsync(ClientWebSocket socket, CancellationToken cancellationToken)
        {
            var buffer = new byte[16 * 1024];
            while (socket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
            {
                using var stream = new MemoryStream();
                WebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        return;
                    }

                    stream.Write(buffer, 0, result.Count);
                    if (stream.Length > 128 * 1024)
                    {
                        throw new InvalidDataException("Server message exceeded the client limit.");
                    }
                } while (!result.EndOfMessage);

                if (result.MessageType == WebSocketMessageType.Text)
                {
                    var message = Encoding.UTF8.GetString(stream.ToArray());
                    Enqueue(() => HandleMessage(message));
                }
            }
        }

        private void HandleMessage(string json)
        {
            var header = JsonUtility.FromJson<MessageHeader>(json);
            switch (header?.type)
            {
                case "connection.ready":
                    Send("state.sync", new EmptyPayload());
                    break;
                case "room.snapshot":
                {
                    var envelope = JsonUtility.FromJson<RoomSnapshotEnvelope>(json);
                    Room = envelope.payload;
                    RoomChanged?.Invoke(Room, envelope.events ?? Array.Empty<string>());
                    break;
                }
                case "room.closed":
                {
                    var envelope = JsonUtility.FromJson<RoomClosedEnvelope>(json);
                    Room = null;
                    RoomChanged?.Invoke(null, Array.Empty<string>());
                    CommandFailed?.Invoke("room_closed", envelope.payload?.message ?? "房间已自动关闭。");
                    break;
                }
                case "command.error":
                {
                    var envelope = JsonUtility.FromJson<ErrorEnvelope>(json);
                    if (envelope.payload?.code == "not_in_room")
                    {
                        Room = null;
                        RoomChanged?.Invoke(null, Array.Empty<string>());
                    }
                    else
                    {
                        CommandFailed?.Invoke(envelope.payload?.code, envelope.payload?.message);
                    }
                    break;
                }
            }
        }

        private async void Send<T>(string type, T payload)
        {
            var socket = _socket;
            if (socket == null || socket.State != WebSocketState.Open)
            {
                CommandFailed?.Invoke("offline", "服务器尚未连接。");
                return;
            }

            var command = new Command<T>
            {
                type = type,
                requestId = Guid.NewGuid().ToString("N"),
                payload = payload
            };
            var bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(command));

            try
            {
                await _sendLock.WaitAsync();
                try
                {
                    await socket.SendAsync(
                        new ArraySegment<byte>(bytes),
                        WebSocketMessageType.Text,
                        true,
                        _connectionCancellation.Token);
                }
                finally
                {
                    _sendLock.Release();
                }
            }
            catch (Exception exception) when (exception is WebSocketException or OperationCanceledException)
            {
                Debug.LogWarning($"WebSocket send failed: {exception.Message}");
            }
        }

        private void Enqueue(Action action) => _mainThreadActions.Enqueue(action);

        private static string NormalizeBaseUrl(string value)
        {
            var normalized = string.IsNullOrWhiteSpace(value) ? "http://localhost:5080" : value.Trim();
            if (!normalized.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !normalized.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                normalized = "http://" + normalized;
            }

            return normalized.TrimEnd('/');
        }

        private static Uri BuildSocketUri(string baseUrl, string token)
        {
            var builder = new UriBuilder(baseUrl)
            {
                Scheme = baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws",
                Path = "/ws",
                Query = "token=" + Uri.EscapeDataString(token)
            };
            return builder.Uri;
        }
    }
}
