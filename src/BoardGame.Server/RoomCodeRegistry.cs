using System.Security.Cryptography;

namespace BoardGame.Server;

public sealed class RoomCodeRegistry
{
    private const string RoomAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private readonly Dictionary<string, string> _reservations;
    private readonly object _gate = new();
    private readonly FileStore _store;

    public RoomCodeRegistry(FileStore store)
    {
        _store = store;
        _reservations = new Dictionary<string, string>(
            store.LoadRoomCodeReservations(),
            StringComparer.OrdinalIgnoreCase);
    }

    public string Allocate(string gameTypeId)
    {
        ValidateGameTypeId(gameTypeId);
        lock (_gate)
        {
            for (var attempt = 0; attempt < 100; attempt++)
            {
                var code = GenerateCode();
                if (_reservations.TryAdd(code, gameTypeId))
                {
                    try
                    {
                        PersistUnsafe();
                        return code;
                    }
                    catch
                    {
                        _reservations.Remove(code);
                        throw;
                    }
                }
            }
        }

        throw new InvalidOperationException("Unable to generate a globally unique room code.");
    }

    public void RegisterExisting(string roomCode, string gameTypeId)
    {
        var code = NormalizeAndValidateCode(roomCode);
        ValidateGameTypeId(gameTypeId);
        lock (_gate)
        {
            if (_reservations.TryGetValue(code, out var existingGameTypeId))
            {
                if (string.Equals(existingGameTypeId, gameTypeId, StringComparison.Ordinal))
                {
                    return;
                }

                throw new InvalidOperationException(
                    $"Room code {code} is already reserved by game type {existingGameTypeId}.");
            }

            _reservations.Add(code, gameTypeId);
            try
            {
                PersistUnsafe();
            }
            catch
            {
                _reservations.Remove(code);
                throw;
            }
        }
    }

    public void Release(string roomCode, string gameTypeId)
    {
        var code = NormalizeAndValidateCode(roomCode);
        ValidateGameTypeId(gameTypeId);
        lock (_gate)
        {
            if (!_reservations.TryGetValue(code, out var existingGameTypeId))
            {
                return;
            }

            if (!string.Equals(existingGameTypeId, gameTypeId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Room code {code} belongs to game type {existingGameTypeId}, not {gameTypeId}.");
            }

            _reservations.Remove(code);
            try
            {
                PersistUnsafe();
            }
            catch
            {
                _reservations.Add(code, existingGameTypeId);
                throw;
            }
        }
    }

    public string? GetGameType(string? roomCode)
    {
        if (!TryNormalizeCode(roomCode, out var code))
        {
            return null;
        }

        lock (_gate)
        {
            return _reservations.GetValueOrDefault(code);
        }
    }

    public void ReleaseAll(string gameTypeId)
    {
        ValidateGameTypeId(gameTypeId);
        lock (_gate)
        {
            var removed = _reservations
                .Where(reservation => string.Equals(reservation.Value, gameTypeId, StringComparison.Ordinal))
                .Select(reservation => reservation.Key)
                .ToList();
            if (removed.Count == 0) return;
            foreach (var code in removed) _reservations.Remove(code);
            try
            {
                PersistUnsafe();
            }
            catch
            {
                foreach (var code in removed) _reservations[code] = gameTypeId;
                throw;
            }
        }
    }

    private void PersistUnsafe() => _store.SaveRoomCodeReservations(_reservations);

    private static string GenerateCode() => new(
        Enumerable.Range(0, 6)
            .Select(_ => RoomAlphabet[RandomNumberGenerator.GetInt32(RoomAlphabet.Length)])
            .ToArray());

    private static string NormalizeAndValidateCode(string roomCode)
    {
        var code = roomCode.Trim().ToUpperInvariant();
        if (!TryNormalizeCode(code, out _))
        {
            throw new ArgumentException("Room codes must contain six supported characters.", nameof(roomCode));
        }

        return code;
    }

    private static bool TryNormalizeCode(string? roomCode, out string code)
    {
        code = roomCode?.Trim().ToUpperInvariant() ?? string.Empty;
        return code.Length == 6 && code.All(RoomAlphabet.Contains);
    }

    private static void ValidateGameTypeId(string gameTypeId)
    {
        if (string.IsNullOrWhiteSpace(gameTypeId))
        {
            throw new ArgumentException("A game type ID is required.", nameof(gameTypeId));
        }
    }
}
