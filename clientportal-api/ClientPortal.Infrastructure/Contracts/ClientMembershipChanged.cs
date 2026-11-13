//// Do not move or rename: MassTransit routes by the full type name, so this has to stay Onepunch.Common.Lib.DTO.ClientMembershipChanged to be
//// the same message Tenant Service publishes. Only the data is copied here.
//namespace Onepunch.Common.Lib.DTO;

///// <summary>
///// Tenant Service changed what a person may do within a client (roles, status, removal, or a role's permissions). The portal drops what it
///// remembered about them so the change applies at once.
///// </summary>
//public record ClientMembershipChanged
//{
//    public Guid UserId { get; set; }
//    public Guid TenantId { get; set; }
//    public Guid ClientEntityId { get; set; }
//    public string ChangeType { get; set; } = string.Empty;
//    public DateTime OccurredAtUtc { get; set; }
//}
