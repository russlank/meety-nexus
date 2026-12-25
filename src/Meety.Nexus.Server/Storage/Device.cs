namespace Meety.Nexus.Server.Storage;

/// <summary>A browser or program in which a user is signed in. It exists until it is removed.</summary>
public sealed class Device
{
    public const int MaxNameLength = 64;

    public required Guid Id { get; init; }

    public required Guid UserId { get; init; }

    public required string Name { get; set; }

    /// <summary>SHA-256 of the token. The token itself is only on the device.</summary>
    public required byte[] TokenHash { get; set; }

    /// <summary>Of the key whose tag the token has (<see cref="Accounts.Secrets.CurrentKeyId"/>); <c>null</c> for a
    /// token from before signing.</summary>
    public string? TokenKey { get; set; }

    public required DateTimeOffset EnrolledAt { get; init; }

    /// <summary>Written at most once an hour, so it can be a little older than the truth.</summary>
    public required DateTimeOffset LastContactAt { get; init; }
}
