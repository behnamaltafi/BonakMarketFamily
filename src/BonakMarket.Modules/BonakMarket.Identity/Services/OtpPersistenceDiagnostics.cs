using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BonakMarket.Core.Data;
using BonakMarket.Data;

namespace BonakMarket.Identity.Services;

/// <summary>Distinguishes expected OTP write conflicts from unexpected persistence errors.</summary>
internal static class OtpPersistenceDiagnostics
{
    internal static void LogUnexpectedFailure(SmartDbContext db, ILogger logger, DbUpdateException error, string operation)
    {
        if (error is DbUpdateConcurrencyException || db.DataProvider.IsUniquenessViolationException(error))
            return;

        // Never log exception messages, SQL, entity values, phone numbers, OTPs or credentials.
        logger.LogWarning("OTP persistence failed during {Operation}: {ErrorType}", operation, error.GetType().Name);
    }
}
