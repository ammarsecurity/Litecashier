using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RestaurantPOS.Configuration;
using RestaurantPOS.Db;
using RestaurantPOS.Hubs;
using RestaurantPOS.Models;
using RestaurantPOS.Models.OnlineSync;

namespace RestaurantPOS.Services.OnlineSync;

public record OnlineSyncAuthResult(OnlineSyncLink? Link, string? Error);

public record OnlineOrderingState(bool Linked, bool AcceptingOrders);

public interface IOnlineSyncServerService
{
    bool ServerEnabled { get; }

    Task<OnlineSyncAuthResult> AuthenticateAsync(string? key, string? clientMachine, string? clientVersion, CancellationToken cancellationToken);

    Task<OnlineSyncHandshakeDto> HandshakeAsync(OnlineSyncLink link, CancellationToken cancellationToken);

    ImageCheckResultDto CheckImages(ImageCheckRequestDto request);

    Task<string?> SaveImageAsync(string hash, string extension, Stream content, long length, CancellationToken cancellationToken);

    Task<MenuPushResultDto> ApplyMenuAsync(OnlineSyncLink link, MenuSnapshotDto snapshot, CancellationToken cancellationToken);

    /// <summary>Cancels online orders the local install did not receive in time (one tenant, or all when null).</summary>
    Task<int> ExpireStaleOrdersAsync(int? commercialUserId, CancellationToken cancellationToken);

    Task<List<PendingOnlineOrderDto>> GetPendingOrdersAsync(OnlineSyncLink link, int take, CancellationToken cancellationToken);

    Task<int> AckOrdersAsync(OnlineSyncLink link, OnlineOrderAckRequestDto request, CancellationToken cancellationToken);

    Task<int> ApplyOrderStatusesAsync(OnlineSyncLink link, OnlineOrderStatusRequestDto request, CancellationToken cancellationToken);

    /// <summary>Public ordering gate: a linked restaurant takes online orders only while its local install is online.</summary>
    Task<OnlineOrderingState> GetOrderingStateAsync(int commercialUserId, CancellationToken cancellationToken = default);

    /// <summary>True when the cloud menu of this restaurant is owned by its local install (cloud edits are blocked).</summary>
    Task<bool> IsMenuManagedLocallyAsync(int commercialUserId, CancellationToken cancellationToken = default);

    Task<OnlineSyncLinkStatusDto> GetLinkStatusAsync(int commercialUserId, CancellationToken cancellationToken);

    Task<OnlineSyncGeneratedKeyDto> GenerateKeyAsync(int commercialUserId, CancellationToken cancellationToken);

    Task<OnlineSyncLinkStatusDto> UpdateLinkAsync(int commercialUserId, bool isEnabled, CancellationToken cancellationToken);
}

public class OnlineSyncServerService : IOnlineSyncServerService
{
    private const int MaxNameLength = 300;
    private const int MaxDescriptionLength = 4000;
    private const int MaxStatusLength = 50;

    private readonly DbConfig _db;
    private readonly OnlineSyncOptions _options;
    private readonly IHubContext<OrderHub> _hub;
    private readonly ILogger<OnlineSyncServerService> _logger;

    public OnlineSyncServerService(
        DbConfig db,
        IOptions<OnlineSyncOptions> options,
        IHubContext<OrderHub> hub,
        ILogger<OnlineSyncServerService> logger)
    {
        _db = db;
        _options = options.Value;
        _hub = hub;
        _logger = logger;
    }

    public bool ServerEnabled => _options.ServerEnabled;

    // ------------------------------------------------------------------
    // Authentication
    // ------------------------------------------------------------------

    public async Task<OnlineSyncAuthResult> AuthenticateAsync(
        string? key,
        string? clientMachine,
        string? clientVersion,
        CancellationToken cancellationToken)
    {
        if (!_options.ServerEnabled)
        {
            return new OnlineSyncAuthResult(null, OnlineSyncErrors.ServerModeDisabled);
        }

        if (string.IsNullOrWhiteSpace(key) || !key.Trim().StartsWith(OnlineSyncCrypto.KeyPrefix, StringComparison.Ordinal))
        {
            return new OnlineSyncAuthResult(null, OnlineSyncErrors.InvalidKey);
        }

        var hash = OnlineSyncCrypto.HashKey(key);
        var link = await _db.OnlineSyncLinks.AsNoTracking()
            .FirstOrDefaultAsync(x => x.KeyHash == hash && !x.IsDeleted, cancellationToken);

        if (link == null)
        {
            return new OnlineSyncAuthResult(null, OnlineSyncErrors.InvalidKey);
        }

        var ownerExists = await _db.Users.AsNoTracking()
            .AnyAsync(u => u.Id == link.CommercialUserId && u.Role == "Commercial" && !u.IsDeleted, cancellationToken);
        if (!ownerExists)
        {
            return new OnlineSyncAuthResult(null, OnlineSyncErrors.InvalidKey);
        }

        if (!link.IsEnabled)
        {
            return new OnlineSyncAuthResult(null, OnlineSyncErrors.LinkDisabled);
        }

        var now = DateTime.Now;
        var machine = Truncate(clientMachine, 100);
        var version = Truncate(clientVersion, 50);
        if (link.LastSeenAt == null
            || link.LastSeenAt < now.AddSeconds(-5)
            || link.ClientMachine != machine
            || link.ClientVersion != version)
        {
            await _db.OnlineSyncLinks
                .Where(x => x.Id == link.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.LastSeenAt, now)
                    .SetProperty(x => x.ClientMachine, machine)
                    .SetProperty(x => x.ClientVersion, version), cancellationToken);
            link.LastSeenAt = now;
            link.ClientMachine = machine;
            link.ClientVersion = version;
        }

        return new OnlineSyncAuthResult(link, null);
    }

    public async Task<OnlineSyncHandshakeDto> HandshakeAsync(OnlineSyncLink link, CancellationToken cancellationToken)
    {
        var owner = await _db.Users.AsNoTracking()
            .FirstAsync(u => u.Id == link.CommercialUserId, cancellationToken);
        var pending = await _db.CustomerOrders.AsNoTracking()
            .CountAsync(o => o.InsertByUserId == link.CommercialUserId
                && o.OnlineSyncStatus == OnlineOrderSyncStatuses.AwaitingLocal
                && !o.IsDeleted, cancellationToken);

        return new OnlineSyncHandshakeDto
        {
            CommercialUserId = link.CommercialUserId,
            RestaurantName = owner.RestaurantName ?? owner.Name,
            ServerTime = DateTime.Now,
            PendingOrders = pending,
        };
    }

    // ------------------------------------------------------------------
    // Images (content-addressed: os-{sha256}.{ext})
    // ------------------------------------------------------------------

    public ImageCheckResultDto CheckImages(ImageCheckRequestDto request)
    {
        var result = new ImageCheckResultDto();
        var directory = OnlineSyncCrypto.ImagesDirectory();

        foreach (var entry in (request.Hashes ?? new List<string>()).Distinct(StringComparer.Ordinal).Take(5000))
        {
            // Entries are "hash.ext"
            if (!TryParseImageToken(entry, out var hash, out var ext))
            {
                continue;
            }

            if (!File.Exists(Path.Combine(directory, OnlineSyncCrypto.ImageFileName(hash, ext))))
            {
                result.Missing.Add($"{hash}.{ext}");
            }
        }

        return result;
    }

    public async Task<string?> SaveImageAsync(string hash, string extension, Stream content, long length, CancellationToken cancellationToken)
    {
        var ext = OnlineSyncCrypto.NormalizeImageExtension(extension);
        if (!OnlineSyncCrypto.IsValidHash(hash) || ext == null || length <= 0 || length > _options.MaxImageBytes)
        {
            return OnlineSyncErrors.InvalidImage;
        }

        var directory = OnlineSyncCrypto.ImagesDirectory();
        Directory.CreateDirectory(directory);
        var finalPath = Path.Combine(directory, OnlineSyncCrypto.ImageFileName(hash, ext));
        if (File.Exists(finalPath))
        {
            return null;
        }

        byte[] bytes;
        using (var buffer = new MemoryStream())
        {
            await content.CopyToAsync(buffer, cancellationToken);
            if (buffer.Length == 0 || buffer.Length > _options.MaxImageBytes)
            {
                return OnlineSyncErrors.InvalidImage;
            }

            bytes = buffer.ToArray();
        }

        if (!OnlineSyncCrypto.LooksLikeImage(bytes.AsSpan(0, Math.Min(bytes.Length, 16)), ext))
        {
            return OnlineSyncErrors.InvalidImage;
        }

        if (!string.Equals(OnlineSyncCrypto.Sha256Hex(bytes), hash, StringComparison.Ordinal))
        {
            return OnlineSyncErrors.ImageHashMismatch;
        }

        // Write to a temp file then move, so a half-written file is never served.
        var tempPath = finalPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(tempPath, bytes, cancellationToken);
            File.Move(tempPath, finalPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* best effort */ }
            }
        }

        return null;
    }

    // ------------------------------------------------------------------
    // Menu
    // ------------------------------------------------------------------

    public async Task<MenuPushResultDto> ApplyMenuAsync(OnlineSyncLink link, MenuSnapshotDto snapshot, CancellationToken cancellationToken)
    {
        var commercialUserId = link.CommercialUserId;
        var imagesDirectory = OnlineSyncCrypto.ImagesDirectory();

        var snapshotTags = (snapshot.Tags ?? new List<MenuTagDto>())
            .Where(t => IsValidSyncId(t.SyncId) && !string.IsNullOrWhiteSpace(t.Name))
            .GroupBy(t => t.SyncId, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
        var snapshotItems = (snapshot.Items ?? new List<MenuItemDto>())
            .Where(i => IsValidSyncId(i.SyncId) && !string.IsNullOrWhiteSpace(i.Name))
            .GroupBy(i => i.SyncId, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            _db.ChangeTracker.Clear();
            var result = new MenuPushResultDto();
            var missingImages = new HashSet<string>(StringComparer.Ordinal);

            await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);

            // ---------------- Tags ----------------
            var existingTags = await _db.Tags
                .Where(t => t.InsertByUserId == commercialUserId
                    || (t.User != null && t.User.InsertByUserId == commercialUserId))
                .ToListAsync(cancellationToken);

            var tagsBySyncId = BuildSyncIdLookup(existingTags, t => t.SyncId, t => t.IsDeleted);
            var matchedTags = new HashSet<Tag>();
            var tagForSyncId = new Dictionary<string, Tag>(StringComparer.OrdinalIgnoreCase);

            foreach (var dto in snapshotTags)
            {
                var name = Truncate(dto.Name.Trim(), MaxNameLength)!;
                if (!tagsBySyncId.TryGetValue(dto.SyncId, out var tag) || matchedTags.Contains(tag))
                {
                    // Adopt a cloud tag created before the restaurant was linked (same name, no sync id yet).
                    tag = existingTags.FirstOrDefault(t => !matchedTags.Contains(t)
                        && !t.IsDeleted
                        && string.IsNullOrEmpty(t.SyncId)
                        && string.Equals(t.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase));
                }

                if (tag == null)
                {
                    tag = new Tag { InsertByUserId = commercialUserId };
                    _db.Tags.Add(tag);
                    existingTags.Add(tag);
                }

                tag.SyncId = dto.SyncId;
                tag.Name = name;
                tag.IsForAll = dto.IsForAll;
                tag.IsDeleted = false;
                matchedTags.Add(tag);
                tagForSyncId[dto.SyncId] = tag;
                result.TagsUpserted++;
            }

            foreach (var tag in existingTags.Where(t => !t.IsDeleted && !matchedTags.Contains(t)))
            {
                tag.IsDeleted = true;
                result.TagsRemoved++;
            }

            await _db.SaveChangesAsync(cancellationToken);

            // Parents need ids, so they are set after the first save.
            foreach (var dto in snapshotTags)
            {
                var tag = tagForSyncId[dto.SyncId];
                int? parentId = null;
                if (!string.IsNullOrEmpty(dto.ParentSyncId)
                    && tagForSyncId.TryGetValue(dto.ParentSyncId, out var parent)
                    && parent.Id != tag.Id)
                {
                    parentId = parent.Id;
                }

                if (tag.ParentTagId != parentId)
                {
                    tag.ParentTagId = parentId;
                }
            }

            // ---------------- Items ----------------
            var existingItems = await _db.Items
                .Where(i => i.InsertByUserId == commercialUserId
                    || (i.User != null && i.User.InsertByUserId == commercialUserId))
                .ToListAsync(cancellationToken);

            var itemsBySyncId = BuildSyncIdLookup(existingItems, i => i.SyncId, i => i.IsDeleted);
            var matchedItems = new HashSet<Item>();

            foreach (var dto in snapshotItems)
            {
                var name = Truncate(dto.Name.Trim(), MaxNameLength)!;
                if (!itemsBySyncId.TryGetValue(dto.SyncId, out var item) || matchedItems.Contains(item))
                {
                    item = existingItems.FirstOrDefault(i => !matchedItems.Contains(i)
                        && !i.IsDeleted
                        && string.IsNullOrEmpty(i.SyncId)
                        && string.Equals(i.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase));
                }

                if (item == null)
                {
                    item = new Item
                    {
                        Name = name,
                        InsertByUserId = commercialUserId,
                        PurchasingPrice = 0,
                    };
                    _db.Items.Add(item);
                    existingItems.Add(item);
                }

                item.SyncId = dto.SyncId;
                item.Name = name;
                item.Description = Truncate(dto.Description, MaxDescriptionLength);
                item.Code = string.IsNullOrWhiteSpace(dto.Code)
                    ? "OS" + dto.SyncId.Replace("-", "")[..10].ToUpperInvariant()
                    : Truncate(dto.Code.Trim(), 100);
                item.Tags = Truncate(dto.Tags?.Trim(), MaxNameLength);
                item.SellingPrice = Math.Max(0, dto.SellingPrice);
                item.DisCountPrice = Math.Max(0, dto.DiscountPrice);
                item.IsAvailable = dto.IsAvailable;
                item.IsDeleted = false;
                item.Image = ResolveImage(dto.Image, item.Image, imagesDirectory, missingImages);
                matchedItems.Add(item);
                result.ItemsUpserted++;
            }

            foreach (var item in existingItems.Where(i => !i.IsDeleted && !matchedItems.Contains(i)))
            {
                item.IsDeleted = true;
                result.ItemsRemoved++;
            }

            // ---------------- Restaurant identity ----------------
            var owner = await _db.Users.FirstAsync(u => u.Id == commercialUserId, cancellationToken);
            if (!string.IsNullOrWhiteSpace(snapshot.RestaurantName))
            {
                owner.RestaurantName = Truncate(snapshot.RestaurantName.Trim(), 200);
            }

            if (snapshot.Logo != null)
            {
                owner.Logo = ResolveImage(snapshot.Logo, owner.Logo, imagesDirectory, missingImages);
            }

            var trackedLink = await _db.OnlineSyncLinks.FirstAsync(x => x.Id == link.Id, cancellationToken);
            trackedLink.LastMenuPushAt = DateTime.Now;
            trackedLink.MenuHash = missingImages.Count == 0 ? Truncate(snapshot.Hash, 64) : null;

            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            result.MissingImages = missingImages.ToList();
            return result;
        });
    }

    // ------------------------------------------------------------------
    // Orders
    // ------------------------------------------------------------------

    public async Task<List<PendingOnlineOrderDto>> GetPendingOrdersAsync(OnlineSyncLink link, int take, CancellationToken cancellationToken)
    {
        var commercialUserId = link.CommercialUserId;
        take = Math.Clamp(take, 1, 50);

        // Orders the restaurant never received in time are cancelled, so no stale order reaches the kitchen.
        await ExpireStaleOrdersAsync(commercialUserId, cancellationToken);

        var orders = await _db.CustomerOrders.AsNoTracking()
            .Include(o => o.CustomerOrderItem!)
                .ThenInclude(i => i.Item)
            .Where(o => o.InsertByUserId == commercialUserId
                && o.OnlineSyncStatus == OnlineOrderSyncStatuses.AwaitingLocal
                && !o.IsDeleted)
            .OrderBy(o => o.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

        return orders.Select(o => new PendingOnlineOrderDto
        {
            OnlineOrderId = o.Id,
            OrderCode = o.OrderCode,
            OrderType = o.OrderType,
            PaymentMethod = o.PaymentMethod,
            PaymentStatus = o.PaymentStatus,
            Notes = o.Notes,
            CreatedAt = o.InsertDate,
            DeliveryCustomerName = o.DeliveryCustomerName,
            DeliveryPhoneNumber = o.DeliveryPhoneNumber,
            DeliveryAddress = o.DeliveryAddress,
            DeliveryFee = o.DeliveryFee,
            OrderSubTotal = o.OrderSubTotal,
            OrderTotalAfterDiscount = o.OrderTotalAfterDiscount,
            Items = (o.CustomerOrderItem ?? new List<CustomerOrderItem>())
                .Where(i => !i.IsDeleted)
                .Select(i => new PendingOnlineOrderItemDto
                {
                    ItemSyncId = i.Item?.SyncId,
                    ItemName = i.Item?.Name ?? "",
                    Quantity = i.Quantity,
                    SellingPrice = i.SellingPrice,
                    Notes = i.Notes,
                })
                .ToList(),
        }).ToList();
    }

    public async Task<int> ExpireStaleOrdersAsync(int? commercialUserId, CancellationToken cancellationToken)
    {
        if (!_options.ServerEnabled) return 0;

        var expiryCutoff = DateTime.Now.AddMinutes(-Math.Max(1, _options.PendingOrderExpiryMinutes));
        var query = _db.CustomerOrders
            .Where(o => o.OnlineSyncStatus == OnlineOrderSyncStatuses.AwaitingLocal
                && o.InsertDate < expiryCutoff
                && !o.IsDeleted);
        if (commercialUserId.HasValue)
        {
            query = query.Where(o => o.InsertByUserId == commercialUserId.Value);
        }

        var expired = await query.Take(500).ToListAsync(cancellationToken);
        if (expired.Count == 0) return 0;

        foreach (var order in expired)
        {
            order.OnlineSyncStatus = OnlineOrderSyncStatuses.Expired;
            order.OrderStatus = "Cancelled";
        }

        await _db.SaveChangesAsync(cancellationToken);
        foreach (var order in expired)
        {
            await NotifyOrderUpdatedAsync(order);
        }

        _logger.LogWarning("Cancelled {Count} online order(s) that the local install did not receive within {Minutes} minutes",
            expired.Count, _options.PendingOrderExpiryMinutes);
        return expired.Count;
    }

    public async Task<int> AckOrdersAsync(OnlineSyncLink link, OnlineOrderAckRequestDto request, CancellationToken cancellationToken)
    {
        var results = (request.Results ?? new List<OnlineOrderAckItemDto>())
            .GroupBy(r => r.OnlineOrderId)
            .Select(g => g.Last())
            .Take(200)
            .ToList();
        if (results.Count == 0) return 0;

        var ids = results.Select(r => r.OnlineOrderId).ToList();
        var orders = await _db.CustomerOrders
            .Where(o => ids.Contains(o.Id) && o.InsertByUserId == link.CommercialUserId && o.OnlineSyncStatus != null)
            .ToListAsync(cancellationToken);

        var changed = new List<CustomerOrder>();
        var now = DateTime.Now;
        foreach (var r in results)
        {
            var order = orders.FirstOrDefault(o => o.Id == r.OnlineOrderId);
            if (order == null) continue;

            if (r.Accepted)
            {
                if (order.OnlineSyncStatus == OnlineOrderSyncStatuses.Rejected) continue;

                // The local install holds the order, so an order expired meanwhile is live again.
                if (order.OnlineSyncStatus == OnlineOrderSyncStatuses.Expired && order.OrderStatus == "Cancelled")
                {
                    order.OrderStatus = "Pending";
                }

                order.OnlineSyncStatus = OnlineOrderSyncStatuses.Received;
                order.OnlineReceivedAt ??= now;
                if (r.DailySequenceNumber is > 0)
                {
                    order.DailySequenceNumber = r.DailySequenceNumber;
                }

                changed.Add(order);
            }
            else if (order.OnlineSyncStatus == OnlineOrderSyncStatuses.AwaitingLocal)
            {
                order.OnlineSyncStatus = OnlineOrderSyncStatuses.Rejected;
                order.OrderStatus = "Cancelled";
                _logger.LogWarning("Local install rejected online order {OrderId}: {Error}", order.Id, r.Error);
                changed.Add(order);
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
        foreach (var order in changed)
        {
            await NotifyOrderUpdatedAsync(order);
        }

        return changed.Count;
    }

    public async Task<int> ApplyOrderStatusesAsync(OnlineSyncLink link, OnlineOrderStatusRequestDto request, CancellationToken cancellationToken)
    {
        var updates = (request.Updates ?? new List<OnlineOrderStatusItemDto>())
            .Where(u => !string.IsNullOrWhiteSpace(u.OrderStatus))
            .GroupBy(u => u.OnlineOrderId)
            .Select(g => g.Last())
            .Take(500)
            .ToList();
        if (updates.Count == 0) return 0;

        var ids = updates.Select(u => u.OnlineOrderId).ToList();
        var orders = await _db.CustomerOrders
            .Where(o => ids.Contains(o.Id)
                && o.InsertByUserId == link.CommercialUserId
                && o.OnlineSyncStatus == OnlineOrderSyncStatuses.Received)
            .ToListAsync(cancellationToken);

        var changed = new List<CustomerOrder>();
        foreach (var u in updates)
        {
            var order = orders.FirstOrDefault(o => o.Id == u.OnlineOrderId);
            if (order == null) continue;

            order.OrderStatus = Truncate(u.OrderStatus.Trim(), MaxStatusLength)!;
            if (!string.IsNullOrWhiteSpace(u.PaymentStatus))
            {
                order.PaymentStatus = Truncate(u.PaymentStatus.Trim(), MaxStatusLength)!;
            }

            order.DeliveryStatus = Truncate(u.DeliveryStatus?.Trim(), MaxStatusLength);
            if (u.DailySequenceNumber is > 0)
            {
                order.DailySequenceNumber = u.DailySequenceNumber;
            }

            changed.Add(order);
        }

        await _db.SaveChangesAsync(cancellationToken);
        foreach (var order in changed)
        {
            await NotifyOrderUpdatedAsync(order);
        }

        return changed.Count;
    }

    // ------------------------------------------------------------------
    // Gates used by the public menu and the admin item endpoints
    // ------------------------------------------------------------------

    public async Task<OnlineOrderingState> GetOrderingStateAsync(int commercialUserId, CancellationToken cancellationToken = default)
    {
        if (!_options.ServerEnabled)
        {
            return new OnlineOrderingState(false, true);
        }

        var link = await _db.OnlineSyncLinks.AsNoTracking()
            .FirstOrDefaultAsync(x => x.CommercialUserId == commercialUserId && x.IsEnabled && !x.IsDeleted, cancellationToken);
        if (link == null)
        {
            return new OnlineOrderingState(false, true);
        }

        return new OnlineOrderingState(true, IsOnline(link));
    }

    public async Task<bool> IsMenuManagedLocallyAsync(int commercialUserId, CancellationToken cancellationToken = default)
    {
        if (!_options.ServerEnabled) return false;
        return await _db.OnlineSyncLinks.AsNoTracking()
            .AnyAsync(x => x.CommercialUserId == commercialUserId && x.IsEnabled && !x.IsDeleted, cancellationToken);
    }

    // ------------------------------------------------------------------
    // Admin (cloud screen)
    // ------------------------------------------------------------------

    public async Task<OnlineSyncLinkStatusDto> GetLinkStatusAsync(int commercialUserId, CancellationToken cancellationToken)
    {
        var link = await _db.OnlineSyncLinks.AsNoTracking()
            .FirstOrDefaultAsync(x => x.CommercialUserId == commercialUserId && !x.IsDeleted, cancellationToken);
        var pending = await _db.CustomerOrders.AsNoTracking()
            .CountAsync(o => o.InsertByUserId == commercialUserId
                && o.OnlineSyncStatus == OnlineOrderSyncStatuses.AwaitingLocal
                && !o.IsDeleted, cancellationToken);

        return new OnlineSyncLinkStatusDto
        {
            ServerFeatureEnabled = _options.ServerEnabled,
            CommercialUserId = commercialUserId,
            Exists = link != null,
            IsEnabled = link?.IsEnabled ?? false,
            KeyPrefix = link?.KeyPrefix,
            LastSeenAt = link?.LastSeenAt,
            IsOnline = link != null && link.IsEnabled && IsOnline(link),
            LastMenuPushAt = link?.LastMenuPushAt,
            ClientMachine = link?.ClientMachine,
            ClientVersion = link?.ClientVersion,
            PendingOrders = pending,
            OfflineAfterSeconds = _options.OfflineAfterSeconds,
        };
    }

    public async Task<OnlineSyncGeneratedKeyDto> GenerateKeyAsync(int commercialUserId, CancellationToken cancellationToken)
    {
        var key = OnlineSyncCrypto.GenerateKey();
        var link = await _db.OnlineSyncLinks
            .FirstOrDefaultAsync(x => x.CommercialUserId == commercialUserId, cancellationToken);

        if (link == null)
        {
            link = new OnlineSyncLink { CommercialUserId = commercialUserId };
            _db.OnlineSyncLinks.Add(link);
        }

        link.KeyHash = OnlineSyncCrypto.HashKey(key);
        link.KeyPrefix = key[..Math.Min(12, key.Length)];
        link.IsEnabled = true;
        link.IsDeleted = false;
        link.LastSeenAt = null;
        link.MenuHash = null;
        await _db.SaveChangesAsync(cancellationToken);

        return new OnlineSyncGeneratedKeyDto
        {
            SyncKey = key,
            Link = await GetLinkStatusAsync(commercialUserId, cancellationToken),
        };
    }

    public async Task<OnlineSyncLinkStatusDto> UpdateLinkAsync(int commercialUserId, bool isEnabled, CancellationToken cancellationToken)
    {
        var link = await _db.OnlineSyncLinks
            .FirstOrDefaultAsync(x => x.CommercialUserId == commercialUserId && !x.IsDeleted, cancellationToken);
        if (link != null && link.IsEnabled != isEnabled)
        {
            link.IsEnabled = isEnabled;
            await _db.SaveChangesAsync(cancellationToken);
        }

        return await GetLinkStatusAsync(commercialUserId, cancellationToken);
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private bool IsOnline(OnlineSyncLink link) =>
        link.LastSeenAt.HasValue
        && link.LastSeenAt.Value >= DateTime.Now.AddSeconds(-Math.Max(30, _options.OfflineAfterSeconds));

    private async Task NotifyOrderUpdatedAsync(CustomerOrder order)
    {
        try
        {
            await _hub.Clients.All.SendAsync("PublicOrderUpdated", new
            {
                CommercialUserId = order.InsertByUserId,
                OrderId = order.Id,
                OrderCode = order.OrderCode,
                OrderStatus = order.OrderStatus,
                PaymentStatus = order.PaymentStatus,
                HiddenFromQueueDisplay = order.HiddenFromQueueDisplay,
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SignalR PublicOrderUpdated failed for order {OrderId}", order.Id);
        }
    }

    /// <summary>
    /// "os-hash.ext" when the cloud has the file; the previous value when it is not uploaded yet; null when there is no image.
    /// </summary>
    private static string? ResolveImage(MenuImageRefDto? image, string? current, string imagesDirectory, HashSet<string> missing)
    {
        if (image == null) return null;

        var ext = OnlineSyncCrypto.NormalizeImageExtension(image.Extension);
        if (!OnlineSyncCrypto.IsValidHash(image.Hash) || ext == null) return null;

        var fileName = OnlineSyncCrypto.ImageFileName(image.Hash, ext);
        if (File.Exists(Path.Combine(imagesDirectory, fileName)))
        {
            return fileName;
        }

        missing.Add($"{image.Hash}.{ext}");
        return current;
    }

    private static bool TryParseImageToken(string? token, out string hash, out string ext)
    {
        hash = "";
        ext = "";
        if (string.IsNullOrWhiteSpace(token)) return false;

        var dot = token.IndexOf('.');
        if (dot <= 0) return false;

        var h = token[..dot];
        var e = OnlineSyncCrypto.NormalizeImageExtension(token[(dot + 1)..]);
        if (!OnlineSyncCrypto.IsValidHash(h) || e == null) return false;

        hash = h;
        ext = e;
        return true;
    }

    private static Dictionary<string, T> BuildSyncIdLookup<T>(IEnumerable<T> rows, Func<T, string?> syncId, Func<T, bool> isDeleted)
        where T : class
    {
        var map = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        // Live rows win over soft-deleted rows that carry the same sync id.
        foreach (var row in rows.OrderBy(isDeleted))
        {
            var id = syncId(row);
            if (!string.IsNullOrEmpty(id) && !map.ContainsKey(id))
            {
                map[id] = row;
            }
        }

        return map;
    }

    private static bool IsValidSyncId(string? syncId) =>
        !string.IsNullOrWhiteSpace(syncId) && syncId.Length <= 36 && Guid.TryParse(syncId, out _);

    private static string? Truncate(string? value, int max) =>
        value == null ? null : value.Length <= max ? value : value[..max];
}
