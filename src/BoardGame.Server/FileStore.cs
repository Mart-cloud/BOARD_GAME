using System.Text.Json;

namespace BoardGame.Server;

public sealed class FileStore
{
    private readonly string _dataDirectory;
    private readonly string _roomsDirectory;
    private readonly string _matchesDirectory;
    private readonly string _roomCodeReservationsPath;
    private readonly object _fileGate = new();

    public FileStore(IWebHostEnvironment environment)
    {
        _dataDirectory = Path.Combine(environment.ContentRootPath, "data");
        _roomsDirectory = Path.Combine(_dataDirectory, "rooms");
        _matchesDirectory = Path.Combine(_dataDirectory, "matches");
        _roomCodeReservationsPath = Path.Combine(_dataDirectory, "room-codes.json");
        Directory.CreateDirectory(_roomsDirectory);
        Directory.CreateDirectory(_matchesDirectory);
    }

    public IReadOnlyList<GuestIdentity> LoadGuests()
    {
        var path = Path.Combine(_dataDirectory, "guests.json");
        return Read<List<GuestIdentity>>(path) ?? [];
    }

    public void SaveGuests(IEnumerable<GuestIdentity> guests) =>
        Write(Path.Combine(_dataDirectory, "guests.json"), guests);

    public IReadOnlyDictionary<string, string> LoadRoomCodeReservations() =>
        Read<Dictionary<string, string>>(_roomCodeReservationsPath) ??
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public void SaveRoomCodeReservations(IReadOnlyDictionary<string, string> reservations) =>
        Write(_roomCodeReservationsPath, reservations);

    public IReadOnlyList<RoomState> LoadRooms()
    {
        var rooms = new List<RoomState>();
        foreach (var path in Directory.EnumerateFiles(_roomsDirectory, "*.json"))
        {
            var room = Read<RoomState>(path);
            if (room is not null)
            {
                rooms.Add(room);
            }
        }

        return rooms;
    }

    public void SaveRoom(RoomState room) =>
        Write(Path.Combine(_roomsDirectory, $"{room.Code}.json"), room);

    public void DeleteRoom(string roomCode)
    {
        var path = Path.Combine(_roomsDirectory, $"{roomCode}.json");
        lock (_fileGate)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    public void SaveCompletedMatch(RoomState room)
    {
        if (room.Game is null)
        {
            return;
        }

        Write(Path.Combine(_matchesDirectory, $"{room.Game.MatchId}.json"), room);
    }

    private T? Read<T>(string path)
    {
        lock (_fileGate)
        {
            if (!File.Exists(path))
            {
                return default;
            }

            try
            {
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonDefaults.StorageOptions);
            }
            catch (JsonException)
            {
                var damagedPath = $"{path}.damaged-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}";
                File.Move(path, damagedPath, overwrite: true);
                return default;
            }
        }
    }

    private void Write<T>(string path, T value)
    {
        lock (_fileGate)
        {
            var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(value, JsonDefaults.StorageOptions));
            File.Move(temporaryPath, path, overwrite: true);
        }
    }
}
