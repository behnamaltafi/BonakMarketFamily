using Microsoft.AspNetCore.Mvc;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.StorefrontApi.Controllers;

[Route("api/storefront/v1/homepage")]
[StorefrontPermission(StorefrontPermissions.Catalog)]
public sealed class HomepageController(HomepageFacade homepage) : StorefrontController
{
    /// <summary>Returns ordered nonempty app homepage sections and current visible catalog items.</summary>
    [HttpGet, PublicCatalog]
    [ProducesResponseType(typeof(HomepageDto), 200)]
    public async Task<ActionResult<HomepageDto>> Get(CancellationToken ct)
        => Ok(await homepage.GetAsync(ct));
}
