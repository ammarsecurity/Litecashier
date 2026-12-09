namespace RestaurantPOS.Configuration;

/// <summary>
/// Online menu sync between a local (offline) install and the cloud server.
/// The local install owns the menu and pushes it; the cloud owns online orders until the local install pulls them.
/// </summary>
public class OnlineSyncOptions
{
    public const string SectionName = "OnlineSync";

    /// <summary>Cloud server: accept connections from local installs (sync-key endpoints).</summary>
    public bool ServerEnabled { get; set; }

    /// <summary>Local install: allow connecting this install to a cloud server.</summary>
    public bool ClientEnabled { get; set; } = true;

    /// <summary>Cloud: stop taking online orders when the local install has been silent this long.</summary>
    public int OfflineAfterSeconds { get; set; } = 120;

    /// <summary>Cloud: cancel an online order the local install has not received within this many minutes.</summary>
    public int PendingOrderExpiryMinutes { get; set; } = 30;

    /// <summary>Local: how often to send a heartbeat, pull new orders and push order statuses.</summary>
    public int ClientPollSeconds { get; set; } = 10;

    /// <summary>Local: how often to check whether the menu changed.</summary>
    public int MenuCheckSeconds { get; set; } = 10;

    /// <summary>Local: push the full menu at least this often even when unchanged.</summary>
    public int MenuForcePushMinutes { get; set; } = 30;

    /// <summary>Largest image (bytes) sent to or accepted by the cloud.</summary>
    public long MaxImageBytes { get; set; } = 5 * 1024 * 1024;

    /// <summary>Local: order statuses are pushed for imported orders created within this many hours.</summary>
    public int StatusPushWindowHours { get; set; } = 48;

    public int HttpTimeoutSeconds { get; set; } = 30;
}
