//// Do not move or rename: MassTransit routes by the full type name, so these have to stay in Onepunch.Common.Lib.DTO to be the same messages
//// Tenant Service publishes (tenantstore/Services/Shared/Onepunch.Common.Lib/DTO/CompanyDataPurge.cs). Only the data is copied here.
//namespace Onepunch.Common.Lib.DTO;

//public enum CompanyPurgeStage
//{
//    ArchiveAndPurge,
//    DestroyArchive,
//    /// <summary>Two platform operators approved erasing the account: delete everything for the company at once.</summary>
//    HardDelete,
//}

//public record PurgeCompanyData
//{
//    public Guid OwnerUserId { get; set; }
//    public Guid SubscriptionId { get; set; }
//    public Guid TenantId { get; set; }
//    public CompanyPurgeStage Stage { get; set; }
//    public DateTime RequestedAtUtc { get; set; } = DateTime.UtcNow;
//}
