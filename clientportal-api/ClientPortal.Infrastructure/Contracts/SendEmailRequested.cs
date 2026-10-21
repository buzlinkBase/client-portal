//// Do not move or rename: MassTransit routes by the full type name, so this has to stay Onepunch.Common.Lib.DTO.SendEmailRequested
//// to be the same message Notification Service consumes. Only the data is copied here, not that project's validation.
//namespace Onepunch.Common.Lib.DTO;

///// <summary>"Send this email" for Notification Service, which delivers it from its own sender address so no service holds mail credentials.</summary>
//public record SendEmailRequested
//{
//    /// <summary>One recipient address. Send a message per recipient.</summary>
//    public string To { get; set; } = string.Empty;

//    public string Subject { get; set; } = string.Empty;
//    public string HtmlBody { get; set; } = string.Empty;
//    public string? TextBody { get; set; }

//    /// <summary>The name shown as the sender (the address is always Notification Service's).</summary>
//    public string? FromName { get; set; }

//    /// <summary>Where a reply goes, if not to the sender.</summary>
//    public string? ReplyTo { get; set; }

//    /// <summary>Which service sent it, for the log.</summary>
//    public string Source { get; set; } = string.Empty;
//}
