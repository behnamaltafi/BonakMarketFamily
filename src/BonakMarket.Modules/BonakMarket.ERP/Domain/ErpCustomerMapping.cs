using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Domain;

namespace BonakMarket.ERP.Domain;

/// <summary>One local customer relationship per company and immutable ERP identity namespace.</summary>
[Table("ErpCustomerMapping")]
[Index(nameof(CompanyCode), nameof(SourceCode), nameof(CustomerId), IsUnique = true, Name = "UX_ErpCustomerMapping_Local")]
[Index(nameof(CompanyCode), nameof(SourceCode), nameof(ErpCustomerId), IsUnique = true, Name = "UX_ErpCustomerMapping_External")]
[Index(nameof(ReferenceCode), IsUnique = true, Name = "UX_ErpCustomerMapping_Reference")]
[Index(nameof(NextLookupRetryUtc), nameof(Id), Name = "IX_ErpCustomerMapping_LookupRetry")]
public sealed class ErpCustomerMapping : BaseEntity
{
    public int CustomerId { get; set; }
    [Required, MaxLength(80)] public string CompanyCode { get; set; }
    [Required, MaxLength(80)] public string SourceCode { get; set; }
    [MaxLength(150)] public string ErpCustomerId { get; set; }
    [MaxLength(150)] public string ErpCustomerCode { get; set; }
    [Required, MaxLength(100)] public string ReferenceCode { get; set; }
    public ErpCustomerSyncStatus Status { get; set; }
    public DateTime? LastLookupUtc { get; set; }
    public int LookupAttemptCount { get; set; }
    public DateTime? NextLookupRetryUtc { get; set; }
    public DateTime? LastSyncedUtc { get; set; }
    [MaxLength(100)] public string LastErrorCode { get; set; }
    public DateTime CreatedOnUtc { get; set; }
    public DateTime UpdatedOnUtc { get; set; }
    public bool ApprovedAmbiguity { get; set; }
    public int? ReviewedByCustomerId { get; set; }
    public DateTime? ReviewedOnUtc { get; set; }
    [ConcurrencyCheck] public Guid Revision { get; set; } = Guid.NewGuid();
}
