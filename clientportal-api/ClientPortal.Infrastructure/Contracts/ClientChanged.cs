//// Do not move or rename: MassTransit routes by the full type name, so this has to stay Onepunch.Common.Lib.DTO.ClientChanged to be the same
//// message HRIS publishes (tenantstore/Services/Shared/Onepunch.Common.Lib/DTO/ClientChanged.cs). Only the data is copied here.
//namespace Onepunch.Common.Lib.DTO;

///// <summary>
///// A client was created, edited, made inactive or deleted in HRIS. HRIS is where clients are kept, so the portal follows: its copy carries the
///// same id, and a client that is inactive or gone in HRIS has its users switched off.
///// </summary>
//public record ClientChanged
//{
//    /// <summary>The HRIS company, which is the portal's agency.</summary>
//    public Guid TenantId { get; set; }

//    public Guid ClientId { get; set; }
//    public string Code { get; set; } = string.Empty;
//    public string Name { get; set; } = string.Empty;

//    /// <summary>HRIS's own status text for the client ("ACTIVE" while it is in use).</summary>
//    public string Status { get; set; } = string.Empty;

//    /// <summary>Created, Updated or Deleted.</summary>
//    public string ChangeType { get; set; } = string.Empty;

//    public DateTime OccurredAtUtc { get; set; }
//}
