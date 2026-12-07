using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Core.Common.Services;
using BonakMarket.StorefrontApi.Services;
using BonakMarket.Core.Identity;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Queries;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Controllers;

[Route("api/storefront/v1/reward-points")]
[StorefrontPermission(StorefrontPermissions.RewardPoints)]
public sealed class RewardPointsController(SmartDbContext db, StorefrontRequestContext request, RewardPointsSettings settings, ICurrencyService currencies) : StorefrontController
{
    [HttpGet]
    public async Task<ActionResult<RewardPointsDto>> Get([FromQuery] RewardPointSearchRequest page, CancellationToken ct)
    {
        if (!settings.Enabled) return Error(403, "reward_points_disabled");
        var query = db.RewardPointsHistory.AsNoTracking().Where(x => x.CustomerId == request.Customer.Id)
            .OrderByDescending(x => x.CreatedOnUtc).ThenByDescending(x => x.Id);
        var balance = await query.Select(x => (int?)x.PointsBalance).FirstOrDefaultAsync(ct) ?? 0;
        var history = await CommerceListQueries.FilterRewardPoints(query, page).OrderByDescending(x => x.CreatedOnUtc).ThenByDescending(x => x.Id)
            .Select(x => new { x.Id, x.Points, x.PointsBalance, x.UsedAmount, x.Message, x.CreatedOnUtc,
                x.UsedWithOrderId }).PageAsync(page, ct);
        var orderIds = history.Items.Where(x => x.UsedWithOrderId.HasValue)
            .Select(x => x.UsedWithOrderId.Value).Distinct().ToArray();
        var snapshots = await db.Orders.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.CustomerId == request.Customer.Id && orderIds.Contains(x.Id))
            .Select(x => new { x.Id, x.CustomerCurrencyCode, x.CurrencyRate }).ToDictionaryAsync(x => x.Id, ct);
        var items = history.Items.Select(x =>
        {
            decimal? amount;
            string code;
            if (x.UsedWithOrderId.HasValue)
            {
                var order = snapshots.GetValueOrDefault(x.UsedWithOrderId.Value);
                amount = OrderCurrencyDisplay.Create(order?.CustomerCurrencyCode, order?.CurrencyRate ?? 0m).Amount(x.UsedAmount);
                code = amount.HasValue ? order.CustomerCurrencyCode : null;
            }
            else
            {
                amount = StorefrontCurrencyDisplay.Amount(currencies, x.UsedAmount);
                code = StorefrontCurrencyDisplay.Code(currencies);
            }
            return new RewardPointDto(x.Id, x.Points, x.PointsBalance, amount, x.Message, x.CreatedOnUtc) { CurrencyCode = code };
        }).ToArray();
        return Ok(new RewardPointsDto(balance, new PageDto<RewardPointDto>(items,
            history.Page, history.PageSize, history.TotalCount, history.TotalPages)));
    }
}
