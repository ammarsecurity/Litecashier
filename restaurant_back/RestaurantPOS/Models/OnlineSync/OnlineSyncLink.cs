using System.ComponentModel.DataAnnotations;

namespace RestaurantPOS.Models.OnlineSync;

/// <summary>
/// Cloud side: one row per restaurant (Commercial) whose menu is owned by a local (offline) install.
/// The local install authenticates with a sync key; only its SHA-256 hash is stored here.
/// </summary>
public class OnlineSyncLink : BaseEntity
{
    [Key]
    public int Id { get; set; }

    public int CommercialUserId { get; set; }

    [MaxLength(64)]
    public string KeyHash { get; set; } = "";

    /// <summary>First characters of the key, for display only.</summary>
    [MaxLength(16)]
    public string KeyPrefix { get; set; } = "";

    public bool IsEnabled { get; set; }

    /// <summary>Last authenticated request from the local install (heartbeat).</summary>
    public DateTime? LastSeenAt { get; set; }

    public DateTime? LastMenuPushAt { get; set; }

    [MaxLength(64)]
    public string? MenuHash { get; set; }

    [MaxLength(100)]
    public string? ClientMachine { get; set; }

    [MaxLength(50)]
    public string? ClientVersion { get; set; }
}
