using System.ComponentModel.DataAnnotations;

namespace RestaurantPOS.Models.OnlineSync;

/// <summary>
/// Local (offline) side: connection of this restaurant to its cloud copy.
/// </summary>
public class OnlineSyncClient : BaseEntity
{
    [Key]
    public int Id { get; set; }

    public int CommercialUserId { get; set; }

    [MaxLength(300)]
    public string CloudBaseUrl { get; set; } = "";

    [MaxLength(200)]
    public string SyncKey { get; set; } = "";

    public bool IsEnabled { get; set; }

    /// <summary>Commercial user id of this restaurant on the cloud server (from the handshake).</summary>
    public int? RemoteCommercialUserId { get; set; }

    [MaxLength(200)]
    public string? RemoteRestaurantName { get; set; }

    /// <summary>Last successful request to the cloud server.</summary>
    public DateTime? LastConnectedAt { get; set; }

    public DateTime? LastMenuPushAt { get; set; }

    [MaxLength(64)]
    public string? LastMenuHash { get; set; }

    public DateTime? LastOrdersPullAt { get; set; }

    public int OrdersImportedCount { get; set; }

    [MaxLength(2000)]
    public string? LastError { get; set; }

    public DateTime? LastErrorAt { get; set; }
}
