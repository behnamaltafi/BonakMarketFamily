using System;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Services;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.ERP;

[TestFixture]
public sealed class ErpCustomerRetryPolicyTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);

    [Test]
    public void Only_pending_creation_and_manual_review_require_reconciliation()
    {
        foreach (var status in Enum.GetValues<ErpCustomerSyncStatus>())
        {
            var expected = status is ErpCustomerSyncStatus.PendingCreation or ErpCustomerSyncStatus.RequiresReview;
            Assert.That(ErpCustomerRetryPolicy.RequiresReconciliation(status), Is.EqualTo(expected), status.ToString());
        }
    }

    [TestCase(1, 1)]
    [TestCase(2, 2)]
    [TestCase(3, 4)]
    [TestCase(4, 8)]
    [TestCase(5, 16)]
    public void Transient_read_failure_uses_bounded_exponential_backoff(int attempt, int minutes)
    {
        Assert.That(ErpCustomerRetryPolicy.NextAttemptUtc(attempt, "timeout", Now), Is.EqualTo(Now.AddMinutes(minutes)));
    }

    [TestCase("timeout")]
    [TestCase("transport_error")]
    [TestCase("http_408")]
    [TestCase("http_429")]
    [TestCase("http_500")]
    [TestCase("http_502")]
    [TestCase("http_503")]
    [TestCase("http_504")]
    public void Only_known_transient_codes_are_retriable(string code)
    {
        Assert.That(ErpCustomerRetryPolicy.IsTransient(code), Is.True);
        Assert.That(ErpCustomerRetryPolicy.NextAttemptUtc(6, code, Now), Is.Null);
    }

    [TestCase("http_401")]
    [TestCase("http_403")]
    [TestCase("http_404")]
    [TestCase("invalid_json")]
    [TestCase("customer_filter_mismatch")]
    [TestCase("erp_customer_identity_conflict")]
    [TestCase("customer_write_outcome_unknown")]
    [TestCase("operation_connection_mismatch")]
    [TestCase("cancelled")]
    public void Permanent_or_uncertain_write_errors_never_schedule_retry(string code)
    {
        Assert.That(ErpCustomerRetryPolicy.NextAttemptUtc(1, code, Now), Is.Null);
    }

    [Test]
    public void Error_message_and_payload_are_not_used_as_log_codes()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ErpCustomerRetryPolicy.SafeCode(new InvalidOperationException("sensitive customer data")), Is.EqualTo("customer_lookup_failed"));
            Assert.That(ErpCustomerRetryPolicy.SafeCode(new ErpIntegrationException("unexpected raw message")), Is.EqualTo("customer_lookup_failed"));
            Assert.That(ErpCustomerRetryPolicy.SafeCode(new OperationCanceledException()), Is.EqualTo("cancelled"));
            Assert.That(ErpCustomerRetryPolicy.SafeCode(new ErpIntegrationException("http_503")), Is.EqualTo("http_503"));
        });
    }
}
