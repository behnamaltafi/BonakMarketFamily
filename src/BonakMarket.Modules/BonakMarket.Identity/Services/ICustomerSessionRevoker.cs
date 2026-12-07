#nullable enable

using System.Threading;
using System.Threading.Tasks;

namespace BonakMarket.Identity.Services;

/// <summary>Revokes a session by its current refresh credential without rotating it.</summary>
public interface ICustomerSessionRevoker
{
    /// <summary>Revokes the session if the supplied credential is current and valid.</summary>
    Task<bool> RevokeRefreshAsync(string? refreshToken, CancellationToken ct);
}
