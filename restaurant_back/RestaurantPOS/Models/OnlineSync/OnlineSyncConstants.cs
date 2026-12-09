namespace RestaurantPOS.Models.OnlineSync;

/// <summary>Values of <see cref="CustomerOrder.OnlineSyncStatus"/> on the cloud server.</summary>
public static class OnlineOrderSyncStatuses
{
    /// <summary>Created from the online menu; the local install has not received it yet.</summary>
    public const string AwaitingLocal = "AwaitingLocal";

    /// <summary>The local install imported the order.</summary>
    public const string Received = "Received";

    /// <summary>The local install could not import the order (for example a removed dish).</summary>
    public const string Rejected = "Rejected";

    /// <summary>Not received in time; cancelled so the customer is not left waiting.</summary>
    public const string Expired = "Expired";
}

public static class OnlineSyncHeaders
{
    public const string SyncKey = "X-Sync-Key";
    public const string ClientMachine = "X-Sync-Machine";
    public const string ClientVersion = "X-Sync-Version";
}

/// <summary>Error codes returned in GlobalResponse.Message; the frontend translates them.</summary>
public static class OnlineSyncErrors
{
    public const string ServerModeDisabled = "onlineSyncServerDisabled";
    public const string InvalidKey = "onlineSyncInvalidKey";
    public const string LinkDisabled = "onlineSyncLinkDisabled";
    public const string RestaurantOffline = "restaurantOfflineForOrders";
    public const string MenuManagedLocally = "menuManagedByLocalSystem";
    public const string InvalidImage = "onlineSyncInvalidImage";
    public const string ImageHashMismatch = "onlineSyncImageHashMismatch";
    public const string ClientModeDisabled = "onlineSyncClientDisabled";
    public const string InvalidCloudUrl = "onlineSyncInvalidCloudUrl";
    public const string MissingKey = "onlineSyncMissingKey";
    public const string SyncInProgress = "onlineSyncInProgress";
}
