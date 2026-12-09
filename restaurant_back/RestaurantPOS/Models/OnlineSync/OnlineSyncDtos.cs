namespace RestaurantPOS.Models.OnlineSync;

// ---------------------------------------------------------------------------
// Wire contract between the local install (client) and the cloud server.
// Both sides run this same codebase, so these classes are the contract.
// ---------------------------------------------------------------------------

public class OnlineSyncHandshakeDto
{
    public int CommercialUserId { get; set; }
    public string RestaurantName { get; set; } = "";
    public DateTime ServerTime { get; set; }
    public int PendingOrders { get; set; }
}

public class MenuImageRefDto
{
    /// <summary>Lowercase hex SHA-256 of the file bytes.</summary>
    public string Hash { get; set; } = "";

    /// <summary>Lowercase extension without the dot (jpg, png, webp, gif).</summary>
    public string Extension { get; set; } = "";
}

public class MenuTagDto
{
    public string SyncId { get; set; } = "";
    public string Name { get; set; } = "";
    public string? ParentSyncId { get; set; }
    public bool IsForAll { get; set; }
}

public class MenuItemDto
{
    public string SyncId { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? Code { get; set; }
    public string? Tags { get; set; }
    public decimal SellingPrice { get; set; }
    public decimal DiscountPrice { get; set; }
    public bool IsAvailable { get; set; }
    public MenuImageRefDto? Image { get; set; }
}

public class MenuSnapshotDto
{
    public string? RestaurantName { get; set; }
    public MenuImageRefDto? Logo { get; set; }
    public List<MenuTagDto> Tags { get; set; } = new();
    public List<MenuItemDto> Items { get; set; } = new();

    /// <summary>SHA-256 of the snapshot content, computed by the client.</summary>
    public string Hash { get; set; } = "";
}

public class MenuPushResultDto
{
    public int ItemsUpserted { get; set; }
    public int ItemsRemoved { get; set; }
    public int TagsUpserted { get; set; }
    public int TagsRemoved { get; set; }

    /// <summary>Images referenced by the snapshot that the cloud does not have yet.</summary>
    public List<string> MissingImages { get; set; } = new();
}

public class ImageCheckRequestDto
{
    public List<string> Hashes { get; set; } = new();
}

public class ImageCheckResultDto
{
    public List<string> Missing { get; set; } = new();
}

public class PendingOnlineOrderItemDto
{
    public string? ItemSyncId { get; set; }
    public string ItemName { get; set; } = "";
    public int Quantity { get; set; }
    public decimal SellingPrice { get; set; }
    public string? Notes { get; set; }
}

public class PendingOnlineOrderDto
{
    public int OnlineOrderId { get; set; }
    public string OrderCode { get; set; } = "";
    public string OrderType { get; set; } = "Takeaway";
    public string PaymentMethod { get; set; } = "Cash";
    public string PaymentStatus { get; set; } = "Pending";
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? DeliveryCustomerName { get; set; }
    public string? DeliveryPhoneNumber { get; set; }
    public string? DeliveryAddress { get; set; }
    public decimal? DeliveryFee { get; set; }
    public decimal? OrderSubTotal { get; set; }
    public decimal? OrderTotalAfterDiscount { get; set; }
    public List<PendingOnlineOrderItemDto> Items { get; set; } = new();
}

public class OnlineOrderAckItemDto
{
    public int OnlineOrderId { get; set; }
    public bool Accepted { get; set; }
    public int? LocalOrderId { get; set; }
    public int? DailySequenceNumber { get; set; }
    public string? Error { get; set; }
}

public class OnlineOrderAckRequestDto
{
    public List<OnlineOrderAckItemDto> Results { get; set; } = new();
}

public class OnlineOrderStatusItemDto
{
    public int OnlineOrderId { get; set; }
    public string OrderStatus { get; set; } = "Pending";
    public string? PaymentStatus { get; set; }
    public string? DeliveryStatus { get; set; }
    public int? DailySequenceNumber { get; set; }
}

public class OnlineOrderStatusRequestDto
{
    public List<OnlineOrderStatusItemDto> Updates { get; set; } = new();
}

public class OnlineSyncCountResultDto
{
    public int Applied { get; set; }
}

// ---------------------------------------------------------------------------
// Admin screens (JWT)
// ---------------------------------------------------------------------------

/// <summary>Cloud screen: the restaurant's link to its local install.</summary>
public class OnlineSyncLinkStatusDto
{
    public bool ServerFeatureEnabled { get; set; }
    public int CommercialUserId { get; set; }
    public bool Exists { get; set; }
    public bool IsEnabled { get; set; }
    public string? KeyPrefix { get; set; }
    public DateTime? LastSeenAt { get; set; }
    public bool IsOnline { get; set; }
    public DateTime? LastMenuPushAt { get; set; }
    public string? ClientMachine { get; set; }
    public string? ClientVersion { get; set; }
    public int PendingOrders { get; set; }
    public int OfflineAfterSeconds { get; set; }
}

public class OnlineSyncGeneratedKeyDto
{
    /// <summary>Shown once; only its hash is stored.</summary>
    public string SyncKey { get; set; } = "";
    public OnlineSyncLinkStatusDto Link { get; set; } = new();
}

public class UpdateOnlineSyncLinkRequest
{
    public bool IsEnabled { get; set; }
}

/// <summary>Local screen: this install's connection to the cloud.</summary>
public class OnlineSyncClientStatusDto
{
    public bool ClientFeatureEnabled { get; set; }
    public bool Configured { get; set; }
    public string CloudBaseUrl { get; set; } = "";
    public bool HasKey { get; set; }
    public string? SyncKeyMasked { get; set; }
    public bool IsEnabled { get; set; }
    public bool IsConnected { get; set; }
    public bool IsSyncInProgress { get; set; }
    public int? RemoteCommercialUserId { get; set; }
    public string? RemoteRestaurantName { get; set; }
    public string? MenuPath { get; set; }
    public string? OrderPath { get; set; }
    public DateTime? LastConnectedAt { get; set; }
    public DateTime? LastMenuPushAt { get; set; }
    public DateTime? LastOrdersPullAt { get; set; }
    public int OrdersImportedCount { get; set; }
    public string? LastError { get; set; }
    public DateTime? LastErrorAt { get; set; }
}

public class UpdateOnlineSyncClientRequest
{
    public string? CloudBaseUrl { get; set; }

    /// <summary>Empty keeps the saved key.</summary>
    public string? SyncKey { get; set; }

    public bool IsEnabled { get; set; }
}

public class OnlineSyncRunResultDto
{
    public bool Success { get; set; }
    public bool Connected { get; set; }
    public int OrdersImported { get; set; }
    public int OrdersRejected { get; set; }
    public int StatusesPushed { get; set; }
    public bool MenuPushed { get; set; }
    public int ImagesUploaded { get; set; }
    public List<string> Errors { get; set; } = new();
}
