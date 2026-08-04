using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace BoardGame.Server;

public sealed class IdentityService
{
    private readonly ConcurrentDictionary<string, GuestIdentity> _byToken = new();
    private readonly FileStore _store;

    public IdentityService(FileStore store)
    {
        _store = store;
        foreach (var guest in store.LoadGuests())
        {
            guest.AvatarId = AvatarCatalog.Normalize(guest.AvatarId);
            _byToken[guest.Token] = guest;
        }
    }

    public GuestIdentity GetOrCreate(string? token, string? requestedName, string? requestedAvatarId)
    {
        if (!string.IsNullOrWhiteSpace(token) && _byToken.TryGetValue(token, out var existing))
        {
            existing.Name = CleanName(requestedName, existing.Name);
            existing.AvatarId = AvatarCatalog.Normalize(requestedAvatarId, existing.AvatarId);
            existing.LastSeenUtc = DateTimeOffset.UtcNow;
            _store.SaveGuests(_byToken.Values);
            return existing;
        }

        var guest = new GuestIdentity
        {
            PlayerId = $"player-{Guid.NewGuid():N}",
            Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(),
            Name = CleanName(requestedName, $"玩家{RandomNumberGenerator.GetInt32(1000, 9999)}"),
            AvatarId = AvatarCatalog.Normalize(requestedAvatarId),
            LastSeenUtc = DateTimeOffset.UtcNow
        };
        _byToken[guest.Token] = guest;
        _store.SaveGuests(_byToken.Values);
        return guest;
    }

    public GuestIdentity? FindByToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        if (!_byToken.TryGetValue(token, out var guest))
        {
            return null;
        }

        guest.LastSeenUtc = DateTimeOffset.UtcNow;
        return guest;
    }

    public IReadOnlyList<MonitorGuestView> GetMonitorGuests() =>
        _byToken.Values
            .Select(guest => new MonitorGuestView(
                guest.PlayerId,
                guest.Name,
                guest.AvatarId,
                guest.LastSeenUtc))
            .OrderByDescending(guest => guest.LastSeenUtc)
            .ToList();

    private static string CleanName(string? requested, string fallback)
    {
        var value = string.IsNullOrWhiteSpace(requested) ? fallback : requested.Trim();
        var filtered = new string(value.Where(character => !char.IsControl(character)).ToArray());
        return filtered.Length switch
        {
            0 => fallback,
            > 20 => filtered[..20],
            _ => filtered
        };
    }
}
