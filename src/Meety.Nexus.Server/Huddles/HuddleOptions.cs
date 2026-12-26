using System.ComponentModel.DataAnnotations;

namespace Meety.Nexus.Server.Huddles;

/// <summary>Settings under <c>Nexus:Huddles</c>: meetings that members of a group or channel start and join without ringing.</summary>
public sealed class HuddleOptions
{
    public const string SectionName = "Nexus:Huddles";

    /// <summary>When off, nobody starts one; those that run go on until they end.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Connections in one huddle: Meety's operator and LiveKit's room size may allow fewer.</summary>
    [Range(2, 500)]
    public int MaxConnections { get; set; } = 25;

    /// <summary>How long one may run; then it ends. <c>0</c> switches it off, and Meety's own limit still applies.</summary>
    [Range(0, 1440)]
    public int TimeLimitMinutes { get; set; } = 240;

    /// <summary>Huddles that one user may start in a minute.</summary>
    [Range(1, 1000)]
    public int StartsPerMinute { get; set; } = 10;

    /// <summary>Members in a huddle can let guests in by a link. When off, links are refused, and those made before stop working.</summary>
    public bool Guests { get; set; } = true;

    /// <summary>Guests in one huddle at a time, within <see cref="MaxConnections"/>.</summary>
    [Range(1, 100)]
    public int MaxGuests { get; set; } = 10;

    /// <summary>How long a guest link can be used to enter; never after the huddle.</summary>
    [Range(1, 1440)]
    public int GuestLinkMinutes { get; set; } = 60;

    /// <summary>How long guests may stay without a member; then the huddle ends.</summary>
    [Range(10, 3600)]
    public int GuestGraceSeconds { get; set; } = 60;
}
