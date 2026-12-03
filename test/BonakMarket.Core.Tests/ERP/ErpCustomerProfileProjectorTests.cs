using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Services;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.ERP;

[TestFixture]
public sealed class ErpCustomerProfileProjectorTests
{
    [Test]
    public async Task Profile_preview_preserves_local_values_and_excludes_sensitive_fields()
    {
        var local = new ErpLocalCustomerIdentity(1, ErpCustomerTestData.Mobile, ErpCustomerTestData.NationalCode,
            null, "Local last name", true, "sms-test@accounts.invalid", "Local company", null);
        var source = new ErpCustomer
        {
            ExternalId = "125", FirstName = "ERP first name", LastName = "ERP last name",
            Email = "test@example.test", StoreName = "Local company", Mobile = local.Mobile,
            NationalCode = local.NationalCode, DebtCredit = 123456m, DocumentCredit = 654321m,
            CityName = "Test city", Address = "Test address", PostalCode = "0000000000"
        };
        var mapping = new ErpCustomerMapping { CompanyCode = "test", SourceCode = "source" };

        // No guild query is necessary when neither side has a guild/activity.
        var preview = await ErpCustomerProfileProjector.ProjectAsync(null, mapping, local, source, CancellationToken.None);
        var fields = preview.Fields.ToDictionary(x => x.Field);
        var json = JsonSerializer.Serialize(preview);

        Assert.Multiple(() =>
        {
            Assert.That(fields["FirstName"].Status, Is.EqualTo(ErpProfileFieldStatus.Suggested));
            Assert.That(fields["LastName"].Status, Is.EqualTo(ErpProfileFieldStatus.Conflict));
            Assert.That(fields["LastName"].CurrentValue, Is.EqualTo("Local last name"));
            Assert.That(fields["Email"].Status, Is.EqualTo(ErpProfileFieldStatus.Suggested));
            Assert.That(fields["Email"].CurrentValue, Is.Null);
            Assert.That(fields["Company"].Status, Is.EqualTo(ErpProfileFieldStatus.Unchanged));
            Assert.That(fields["Guild"].Status, Is.EqualTo(ErpProfileFieldStatus.NoSourceValue));
            Assert.That(fields["Address"].Status, Is.EqualTo(ErpProfileFieldStatus.RequiresReview));
            Assert.That(fields["City"].Status, Is.EqualTo(ErpProfileFieldStatus.RequiresReview));
            Assert.That(fields["PostalCode"].Status, Is.EqualTo(ErpProfileFieldStatus.RequiresReview));
            Assert.That(fields["Mobile"].ErpValue, Is.Null);
            Assert.That(fields["NationalCode"].CurrentValue, Is.Null);
            Assert.That(json, Does.Not.Contain(local.Mobile).And.Not.Contain(local.NationalCode));
            Assert.That(json, Does.Not.Contain("DebtCredit").And.Not.Contain("DocumentCredit"));
            Assert.That(preview.SuggestedGuildId, Is.Null);
            Assert.That(preview.MappingRevision, Is.EqualTo(mapping.Revision));
        });
    }

    [TestCase(null, ErpProfileFieldStatus.NoSourceValue)]
    [TestCase("   ", ErpProfileFieldStatus.NoSourceValue)]
    [TestCase("Test\nName", ErpProfileFieldStatus.Invalid)]
    [TestCase(" Existing ", ErpProfileFieldStatus.Unchanged)]
    [TestCase("Different", ErpProfileFieldStatus.Conflict)]
    public async Task Name_preview_classifies_without_overwriting(string source, ErpProfileFieldStatus expected)
    {
        var local = new ErpLocalCustomerIdentity(1, "test", "test", "Existing", null, false, null, null, null);
        var preview = await ErpCustomerProfileProjector.ProjectAsync(null, new ErpCustomerMapping(), local,
            new ErpCustomer { ExternalId = "1", FirstName = source }, CancellationToken.None);
        var field = preview.Fields.Single(x => x.Field == "FirstName");
        Assert.That(field.Status, Is.EqualTo(expected));
        Assert.That(field.CurrentValue, Is.EqualTo("Existing"));
    }

    [Test]
    public async Task Invalid_source_values_are_not_returned_as_suggestions()
    {
        var local = new ErpLocalCustomerIdentity(1, "test", "test", null, null, false, null, null, null);
        var preview = await ErpCustomerProfileProjector.ProjectAsync(null, new ErpCustomerMapping(), local,
            new ErpCustomer { ExternalId = "1", FirstName = new string('a', 226), Email = "invalid", Address = new string('a', 401) },
            CancellationToken.None);
        foreach (var name in new[] { "FirstName", "Email", "Address" })
        {
            var field = preview.Fields.Single(x => x.Field == name);
            Assert.That(field.Status, Is.EqualTo(ErpProfileFieldStatus.Invalid));
            Assert.That(field.ErpValue, Is.Null);
        }
    }
}
