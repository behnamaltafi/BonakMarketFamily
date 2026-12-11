using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BonakMarket.Identity.Models;
using BonakMarket.Identity.Services;

namespace BonakMarket.Identity.Controllers;

/// <summary>Current customer profile and saved addresses; never accepts a customer ID.</summary>
[ApiController]
[ApiExplorerSettings(GroupName = "identity")]
[Route("api/identity/v1/me")]
[IgnoreAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProfileApiController : CustomerAccountApiController
{
    private readonly CustomerProfileService _profile;

    public ProfileApiController(CustomerProfileService profile)
    {
        _profile = profile;
    }

    /// <summary>Returns the current customer's profile without accepting a customer identifier.</summary>
    [HttpGet("profile"), AllowAnonymous]
    [ProducesResponseType(typeof(CustomerProfileDto), 200)]
    public async Task<IActionResult> GetProfile(CancellationToken ct)
    {
        var (customer, error) = await RequireAccountAsync();
        if (error is not null) return error;
        return Ok(await _profile.ReadProfileAsync(customer, ct));
    }

    /// <summary>Updates the native profile and returns the current representation.</summary>
    [HttpPut("profile"), AllowAnonymous, IgnoreAntiforgeryToken]
    [ProducesResponseType(typeof(CustomerProfileDto), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 422)]
    public async Task<IActionResult> UpdateProfile([FromBody] ProfileUpdateRequest request, CancellationToken ct)
    {
        var (customer, error) = await RequireAccountAsync();
        if (error is not null) return error;
        var result = await _profile.CompleteProfileAsync(customer, request.FirstName, request.LastName, request.Email, request.NationalCode, request.GuildId, ct);
        if (!result.Succeeded)
        {
            var problem = new ValidationProblemDetails(result.Errors.GroupBy(x => x.Code ?? "profile")
                .ToDictionary(x => x.Key, x => x.Select(y => y.Description).ToArray()))
                { Status = 422, Title = "validation_failed" };
            return new ObjectResult(problem) { StatusCode = 422, ContentTypes = { "application/problem+json" } };
        }
        return Ok(await _profile.ReadProfileAsync(customer, ct));
    }

}
