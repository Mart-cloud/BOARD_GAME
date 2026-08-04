using System;

namespace BoardGame.Client
{
    [Serializable]
    public sealed class GuestRequest
    {
        public string token;
        public string name;
        public string avatarId;
    }

    [Serializable]
    public sealed class GuestIdentity
    {
        public string playerId;
        public string token;
        public string name;
        public string avatarId;
        public int protocolVersion;
    }

    [Serializable]
    public sealed class MessageHeader
    {
        public string type;
        public string requestId;
    }

    [Serializable]
    public sealed class ConnectionReadyEnvelope
    {
        public string type;
        public ConnectionReadyPayload payload;
    }

    [Serializable]
    public sealed class ConnectionReadyPayload
    {
        public string playerId;
        public string name;
    }

    [Serializable]
    public sealed class ErrorEnvelope
    {
        public string type;
        public string requestId;
        public ErrorPayload payload;
    }

    [Serializable]
    public sealed class ErrorPayload
    {
        public string code;
        public string message;
    }

    [Serializable]
    public sealed class RoomClosedEnvelope
    {
        public string type;
        public RoomClosedPayload payload;
    }

    [Serializable]
    public sealed class RoomClosedPayload
    {
        public string code;
        public string reason;
        public string message;
    }

    [Serializable]
    public sealed class RoomSnapshotEnvelope
    {
        public string type;
        public RoomSnapshot payload;
        public string[] events;
    }

    [Serializable]
    public sealed class RoomSnapshot
    {
        public string code;
        public string status;
        public int maxPlayers;
        public string hostPlayerId;
        public string myPlayerId;
        public RoomPlayer[] players;
        public GameSnapshot game;
    }

    [Serializable]
    public sealed class RoomPlayer
    {
        public string playerId;
        public string name;
        public string avatarId;
        public bool ready;
        public bool connected;
        public bool isHost;
        public int seatIndex;
    }

    [Serializable]
    public sealed class GameSnapshot
    {
        public string matchId;
        public long version;
        public long turnSequence;
        public long shuffleCount;
        public string lastPlayedByPlayerId;
        public string status;
        public string currentPlayerId;
        public string currentPlayerName;
        public string direction;
        public string activeColor;
        public CardSnapshot topCard;
        public int drawPileCount;
        public int pendingDrawCount;
        public bool mustPlayAfterPenalty;
        public string drawnCardId;
        public string[] unoChallengeTargetPlayerIds;
        public string turnDeadlineUtc;
        public string winnerId;
        public string endReason;
        public EndVoteSnapshot endVote;
        public string endRequestCooldownUntilUtc;
        public GamePlayer[] players;
        public CardSnapshot[] myHand;
    }

    [Serializable]
    public sealed class GamePlayer
    {
        public string playerId;
        public string name;
        public string avatarId;
        public int handCount;
        public bool connected;
        public bool isCurrent;
        public int seatIndex;
    }

    [Serializable]
    public sealed class EndVoteSnapshot
    {
        public string initiatorPlayerId;
        public string initiatorName;
        public string deadlineUtc;
        public string[] approvedPlayerIds;
    }

    [Serializable]
    public sealed class CardSnapshot
    {
        public string id;
        public string kind;
        public string color;
        public int number;
    }

    [Serializable]
    public sealed class Command<T>
    {
        public string type;
        public string requestId;
        public T payload;
    }

    [Serializable]
    public sealed class EmptyPayload
    {
    }

    [Serializable]
    public sealed class CreateRoomPayload
    {
        public int maxPlayers;
    }

    [Serializable]
    public sealed class JoinRoomPayload
    {
        public string code;
    }

    [Serializable]
    public sealed class ReadyPayload
    {
        public bool ready;
    }

    [Serializable]
    public sealed class ChangeSeatPayload
    {
        public int seatIndex;
    }

    [Serializable]
    public sealed class DrawPayload
    {
        public long expectedVersion;
    }

    [Serializable]
    public sealed class PlayPayload
    {
        public string cardId;
        public string chosenColor;
        public bool declareUno;
        public long expectedVersion;
    }

    [Serializable]
    public sealed class ChallengeUnoPayload
    {
        public string targetPlayerId;
        public long expectedVersion;
    }

    [Serializable]
    public sealed class VoteEndPayload
    {
        public bool approve;
        public long expectedVersion;
    }
}
