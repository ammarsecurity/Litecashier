using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RestaurantPOS.Configuration;
using RestaurantPOS.Db;
using RestaurantPOS.Hubs;
using RestaurantPOS.Models;
using RestaurantPOS.Models.OnlineSync;
using RestaurantPOS.Models.Response;

namespace RestaurantPOS.Services.OnlineSync;

public interface IOnlineSyncClientService
{
    bool IsSyncInProgress { get; }

    Task<OnlineSyncClientStatusDto> GetStatusAsync(int commercialUserId, CancellationToken cancellationToken);

    /// <summary>Returns an error code from <see cref="OnlineSyncErrors"/>, or null on success.</summary>
    Task<string?> UpdateSettingsAsync(int commercialUserId, UpdateOnlineSyncClientRequest request, CancellationToken cancellationToken);

    /// <summary>One sync cycle: heartbeat, pull and import orders, push statuses, and push the menu when due.</summary>
    Task<OnlineSyncRunResultDto> RunAsync(int commercialUserId, bool forceMenu, bool checkMenu, CancellationToken cancellationToken);
}

/// <summary>
/// Local install side of the online menu sync. All traffic is outbound HTTPS to the cloud,
/// so the restaurant needs no public IP or open port.
/// </summary>
public class OnlineSyncClientService : IOnlineSyncClientService
{
    public const string HttpClientName = "OnlineSync";

    private const int OrdersBatchSize = 20;
    private const int MaxOrderBatchesPerRun = 5;
    private const string OnlineOrderNotePrefix = "طلب أونلاين";

    private static readonly SemaphoreSlim RunLock = new(1, 1);
    private static readonly ConcurrentDictionary<string, (long Length, DateTime Modified, string Hash, string Extension)> ImageHashCache = new();
    private static readonly ConcurrentDictionary<string, DateTime> FailedImageUploads = new(StringComparer.Ordinal);
    private static readonly TimeSpan FailedImageRetryAfter = TimeSpan.FromMinutes(10);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly DbConfig _db;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IHubContext<OrderHub> _hub;
    private readonly OnlineSyncOptions _options;
    private readonly ILogger<OnlineSyncClientService> _logger;

    public OnlineSyncClientService(
        DbConfig db,
        IHttpClientFactory httpClientFactory,
        IHubContext<OrderHub> hub,
        IOptions<OnlineSyncOptions> options,
        ILogger<OnlineSyncClientService> logger)
    {
        _db = db;
        _httpClientFactory = httpClientFactory;
        _hub = hub;
        _options = options.Value;
        _logger = logger;
    }

    public bool IsSyncInProgress => RunLock.CurrentCount == 0;

    // ------------------------------------------------------------------
    // Settings
    // ------------------------------------------------------------------

    public async Task<OnlineSyncClientStatusDto> GetStatusAsync(int commercialUserId, CancellationToken cancellationToken)
    {
        var client = await _db.OnlineSyncClients.AsNoTracking()
            .FirstOrDefaultAsync(x => x.CommercialUserId == commercialUserId && !x.IsDeleted, cancellationToken);

        var dto = new OnlineSyncClientStatusDto
        {
            ClientFeatureEnabled = _options.ClientEnabled,
            IsSyncInProgress = IsSyncInProgress,
        };

        if (client == null)
        {
            return dto;
        }

        var connectedCutoff = DateTime.Now.AddSeconds(-Math.Max(30, _options.OfflineAfterSeconds));
        dto.Configured = !string.IsNullOrWhiteSpace(client.CloudBaseUrl) && !string.IsNullOrWhiteSpace(client.SyncKey);
        dto.CloudBaseUrl = client.CloudBaseUrl;
        dto.HasKey = !string.IsNullOrWhiteSpace(client.SyncKey);
        dto.SyncKeyMasked = OnlineSyncCrypto.MaskKey(client.SyncKey);
        dto.IsEnabled = client.IsEnabled;
        dto.IsConnected = client.IsEnabled && client.LastConnectedAt.HasValue && client.LastConnectedAt.Value >= connectedCutoff;
        dto.RemoteCommercialUserId = client.RemoteCommercialUserId;
        dto.RemoteRestaurantName = client.RemoteRestaurantName;
        dto.MenuPath = client.RemoteCommercialUserId.HasValue ? $"/menu/{client.RemoteCommercialUserId}" : null;
        dto.OrderPath = client.RemoteCommercialUserId.HasValue ? $"/order/{client.RemoteCommercialUserId}" : null;
        dto.LastConnectedAt = client.LastConnectedAt;
        dto.LastMenuPushAt = client.LastMenuPushAt;
        dto.LastOrdersPullAt = client.LastOrdersPullAt;
        dto.OrdersImportedCount = client.OrdersImportedCount;
        dto.LastError = client.LastError;
        dto.LastErrorAt = client.LastErrorAt;
        return dto;
    }

    public async Task<string?> UpdateSettingsAsync(int commercialUserId, UpdateOnlineSyncClientRequest request, CancellationToken cancellationToken)
    {
        if (!_options.ClientEnabled)
        {
            return OnlineSyncErrors.ClientModeDisabled;
        }

        var baseUrl = NormalizeBaseUrl(request.CloudBaseUrl);
        if (baseUrl == null)
        {
            return OnlineSyncErrors.InvalidCloudUrl;
        }

        var client = await _db.OnlineSyncClients
            .FirstOrDefaultAsync(x => x.CommercialUserId == commercialUserId, cancellationToken);
        if (client == null)
        {
            client = new OnlineSyncClient { CommercialUserId = commercialUserId };
            _db.OnlineSyncClients.Add(client);
        }

        var newKey = request.SyncKey?.Trim();
        if (!string.IsNullOrEmpty(newKey) && !newKey.StartsWith(OnlineSyncCrypto.KeyPrefix, StringComparison.Ordinal))
        {
            return OnlineSyncErrors.InvalidKey;
        }

        var keyChanged = !string.IsNullOrEmpty(newKey) && newKey != client.SyncKey;
        var urlChanged = !string.Equals(baseUrl, client.CloudBaseUrl, StringComparison.OrdinalIgnoreCase);

        if (keyChanged)
        {
            client.SyncKey = newKey!;
        }

        if (string.IsNullOrWhiteSpace(client.SyncKey))
        {
            return OnlineSyncErrors.MissingKey;
        }

        client.CloudBaseUrl = baseUrl;
        client.IsEnabled = request.IsEnabled;
        client.IsDeleted = false;

        if (keyChanged || urlChanged)
        {
            // A different cloud restaurant: start over so the full menu is pushed again.
            client.RemoteCommercialUserId = null;
            client.RemoteRestaurantName = null;
            client.LastConnectedAt = null;
            client.LastMenuHash = null;
            client.LastMenuPushAt = null;
            client.LastError = null;
            client.LastErrorAt = null;
        }

        await _db.SaveChangesAsync(cancellationToken);
        return null;
    }

    // ------------------------------------------------------------------
    // Sync cycle
    // ------------------------------------------------------------------

    public async Task<OnlineSyncRunResultDto> RunAsync(int commercialUserId, bool forceMenu, bool checkMenu, CancellationToken cancellationToken)
    {
        var result = new OnlineSyncRunResultDto();

        if (!_options.ClientEnabled)
        {
            result.Errors.Add(OnlineSyncErrors.ClientModeDisabled);
            return result;
        }

        if (!await RunLock.WaitAsync(0, cancellationToken))
        {
            result.Errors.Add(OnlineSyncErrors.SyncInProgress);
            return result;
        }

        OnlineSyncClient? client = null;
        try
        {
            client = await _db.OnlineSyncClients
                .FirstOrDefaultAsync(x => x.CommercialUserId == commercialUserId && !x.IsDeleted, cancellationToken);
            if (client == null || !client.IsEnabled
                || string.IsNullOrWhiteSpace(client.CloudBaseUrl) || string.IsNullOrWhiteSpace(client.SyncKey))
            {
                result.Errors.Add(OnlineSyncErrors.MissingKey);
                return result;
            }

            using var http = CreateHttpClient(client);

            // 1) Heartbeat + identity. Nothing else runs if the cloud is unreachable.
            try
            {
                var handshake = await SendAsync<OnlineSyncHandshakeDto>(http, HttpMethod.Post, "handshake", null, cancellationToken);
                client.RemoteCommercialUserId = handshake.CommercialUserId;
                client.RemoteRestaurantName = Truncate(handshake.RestaurantName, 200);
                client.LastConnectedAt = DateTime.Now;
                result.Connected = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                result.Errors.Add(DescribeError(ex));
                return result;
            }

            // 2) Orders first: they matter most to the restaurant.
            try
            {
                await PullOrdersAsync(http, client, result, cancellationToken);
                client.LastOrdersPullAt = DateTime.Now;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Online sync: pulling orders failed");
                result.Errors.Add(DescribeError(ex));
            }

            // 3) Order statuses for the customer's tracking page.
            try
            {
                result.StatusesPushed = await PushOrderStatusesAsync(http, commercialUserId, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Online sync: pushing order statuses failed");
                result.Errors.Add(DescribeError(ex));
            }

            // 4) Menu, when it changed or is due.
            if (forceMenu || checkMenu)
            {
                try
                {
                    await PushMenuIfNeededAsync(http, client, forceMenu, result, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    _logger.LogError(ex, "Online sync: pushing the menu failed");
                    result.Errors.Add(DescribeError(ex));
                }
            }

            result.Success = result.Errors.Count == 0;
            return result;
        }
        finally
        {
            if (client != null)
            {
                await SaveRunStateAsync(client, result);
            }

            RunLock.Release();
        }
    }

    private async Task SaveRunStateAsync(OnlineSyncClient client, OnlineSyncRunResultDto result)
    {
        try
        {
            if (result.Errors.Count > 0 && !(result.Errors.Count == 1 && result.Errors[0] == OnlineSyncErrors.MissingKey))
            {
                client.LastError = Truncate(string.Join(" | ", result.Errors.Distinct()), 2000);
                client.LastErrorAt = DateTime.Now;
            }
            else if (result.Success)
            {
                client.LastError = null;
                client.LastErrorAt = null;
            }

            if (_db.Entry(client).State != EntityState.Detached)
            {
                await _db.SaveChangesAsync(CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Online sync: saving run state failed");
        }
    }

    // ------------------------------------------------------------------
    // Orders: cloud -> local
    // ------------------------------------------------------------------

    private async Task PullOrdersAsync(HttpClient http, OnlineSyncClient client, OnlineSyncRunResultDto result, CancellationToken cancellationToken)
    {
        for (var batch = 0; batch < MaxOrderBatchesPerRun; batch++)
        {
            var pending = await SendAsync<List<PendingOnlineOrderDto>>(
                http, HttpMethod.Get, $"orders/pending?take={OrdersBatchSize}", null, cancellationToken);
            if (pending.Count == 0) return;

            var acks = new List<OnlineOrderAckItemDto>();
            foreach (var order in pending)
            {
                var ack = await ImportOrderAsync(client, order, cancellationToken);
                acks.Add(ack);
                if (ack.Accepted) result.OrdersImported++;
                else result.OrdersRejected++;
            }

            await SendAsync<OnlineSyncCountResultDto>(
                http, HttpMethod.Post, "orders/ack", new OnlineOrderAckRequestDto { Results = acks }, cancellationToken);

            if (pending.Count < OrdersBatchSize) return;
        }
    }

    private async Task<OnlineOrderAckItemDto> ImportOrderAsync(OnlineSyncClient client, PendingOnlineOrderDto pending, CancellationToken cancellationToken)
    {
        var commercialUserId = client.CommercialUserId;

        // Idempotent: an order already imported (for example when the ack was lost) is acknowledged again.
        var existing = await _db.CustomerOrders.AsNoTracking()
            .Where(o => o.InsertByUserId == commercialUserId && o.OnlineOrderId == pending.OnlineOrderId)
            .Select(o => new { o.Id, o.DailySequenceNumber })
            .FirstOrDefaultAsync(cancellationToken);
        if (existing != null)
        {
            return new OnlineOrderAckItemDto
            {
                OnlineOrderId = pending.OnlineOrderId,
                Accepted = true,
                LocalOrderId = existing.Id,
                DailySequenceNumber = existing.DailySequenceNumber,
            };
        }

        var lines = (pending.Items ?? new List<PendingOnlineOrderItemDto>()).Where(i => i.Quantity > 0).ToList();
        if (lines.Count == 0)
        {
            return Reject(pending, "emptyOrder");
        }

        var syncIds = lines.Select(l => l.ItemSyncId).Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList();
        var localItems = await _db.Items.AsNoTracking()
            .Where(i => i.SyncId != null && syncIds.Contains(i.SyncId)
                && (i.InsertByUserId == commercialUserId || (i.User != null && i.User.InsertByUserId == commercialUserId)))
            .ToListAsync(cancellationToken);
        var itemBySyncId = localItems
            .OrderBy(i => i.IsDeleted)
            .GroupBy(i => i.SyncId!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var missing = lines
            .Where(l => string.IsNullOrEmpty(l.ItemSyncId) || !itemBySyncId.ContainsKey(l.ItemSyncId))
            .Select(l => l.ItemName)
            .ToList();
        if (missing.Count > 0)
        {
            return Reject(pending, "itemNotFound: " + string.Join(", ", missing));
        }

        var orderItems = new List<CustomerOrderItem>();
        foreach (var line in lines)
        {
            var item = itemBySyncId[line.ItemSyncId!];
            var notes = Truncate(line.Notes, 500);
            var same = orderItems.FirstOrDefault(x => x.ItemId == item.Id && x.SellingPrice == line.SellingPrice && x.Notes == notes);
            if (same != null)
            {
                same.Quantity += line.Quantity;
                continue;
            }

            orderItems.Add(new CustomerOrderItem
            {
                ItemId = item.Id,
                Quantity = line.Quantity,
                SellingPrice = line.SellingPrice,
                PurchasingPrice = item.PurchasingPrice,
                Notes = notes,
                InsertByUserId = commercialUserId,
            });
        }

        var subTotal = orderItems.Sum(x => x.SellingPrice * x.Quantity);
        var isDelivery = string.Equals(pending.OrderType, "Delivery", StringComparison.OrdinalIgnoreCase);
        var notesText = string.IsNullOrWhiteSpace(pending.Notes)
            ? OnlineOrderNotePrefix
            : $"{OnlineOrderNotePrefix} - {pending.Notes.Trim()}";

        var order = new CustomerOrder
        {
            OrderCode = string.IsNullOrWhiteSpace(pending.OrderCode) ? $"ON{pending.OnlineOrderId}" : pending.OrderCode,
            OnlineOrderId = pending.OnlineOrderId,
            InsertByUserId = commercialUserId,
            OrderType = isDelivery ? "Delivery" : "Takeaway",
            PaymentMethod = string.IsNullOrWhiteSpace(pending.PaymentMethod) ? "Cash" : pending.PaymentMethod,
            PaymentStatus = string.IsNullOrWhiteSpace(pending.PaymentStatus) ? "Pending" : pending.PaymentStatus,
            OrderStatus = "Pending",
            Notes = Truncate(notesText, 2000),
            DailySequenceNumber = await NextDailySequenceAsync(commercialUserId, cancellationToken),
            DeliveryStatus = isDelivery ? "Pending" : null,
            DeliveryCustomerName = Truncate(pending.DeliveryCustomerName, 200),
            DeliveryPhoneNumber = Truncate(pending.DeliveryPhoneNumber, 50),
            DeliveryAddress = Truncate(pending.DeliveryAddress, 1000),
            DeliveryFee = pending.DeliveryFee,
            OrderSubTotal = subTotal,
            OrderTotalAfterDiscount = pending.OrderTotalAfterDiscount ?? subTotal,
            CustomerOrderItem = orderItems,
        };

        _db.CustomerOrders.Add(order);
        client.OrdersImportedCount++;
        try
        {
            await _db.SaveChangesAsync(cancellationToken); // one SaveChanges = one transaction for order + lines
        }
        catch
        {
            // Do not leave the failed order tracked: a later SaveChanges in this run must not insert it.
            foreach (var line in orderItems)
            {
                _db.Entry(line).State = EntityState.Detached;
            }

            _db.Entry(order).State = EntityState.Detached;
            client.OrdersImportedCount--;
            throw;
        }

        try
        {
            await _hub.Clients.All.SendAsync("PublicOrderAdded", new
            {
                CommercialUserId = commercialUserId,
                OrderId = order.Id,
                OrderCode = order.OrderCode,
                OrderType = order.OrderType,
                OrderStatus = order.OrderStatus,
                PaymentStatus = order.PaymentStatus,
                PaymentMethod = order.PaymentMethod,
                ShouldAutoPrint = false,
                DailySequenceNumber = order.DailySequenceNumber,
                InsertDate = order.InsertDate,
                IsOnlineOrder = true,
            }, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Online sync: SignalR PublicOrderAdded failed for order {OrderId}", order.Id);
        }

        _logger.LogInformation("Online sync: imported online order {OnlineOrderId} as local order {OrderId}", pending.OnlineOrderId, order.Id);

        return new OnlineOrderAckItemDto
        {
            OnlineOrderId = pending.OnlineOrderId,
            Accepted = true,
            LocalOrderId = order.Id,
            DailySequenceNumber = order.DailySequenceNumber,
        };
    }

    private OnlineOrderAckItemDto Reject(PendingOnlineOrderDto pending, string error)
    {
        _logger.LogWarning("Online sync: rejected online order {OnlineOrderId}: {Error}", pending.OnlineOrderId, error);
        return new OnlineOrderAckItemDto
        {
            OnlineOrderId = pending.OnlineOrderId,
            Accepted = false,
            Error = Truncate(error, 500),
        };
    }

    /// <summary>Same rule as POS orders: max sequence of today's orders for the restaurant + 1.</summary>
    private async Task<int> NextDailySequenceAsync(int commercialUserId, CancellationToken cancellationToken)
    {
        var today = DateTime.Now.Date;
        var tomorrow = today.AddDays(1);
        var max = await _db.CustomerOrders.AsNoTracking()
            .Where(o => o.InsertByUserId == commercialUserId
                && o.InsertDate >= today
                && o.InsertDate < tomorrow
                && o.DailySequenceNumber.HasValue
                && !o.IsDeleted)
            .MaxAsync(o => (int?)o.DailySequenceNumber, cancellationToken);
        return (max ?? 0) + 1;
    }

    // ------------------------------------------------------------------
    // Order statuses: local -> cloud
    // ------------------------------------------------------------------

    private async Task<int> PushOrderStatusesAsync(HttpClient http, int commercialUserId, CancellationToken cancellationToken)
    {
        var since = DateTime.Now.AddHours(-Math.Max(1, _options.StatusPushWindowHours));
        var orders = await _db.CustomerOrders.AsNoTracking()
            .Where(o => o.InsertByUserId == commercialUserId && o.OnlineOrderId != null && o.InsertDate >= since)
            .Select(o => new
            {
                o.Id,
                OnlineOrderId = o.OnlineOrderId!.Value,
                o.OrderStatus,
                o.PaymentStatus,
                o.DeliveryStatus,
                o.DailySequenceNumber,
                o.IsDeleted,
                o.OnlineStatusSignature,
            })
            .ToListAsync(cancellationToken);

        var changed = orders
            .Select(o => new
            {
                o.Id,
                Update = new OnlineOrderStatusItemDto
                {
                    OnlineOrderId = o.OnlineOrderId,
                    OrderStatus = o.IsDeleted ? "Cancelled" : (string.IsNullOrWhiteSpace(o.OrderStatus) ? "Pending" : o.OrderStatus),
                    PaymentStatus = o.PaymentStatus,
                    DeliveryStatus = o.DeliveryStatus,
                    DailySequenceNumber = o.DailySequenceNumber,
                },
                o.OnlineStatusSignature,
            })
            .Select(x => new { x.Id, x.Update, Signature = StatusSignature(x.Update), Previous = x.OnlineStatusSignature })
            .Where(x => x.Signature != x.Previous)
            .ToList();

        var pushed = 0;
        foreach (var chunk in changed.Chunk(200))
        {
            await SendAsync<OnlineSyncCountResultDto>(http, HttpMethod.Post, "orders/status",
                new OnlineOrderStatusRequestDto { Updates = chunk.Select(x => x.Update).ToList() }, cancellationToken);

            // Direct update: does not touch UpdateDate or the tracked entities.
            foreach (var x in chunk)
            {
                var signature = x.Signature;
                await _db.CustomerOrders
                    .Where(o => o.Id == x.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(o => o.OnlineStatusSignature, signature), cancellationToken);
            }

            pushed += chunk.Length;
        }

        return pushed;
    }

    private static string StatusSignature(OnlineOrderStatusItemDto u) =>
        Truncate($"{u.OrderStatus}|{u.PaymentStatus}|{u.DeliveryStatus}|{u.DailySequenceNumber}", 200)!;

    // ------------------------------------------------------------------
    // Menu: local -> cloud
    // ------------------------------------------------------------------

    private async Task PushMenuIfNeededAsync(HttpClient http, OnlineSyncClient client, bool force, OnlineSyncRunResultDto result, CancellationToken cancellationToken)
    {
        var snapshot = await BuildMenuSnapshotAsync(client.CommercialUserId, cancellationToken);

        var forceDue = client.LastMenuPushAt == null
            || client.LastMenuPushAt < DateTime.Now.AddMinutes(-Math.Max(5, _options.MenuForcePushMinutes));
        if (!force && !forceDue && string.Equals(snapshot.Hash, client.LastMenuHash, StringComparison.Ordinal))
        {
            return;
        }

        // Upload images the cloud does not have yet, before the menu references them.
        var tokens = snapshot.Items.Select(i => i.Image)
            .Append(snapshot.Logo)
            .Where(i => i != null)
            .Select(i => $"{i!.Hash}.{i.Extension}")
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var missing = new List<string>();
        foreach (var chunk in tokens.Chunk(500))
        {
            var check = await SendAsync<ImageCheckResultDto>(http, HttpMethod.Post, "images/check",
                new ImageCheckRequestDto { Hashes = chunk.ToList() }, cancellationToken);
            missing.AddRange(check.Missing ?? new List<string>());
        }

        foreach (var token in missing)
        {
            if (FailedImageUploads.TryGetValue(token, out var retryAfter) && retryAfter > DateTime.Now)
            {
                continue;
            }

            var path = FindLocalImagePath(token);
            if (path == null)
            {
                continue;
            }

            try
            {
                await UploadImageAsync(http, token, path, cancellationToken);
                FailedImageUploads.TryRemove(token, out _);
                result.ImagesUploaded++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                FailedImageUploads[token] = DateTime.Now.Add(FailedImageRetryAfter);
                _logger.LogWarning(ex, "Online sync: image upload failed for {File}", Path.GetFileName(path));
                result.Errors.Add("imageUploadFailed: " + Path.GetFileName(path) + " (" + DescribeError(ex) + ")");
            }
        }

        var pushResult = await SendAsync<MenuPushResultDto>(http, HttpMethod.Post, "menu", snapshot, cancellationToken);

        // Images that keep failing are retried after a cool-down, not on every cycle.
        var unresolved = (pushResult.MissingImages ?? new List<string>())
            .Where(t => !FailedImageUploads.ContainsKey(t))
            .ToList();
        client.LastMenuHash = unresolved.Count == 0 ? snapshot.Hash : null;
        client.LastMenuPushAt = DateTime.Now;
        result.MenuPushed = true;

        _logger.LogInformation(
            "Online sync: menu pushed (items {Items}, removed {Removed}, tags {Tags}, images uploaded {Images})",
            pushResult.ItemsUpserted, pushResult.ItemsRemoved, pushResult.TagsUpserted, result.ImagesUploaded);
    }

    private async Task<MenuSnapshotDto> BuildMenuSnapshotAsync(int commercialUserId, CancellationToken cancellationToken)
    {
        var tags = await _db.Tags
            .Where(t => !t.IsDeleted
                && (t.InsertByUserId == commercialUserId || (t.User != null && t.User.InsertByUserId == commercialUserId)))
            .ToListAsync(cancellationToken);
        var items = await _db.Items
            .Where(i => !i.IsDeleted
                && (i.InsertByUserId == commercialUserId || (i.User != null && i.User.InsertByUserId == commercialUserId)))
            .ToListAsync(cancellationToken);

        // Stable ids: give every live row a unique GUID once (also repairs duplicates from copied data).
        var assigned = EnsureSyncIds(tags, t => t.SyncId, (t, v) => t.SyncId = v)
                       | EnsureSyncIds(items, i => i.SyncId, (i, v) => i.SyncId = v);
        if (assigned)
        {
            await _db.SaveChangesAsync(cancellationToken);
        }

        var tagById = tags.ToDictionary(t => t.Id);
        var owner = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == commercialUserId, cancellationToken);

        var snapshot = new MenuSnapshotDto
        {
            RestaurantName = owner?.RestaurantName ?? owner?.Name,
            Logo = await GetImageRefAsync(owner?.Logo, cancellationToken),
            Tags = tags
                .OrderBy(t => t.SyncId, StringComparer.Ordinal)
                .Select(t => new MenuTagDto
                {
                    SyncId = t.SyncId!,
                    Name = (t.Name ?? "").Trim(),
                    ParentSyncId = t.ParentTagId.HasValue && tagById.TryGetValue(t.ParentTagId.Value, out var parent)
                        ? parent.SyncId
                        : null,
                    IsForAll = t.IsForAll,
                })
                .Where(t => t.Name.Length > 0)
                .ToList(),
        };

        foreach (var item in items.OrderBy(i => i.SyncId, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(item.Name)) continue;
            snapshot.Items.Add(new MenuItemDto
            {
                SyncId = item.SyncId!,
                Name = item.Name.Trim(),
                Description = item.Description,
                Code = item.Code,
                Tags = item.Tags,
                SellingPrice = item.SellingPrice,
                DiscountPrice = item.DisCountPrice,
                IsAvailable = item.IsAvailable,
                Image = await GetImageRefAsync(item.Image, cancellationToken),
            });
        }

        snapshot.Hash = OnlineSyncCrypto.Sha256Hex(JsonSerializer.SerializeToUtf8Bytes(snapshot, JsonOptions));
        return snapshot;
    }

    private static bool EnsureSyncIds<T>(List<T> rows, Func<T, string?> get, Action<T, string> set)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var changed = false;
        foreach (var row in rows)
        {
            var current = get(row);
            if (string.IsNullOrWhiteSpace(current) || !Guid.TryParse(current, out _) || !seen.Add(current))
            {
                var fresh = Guid.NewGuid().ToString();
                set(row, fresh);
                seen.Add(fresh);
                changed = true;
            }
        }

        return changed;
    }

    private async Task<MenuImageRefDto?> GetImageRefAsync(string? storedImage, CancellationToken cancellationToken)
    {
        var path = LocalImagePath(storedImage);
        if (path == null) return null;

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0 || info.Length > _options.MaxImageBytes)
            {
                return null;
            }

            if (ImageHashCache.TryGetValue(path, out var cached)
                && cached.Length == info.Length
                && cached.Modified == info.LastWriteTimeUtc)
            {
                return new MenuImageRefDto { Hash = cached.Hash, Extension = cached.Extension };
            }

            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920, useAsync: true);
            var head = new byte[16];
            var read = await stream.ReadAsync(head.AsMemory(0, head.Length), cancellationToken);
            var ext = OnlineSyncCrypto.DetectImageExtension(head.AsSpan(0, read));
            if (ext == null)
            {
                return null;
            }

            stream.Position = 0;
            var hash = await OnlineSyncCrypto.Sha256HexAsync(stream, cancellationToken);
            ImageHashCache[path] = (info.Length, info.LastWriteTimeUtc, hash, ext);
            return new MenuImageRefDto { Hash = hash, Extension = ext };
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Online sync: cannot read image {File}", Path.GetFileName(path));
            return null;
        }
    }

    /// <summary>Item.Image holds a file name in wwwroot/Images (sometimes a full URL); only the file name is used.</summary>
    private static string? LocalImagePath(string? storedImage)
    {
        if (string.IsNullOrWhiteSpace(storedImage)) return null;

        var value = storedImage.Trim();
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            value = uri.AbsolutePath;
        }

        var fileName = Path.GetFileName(value.Replace('\\', '/').Split('/').Last());
        if (string.IsNullOrWhiteSpace(fileName) || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return null;
        }

        return Path.Combine(OnlineSyncCrypto.ImagesDirectory(), fileName);
    }

    private static string? FindLocalImagePath(string token)
    {
        foreach (var (path, entry) in ImageHashCache)
        {
            if ($"{entry.Hash}.{entry.Extension}" == token && File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    private async Task UploadImageAsync(HttpClient http, string token, string path, CancellationToken cancellationToken)
    {
        var dot = token.IndexOf('.');
        var hash = token[..dot];
        var ext = token[(dot + 1)..];

        var bytes = await File.ReadAllBytesAsync(path, cancellationToken);
        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(ext switch
        {
            "png" => "image/png",
            "gif" => "image/gif",
            "webp" => "image/webp",
            _ => "image/jpeg",
        });
        content.Add(file, "file", $"{hash}.{ext}");

        await SendAsync<object>(http, HttpMethod.Post, $"images/{hash}/{ext}", content, cancellationToken);
    }

    // ------------------------------------------------------------------
    // HTTP
    // ------------------------------------------------------------------

    private HttpClient CreateHttpClient(OnlineSyncClient client)
    {
        var http = _httpClientFactory.CreateClient(HttpClientName);
        http.BaseAddress = new Uri(client.CloudBaseUrl.TrimEnd('/') + "/OnlineSync/");
        http.Timeout = TimeSpan.FromSeconds(Math.Max(10, _options.HttpTimeoutSeconds) * 2);
        http.DefaultRequestHeaders.Add(OnlineSyncHeaders.SyncKey, client.SyncKey);
        http.DefaultRequestHeaders.Add(OnlineSyncHeaders.ClientMachine, Environment.MachineName);
        http.DefaultRequestHeaders.Add(OnlineSyncHeaders.ClientVersion,
            typeof(OnlineSyncClientService).Assembly.GetName().Version?.ToString() ?? "");
        return http;
    }

    private static async Task<T> SendAsync<T>(HttpClient http, HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is HttpContent httpContent)
        {
            request.Content = httpContent;
        }
        else if (body != null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: JsonOptions);
        }

        using var response = await http.SendAsync(request, cancellationToken);
        GlobalResponse<T>? payload = null;
        try
        {
            payload = await response.Content.ReadFromJsonAsync<GlobalResponse<T>>(JsonOptions, cancellationToken);
        }
        catch (Exception) when (!response.IsSuccessStatusCode)
        {
            // Non-JSON error page (proxy, 404, 413...): reported by status code below.
        }
        catch (JsonException)
        {
            throw new OnlineSyncRemoteException($"invalidServerResponse ({(int)response.StatusCode})");
        }

        if (!response.IsSuccessStatusCode || payload == null || payload.ErrorStatus == true)
        {
            var message = payload?.Message;
            if (string.IsNullOrWhiteSpace(message))
            {
                message = response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => OnlineSyncErrors.InvalidKey,
                    HttpStatusCode.RequestEntityTooLarge => "requestTooLarge (413)",
                    _ => $"HTTP {(int)response.StatusCode}",
                };
            }

            throw new OnlineSyncRemoteException(message);
        }

        return payload.Data!;
    }

    private static string DescribeError(Exception ex) => ex switch
    {
        OnlineSyncRemoteException remote => remote.Message,
        TaskCanceledException => "onlineSyncTimeout",
        HttpRequestException http => "onlineSyncNetworkError: " + http.Message,
        _ => ex.Message,
    };

    public static string? NormalizeBaseUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim().TrimEnd('/');
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) return null;
        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) return null;
        return trimmed.Length > 300 ? null : trimmed;
    }

    private static string? Truncate(string? value, int max) =>
        value == null ? null : value.Length <= max ? value : value[..max];
}

public class OnlineSyncRemoteException : Exception
{
    public OnlineSyncRemoteException(string message) : base(message)
    {
    }
}
