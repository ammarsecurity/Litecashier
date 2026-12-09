using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RestaurantPOS.Configuration;
using RestaurantPOS.Db;

namespace RestaurantPOS.Services.OnlineSync;

/// <summary>
/// Local install: runs the online sync cycle every few seconds for each enabled restaurant.
/// Cloud server: cancels online orders that the local install did not receive in time.
/// </summary>
public class OnlineSyncClientBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly OnlineSyncOptions _options;
    private readonly ILogger<OnlineSyncClientBackgroundService> _logger;
    private readonly Dictionary<int, DateTime> _lastMenuCheck = new();
    private DateTime _lastExpirySweep = DateTime.MinValue;

    public OnlineSyncClientBackgroundService(
        IServiceScopeFactory scopeFactory,
        IOptions<OnlineSyncOptions> options,
        ILogger<OnlineSyncClientBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.ClientEnabled && !_options.ServerEnabled)
        {
            return;
        }

        try
        {
            // Let startup (schema checks, migrations) finish first.
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Clamp(_options.ClientPollSeconds, 5, 300));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Online sync background cycle failed");
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task RunOnceAsync(CancellationToken stoppingToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DbConfig>();

        if (_options.ServerEnabled && DateTime.Now - _lastExpirySweep >= TimeSpan.FromMinutes(1))
        {
            _lastExpirySweep = DateTime.Now;
            var server = scope.ServiceProvider.GetRequiredService<IOnlineSyncServerService>();
            await server.ExpireStaleOrdersAsync(null, stoppingToken);
        }

        if (!_options.ClientEnabled)
        {
            return;
        }

        var commercialUserIds = await db.OnlineSyncClients.AsNoTracking()
            .Where(x => x.IsEnabled && !x.IsDeleted && x.CloudBaseUrl != "" && x.SyncKey != "")
            .Select(x => x.CommercialUserId)
            .ToListAsync(stoppingToken);

        var menuInterval = TimeSpan.FromSeconds(Math.Max(10, _options.MenuCheckSeconds));
        foreach (var commercialUserId in commercialUserIds)
        {
            var now = DateTime.Now;
            var checkMenu = !_lastMenuCheck.TryGetValue(commercialUserId, out var last) || now - last >= menuInterval;
            if (checkMenu)
            {
                _lastMenuCheck[commercialUserId] = now;
            }

            // A fresh scope per restaurant keeps each DbContext small and isolated.
            using var runScope = _scopeFactory.CreateScope();
            var client = runScope.ServiceProvider.GetRequiredService<IOnlineSyncClientService>();
            await client.RunAsync(commercialUserId, forceMenu: false, checkMenu: checkMenu, stoppingToken);
        }
    }
}
