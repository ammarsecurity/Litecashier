using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RestaurantPOS.Authorization;
using RestaurantPOS.Db;
using RestaurantPOS.Models.OnlineSync;
using RestaurantPOS.Models.Response;
using RestaurantPOS.Services.OnlineSync;
using System.Security.Claims;

namespace RestaurantPOS.Controllers;

/// <summary>
/// Online menu sync.
/// - Sync-key endpoints (cloud server side): called by a restaurant's local install with the X-Sync-Key header.
/// - "link/*" (cloud screen, JWT): create the sync key and watch the local install's connection.
/// - "client/*" (local screen, JWT): connect this local install to the cloud.
/// </summary>
[ApiController]
[Route("[controller]")]
[EnableCors("CorsPolicy")]
public class OnlineSyncController : ControllerBase
{
    private const long MaxMenuBodyBytes = 20L * 1024 * 1024;
    private const long MaxImageBodyBytes = 12L * 1024 * 1024;

    private readonly IOnlineSyncServerService _server;
    private readonly IOnlineSyncClientService _client;
    private readonly DbConfig _db;

    public OnlineSyncController(IOnlineSyncServerService server, IOnlineSyncClientService client, DbConfig db)
    {
        _server = server;
        _client = client;
        _db = db;
    }

    // =====================================================================
    // Sync-key endpoints (cloud side)
    // =====================================================================

    [AllowAnonymous]
    [HttpPost("handshake")]
    public async Task<ActionResult<GlobalResponse<OnlineSyncHandshakeDto>>> Handshake(CancellationToken cancellationToken)
    {
        var (link, error) = await AuthenticateAsync<OnlineSyncHandshakeDto>(cancellationToken);
        if (link == null) return error!;

        var data = await _server.HandshakeAsync(link, cancellationToken);
        return Ok(Success(data));
    }

    [AllowAnonymous]
    [HttpPost("images/check")]
    public async Task<ActionResult<GlobalResponse<ImageCheckResultDto>>> CheckImages(
        [FromBody] ImageCheckRequestDto request,
        CancellationToken cancellationToken)
    {
        var (link, error) = await AuthenticateAsync<ImageCheckResultDto>(cancellationToken);
        if (link == null) return error!;

        return Ok(Success(_server.CheckImages(request ?? new ImageCheckRequestDto())));
    }

    [AllowAnonymous]
    [HttpPost("images/{hash}/{ext}")]
    [RequestSizeLimit(MaxImageBodyBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxImageBodyBytes)]
    public async Task<ActionResult<GlobalResponse<object>>> UploadImage(
        string hash,
        string ext,
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        var (link, error) = await AuthenticateAsync<object>(cancellationToken);
        if (link == null) return error!;

        if (file == null || file.Length == 0)
        {
            return BadRequest(Failure<object>(OnlineSyncErrors.InvalidImage));
        }

        await using var stream = file.OpenReadStream();
        var saveError = await _server.SaveImageAsync(hash?.ToLowerInvariant() ?? "", ext, stream, file.Length, cancellationToken);
        if (saveError != null)
        {
            return BadRequest(Failure<object>(saveError));
        }

        return Ok(Success<object>(new { saved = true }));
    }

    [AllowAnonymous]
    [HttpPost("menu")]
    [RequestSizeLimit(MaxMenuBodyBytes)]
    public async Task<ActionResult<GlobalResponse<MenuPushResultDto>>> PushMenu(
        [FromBody] MenuSnapshotDto snapshot,
        CancellationToken cancellationToken)
    {
        var (link, error) = await AuthenticateAsync<MenuPushResultDto>(cancellationToken);
        if (link == null) return error!;

        if (snapshot == null)
        {
            return BadRequest(Failure<MenuPushResultDto>("invalidMenu"));
        }

        var result = await _server.ApplyMenuAsync(link, snapshot, cancellationToken);
        return Ok(Success(result));
    }

    [AllowAnonymous]
    [HttpGet("orders/pending")]
    public async Task<ActionResult<GlobalResponse<List<PendingOnlineOrderDto>>>> PendingOrders(
        int take = 20,
        CancellationToken cancellationToken = default)
    {
        var (link, error) = await AuthenticateAsync<List<PendingOnlineOrderDto>>(cancellationToken);
        if (link == null) return error!;

        var orders = await _server.GetPendingOrdersAsync(link, take, cancellationToken);
        return Ok(Success(orders));
    }

    [AllowAnonymous]
    [HttpPost("orders/ack")]
    public async Task<ActionResult<GlobalResponse<OnlineSyncCountResultDto>>> AckOrders(
        [FromBody] OnlineOrderAckRequestDto request,
        CancellationToken cancellationToken)
    {
        var (link, error) = await AuthenticateAsync<OnlineSyncCountResultDto>(cancellationToken);
        if (link == null) return error!;

        var applied = await _server.AckOrdersAsync(link, request ?? new OnlineOrderAckRequestDto(), cancellationToken);
        return Ok(Success(new OnlineSyncCountResultDto { Applied = applied }));
    }

    [AllowAnonymous]
    [HttpPost("orders/status")]
    public async Task<ActionResult<GlobalResponse<OnlineSyncCountResultDto>>> OrderStatuses(
        [FromBody] OnlineOrderStatusRequestDto request,
        CancellationToken cancellationToken)
    {
        var (link, error) = await AuthenticateAsync<OnlineSyncCountResultDto>(cancellationToken);
        if (link == null) return error!;

        var applied = await _server.ApplyOrderStatusesAsync(link, request ?? new OnlineOrderStatusRequestDto(), cancellationToken);
        return Ok(Success(new OnlineSyncCountResultDto { Applied = applied }));
    }

    // =====================================================================
    // Cloud screen (JWT): the restaurant's link to its local install
    // =====================================================================

    [Authorize]
    [AuthorizeSection("onlineSync", Roles = "Commercial")]
    [HttpGet("link")]
    public async Task<ActionResult<GlobalResponse<OnlineSyncLinkStatusDto>>> GetLink(CancellationToken cancellationToken)
    {
        var commercialUserId = await GetCommercialUserIdAsync(cancellationToken);
        return Ok(Success(await _server.GetLinkStatusAsync(commercialUserId, cancellationToken)));
    }

    [Authorize]
    [AuthorizeSection("onlineSync", Roles = "Commercial")]
    [HttpPost("link/generate-key")]
    public async Task<ActionResult<GlobalResponse<OnlineSyncGeneratedKeyDto>>> GenerateKey(CancellationToken cancellationToken)
    {
        if (!_server.ServerEnabled)
        {
            return BadRequest(Failure<OnlineSyncGeneratedKeyDto>(OnlineSyncErrors.ServerModeDisabled));
        }

        var commercialUserId = await GetCommercialUserIdAsync(cancellationToken);
        var result = await _server.GenerateKeyAsync(commercialUserId, cancellationToken);
        await LogAuditAsync("GenerateOnlineSyncKey", commercialUserId, "تم إنشاء مفتاح ربط جديد للنظام المحلي");
        return Ok(Success(result));
    }

    [Authorize]
    [AuthorizeSection("onlineSync", Roles = "Commercial")]
    [HttpPut("link")]
    public async Task<ActionResult<GlobalResponse<OnlineSyncLinkStatusDto>>> UpdateLink(
        [FromBody] UpdateOnlineSyncLinkRequest request,
        CancellationToken cancellationToken)
    {
        if (!_server.ServerEnabled)
        {
            return BadRequest(Failure<OnlineSyncLinkStatusDto>(OnlineSyncErrors.ServerModeDisabled));
        }

        var commercialUserId = await GetCommercialUserIdAsync(cancellationToken);
        var result = await _server.UpdateLinkAsync(commercialUserId, request?.IsEnabled ?? false, cancellationToken);
        await LogAuditAsync("UpdateOnlineSyncLink", commercialUserId,
            result.IsEnabled ? "تم تفعيل ربط المنيو بالنظام المحلي" : "تم إيقاف ربط المنيو بالنظام المحلي");
        return Ok(Success(result));
    }

    // =====================================================================
    // Local screen (JWT): this install's connection to the cloud
    // =====================================================================

    [Authorize]
    [AuthorizeSection("onlineSync", Roles = "Commercial")]
    [HttpGet("client")]
    public async Task<ActionResult<GlobalResponse<OnlineSyncClientStatusDto>>> GetClient(CancellationToken cancellationToken)
    {
        var commercialUserId = await GetCommercialUserIdAsync(cancellationToken);
        return Ok(Success(await _client.GetStatusAsync(commercialUserId, cancellationToken)));
    }

    [Authorize]
    [AuthorizeSection("onlineSync", Roles = "Commercial")]
    [HttpPut("client")]
    public async Task<ActionResult<GlobalResponse<OnlineSyncClientStatusDto>>> UpdateClient(
        [FromBody] UpdateOnlineSyncClientRequest request,
        CancellationToken cancellationToken)
    {
        var commercialUserId = await GetCommercialUserIdAsync(cancellationToken);
        var error = await _client.UpdateSettingsAsync(commercialUserId, request ?? new UpdateOnlineSyncClientRequest(), cancellationToken);
        if (error != null)
        {
            return BadRequest(Failure<OnlineSyncClientStatusDto>(error));
        }

        await LogAuditAsync("UpdateOnlineSyncClient", commercialUserId, "تم تعديل إعدادات ربط المنيو الأونلاين");
        return Ok(Success(await _client.GetStatusAsync(commercialUserId, cancellationToken), "updated"));
    }

    [Authorize]
    [AuthorizeSection("onlineSync", Roles = "Commercial")]
    [HttpPost("client/sync-now")]
    public async Task<ActionResult<GlobalResponse<OnlineSyncRunResultDto>>> SyncNow(CancellationToken cancellationToken)
    {
        var commercialUserId = await GetCommercialUserIdAsync(cancellationToken);
        var result = await _client.RunAsync(commercialUserId, forceMenu: true, checkMenu: true, cancellationToken);
        return Ok(new GlobalResponse<OnlineSyncRunResultDto>
        {
            Data = result,
            ErrorStatus = !result.Success,
            Message = result.Success ? "synced" : string.Join(" | ", result.Errors.Distinct()),
        });
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private async Task<(OnlineSyncLink? Link, ActionResult? Error)> AuthenticateAsync<T>(CancellationToken cancellationToken)
    {
        var key = Request.Headers[OnlineSyncHeaders.SyncKey].FirstOrDefault();
        var machine = Request.Headers[OnlineSyncHeaders.ClientMachine].FirstOrDefault();
        var version = Request.Headers[OnlineSyncHeaders.ClientVersion].FirstOrDefault();

        var auth = await _server.AuthenticateAsync(key, machine, version, cancellationToken);
        if (auth.Link != null)
        {
            return (auth.Link, null);
        }

        var body = Failure<T>(auth.Error ?? OnlineSyncErrors.InvalidKey);
        ActionResult result = auth.Error switch
        {
            OnlineSyncErrors.ServerModeDisabled => NotFound(body),
            OnlineSyncErrors.LinkDisabled => StatusCode(StatusCodes.Status403Forbidden, body),
            _ => Unauthorized(body),
        };
        return (null, result);
    }

    private async Task<int> GetCommercialUserIdAsync(CancellationToken cancellationToken)
    {
        var userId = int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value!);
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId, cancellationToken);
        if (user != null && user.Role == "Commercial")
        {
            return userId;
        }

        return user?.InsertByUserId ?? userId;
    }

    private async Task LogAuditAsync(string action, int commercialUserId, string description)
    {
        var userId = int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value!);
        await _db.LogAuditAsync(action, "OnlineSync", commercialUserId, null, userId, commercialUserId, description: description);
    }

    private static GlobalResponse<T> Success<T>(T data, string message = "OK") =>
        new() { Data = data, ErrorStatus = false, Message = message };

    private static GlobalResponse<T> Failure<T>(string message) =>
        new() { Data = default, ErrorStatus = true, Message = message };
}
