using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using RestaurantPOS.Db;
using RestaurantPOS.Models.OnlineSync;
using RestaurantPOS.Models.Response;
using RestaurantPOS.Services.OnlineSync;
using System.Security.Claims;

namespace RestaurantPOS.Authorization;

/// <summary>
/// Cloud server: rejects menu edits (items, sections, item images) for a restaurant whose menu is
/// owned by its local install. Otherwise the next sync from the restaurant would overwrite them.
/// Has no effect on local installs (OnlineSync:ServerEnabled = false).
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public class BlockWhenMenuManagedLocallyAttribute : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var services = context.HttpContext.RequestServices;
        var server = services.GetRequiredService<IOnlineSyncServerService>();

        if (server.ServerEnabled
            && int.TryParse(context.HttpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId))
        {
            var db = services.GetRequiredService<DbConfig>();
            var user = await db.Users.AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new { u.Role, u.InsertByUserId })
                .FirstOrDefaultAsync();

            if (user != null && user.Role != "Admin")
            {
                var commercialUserId = user.Role == "Commercial" ? userId : user.InsertByUserId;
                if (await server.IsMenuManagedLocallyAsync(commercialUserId))
                {
                    context.Result = new BadRequestObjectResult(new GlobalResponse<object>
                    {
                        Data = null,
                        ErrorStatus = true,
                        Message = "المنيو يُدار من النظام المحلي للمطعم. عدّل الأصناف والأقسام من نظام المطعم وستُحدَّث هنا تلقائياً.",
                    });
                    return;
                }
            }
        }

        await next();
    }
}
