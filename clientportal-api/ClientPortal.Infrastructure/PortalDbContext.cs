using ClientPortal.Core.Abstractions;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Infrastructure;

public class PortalDbContext(DbContextOptions<PortalDbContext> options) : DbContext(options), IPortalDb
{
    public DbSet<Client> Clients => Set<Client>();
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<ModuleSwitch> ModuleSwitches => Set<ModuleSwitch>();
    public DbSet<ClientUser> Users => Set<ClientUser>();
    public DbSet<ClientRole> Roles => Set<ClientRole>();
    public DbSet<ClientRolePermission> RolePermissions => Set<ClientRolePermission>();
    public DbSet<ClientUserRole> UserRoles => Set<ClientUserRole>();
    public DbSet<UserSiteAssignment> UserSites => Set<UserSiteAssignment>();
    public DbSet<ActivityLog> Activity => Set<ActivityLog>();
    public DbSet<PortalNotification> Notifications => Set<PortalNotification>();
    public DbSet<PortalNotificationRead> NotificationReads => Set<PortalNotificationRead>();

    public DbSet<IntegrationSource> IntegrationSources => Set<IntegrationSource>();
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<Guard> Guards => Set<Guard>();
    public DbSet<ScheduledShift> ScheduledShifts => Set<ScheduledShift>();
    public DbSet<DtrRecord> DtrRecords => Set<DtrRecord>();
    public DbSet<DtrPunch> DtrPunches => Set<DtrPunch>();
    public DbSet<DtrAnomaly> DtrAnomalies => Set<DtrAnomaly>();
    public DbSet<DtrPeriod> DtrPeriods => Set<DtrPeriod>();
    public DbSet<DtrFlag> DtrFlags => Set<DtrFlag>();

    public DbSet<ClientBillingProfile> BillingProfiles => Set<ClientBillingProfile>();
    public DbSet<ContractRate> ContractRates => Set<ContractRate>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<InvoiceDtrSnapshot> InvoiceSnapshots => Set<InvoiceDtrSnapshot>();
    public DbSet<InvoiceFileVersion> InvoiceFileVersions => Set<InvoiceFileVersion>();
    public DbSet<InvoiceDelivery> InvoiceDeliveries => Set<InvoiceDelivery>();
    public DbSet<InvoiceSequence> InvoiceSequences => Set<InvoiceSequence>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentAllocation> PaymentAllocations => Set<PaymentAllocation>();

    public DbSet<CollectionNote> CollectionNotes => Set<CollectionNote>();
    public DbSet<ReminderLog> ReminderLogs => Set<ReminderLog>();
    public DbSet<Dispute> Disputes => Set<Dispute>();
    public DbSet<DisputeComment> DisputeComments => Set<DisputeComment>();
    public DbSet<Memo> Memos => Set<Memo>();
    public DbSet<Withholding2307> Withholding2307s => Set<Withholding2307>();
    public DbSet<BillingFormat> BillingFormats => Set<BillingFormat>();
    public DbSet<NumberSeries> NumberSeries => Set<NumberSeries>();
    public DbSet<BillingArrangement> Arrangements => Set<BillingArrangement>();
    public DbSet<ArrangementGroup> ArrangementGroups => Set<ArrangementGroup>();
    public DbSet<ArrangementRate> ArrangementRates => Set<ArrangementRate>();
    public DbSet<BillingRun> BillingRuns => Set<BillingRun>();
    public DbSet<InvoiceAttachment> InvoiceAttachments => Set<InvoiceAttachment>();
    public DbSet<BillingAdjustment> BillingAdjustments => Set<BillingAdjustment>();

    public DbSet<GuardDocument> GuardDocuments => Set<GuardDocument>();
    public DbSet<Notice> Notices => Set<Notice>();
    public DbSet<Rating> Ratings => Set<Rating>();
    public DbSet<ManpowerRequest> ManpowerRequests => Set<ManpowerRequest>();

    public DbSet<AgencySetting> AgencySettings => Set<AgencySetting>();
    public DbSet<LivePunch> LivePunches => Set<LivePunch>();
    public DbSet<PostAssignment> PostAssignments => Set<PostAssignment>();
    public DbSet<AgencyBranding> AgencyBrandings => Set<AgencyBranding>();
    public DbSet<ExpiryAlertLog> ExpiryAlertLogs => Set<ExpiryAlertLog>();

    public void ResetTracking() => ChangeTracker.Clear();

    protected override void OnModelCreating(ModelBuilder b)
    {
        ConfigureBilling(b);

        b.Entity<IntegrationSource>(e =>
        {
            e.ToTable("IntegrationSources");
            e.HasIndex(x => x.KeyPrefix).IsUnique();
            e.HasIndex(x => new { x.AgencyId, x.Name }).IsUnique();
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.KeyPrefix).HasMaxLength(16);
            e.Property(x => x.KeyHash).HasMaxLength(64);
        });

        b.Entity<Post>(e =>
        {
            e.ToTable("Posts");
            e.HasIndex(x => new { x.SiteId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.AgencyId, x.ExternalId });
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Position).HasMaxLength(100);
            e.Property(x => x.ExternalId).HasMaxLength(100);
        });

        b.Entity<Guard>(e =>
        {
            e.ToTable("Guards");
            e.HasIndex(x => new { x.ClientId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.AgencyId, x.ExternalId });
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.FullName).HasMaxLength(200);
            e.Property(x => x.ExternalId).HasMaxLength(100);
        });

        b.Entity<ScheduledShift>(e =>
        {
            e.ToTable("ScheduledShifts");
            e.HasIndex(x => new { x.PostId, x.WorkDate, x.ShiftName }).IsUnique();
            e.HasIndex(x => new { x.ClientId, x.WorkDate });
            e.Property(x => x.ShiftName).HasMaxLength(60);
            e.Property(x => x.Source).HasMaxLength(100);
        });

        b.Entity<LivePunch>(e =>
        {
            e.ToTable("LivePunches");
            e.HasIndex(x => new { x.AgencyId, x.SourceName, x.ExternalId }).IsUnique();
            e.HasIndex(x => new { x.ClientId, x.At });
            e.HasIndex(x => new { x.SiteId, x.At });
            e.Property(x => x.Source).HasMaxLength(20);
            e.Property(x => x.Device).HasMaxLength(100);
            e.Property(x => x.SourceName).HasMaxLength(100);
            e.Property(x => x.ExternalId).HasMaxLength(100);
        });

        b.Entity<PostAssignment>(e =>
        {
            e.ToTable("PostAssignments");
            e.HasIndex(x => new { x.PostId, x.From });
            e.HasIndex(x => new { x.ClientId, x.From });
            e.Property(x => x.Role).HasMaxLength(30);
            e.Property(x => x.EventTag).HasMaxLength(200);
            e.Property(x => x.SourceName).HasMaxLength(100);
        });

        b.Entity<DtrRecord>(e =>
        {
            e.ToTable("DtrRecords");
            e.HasIndex(x => new { x.AgencyId, x.Source, x.ExternalId }).IsUnique();
            e.HasIndex(x => new { x.ClientId, x.WorkDate });
            e.HasIndex(x => new { x.SiteId, x.WorkDate });
            e.Property(x => x.ShiftName).HasMaxLength(60);
            e.Property(x => x.Source).HasMaxLength(100);
            e.Property(x => x.ExternalId).HasMaxLength(100);
            // Four decimals: hours come from whole minutes (14,089 min = 234.8167 h), and billing must reproduce them to the centavo.
            e.Property(x => x.RegularHours).HasPrecision(10, 4);
            e.Property(x => x.OvertimeHours).HasPrecision(10, 4);
            e.Property(x => x.NightDiffHours).HasPrecision(10, 4);
            e.Property(x => x.HolidayHours).HasPrecision(10, 4);
            e.Property(x => x.RestDayHours).HasPrecision(10, 4);
            e.Property(x => x.LegalHolidayHours).HasPrecision(10, 4);
            e.Property(x => x.SpecialHolidayHours).HasPrecision(10, 4);
            e.Property(x => x.HolidayOvertimeHours).HasPrecision(10, 4);
            e.Property(x => x.LeaveHours).HasPrecision(10, 4);
            e.Property(x => x.DayType).HasMaxLength(30).HasDefaultValue(DtrDayTypes.Regular);
            e.Property(x => x.ShiftKind).HasMaxLength(10);
            e.Property(x => x.LeaveType).HasMaxLength(100);
            e.Property(x => x.DeploymentRole).HasMaxLength(30);
            e.Property(x => x.EventTag).HasMaxLength(200);
            e.Ignore(x => x.IsDayOff);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasMany(x => x.Punches).WithOne().HasForeignKey(p => p.DtrRecordId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Anomalies).WithOne().HasForeignKey(p => p.DtrRecordId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<DtrPunch>(e =>
        {
            e.ToTable("DtrPunches");
            e.Property(x => x.Kind).HasMaxLength(20);
        });

        b.Entity<DtrAnomaly>(e =>
        {
            e.ToTable("DtrAnomalies");
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Detail).HasMaxLength(300);
        });

        b.Entity<DtrPeriod>(e =>
        {
            e.ToTable("DtrPeriods");
            e.HasIndex(x => new { x.ClientId, x.From, x.To });
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.VerifiedBy).HasMaxLength(200);
            e.Property(x => x.SignedOffBy).HasMaxLength(200);
        });

        b.Entity<DtrFlag>(e =>
        {
            e.ToTable("DtrFlags");
            e.HasIndex(x => x.DtrRecordId);
            e.Property(x => x.UserName).HasMaxLength(200);
            e.Property(x => x.Comment).HasMaxLength(1000);
        });

        b.Entity<Client>(e =>
        {
            e.ToTable("Clients");
            e.HasIndex(x => new { x.AgencyId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.ExternalId).HasMaxLength(100);
        });

        b.Entity<Site>(e =>
        {
            e.ToTable("Sites");
            e.HasIndex(x => new { x.ClientId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.AgencyId, x.ExternalId });
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.ExternalId).HasMaxLength(100);
        });

        b.Entity<ModuleSwitch>(e =>
        {
            e.ToTable("ModuleSwitches");
            e.HasIndex(x => new { x.ClientId, x.Module }).IsUnique();
            e.Property(x => x.Module).HasConversion<string>().HasMaxLength(40);
        });

        b.Entity<ClientUser>(e =>
        {
            e.ToTable("ClientUsers");
            // One row per person per client (the same person may belong to several clients, so an email is only unique within one).
            e.HasIndex(x => new { x.ClientId, x.Email }).IsUnique();
            e.HasIndex(x => new { x.ClientId, x.AuthUserId }).IsUnique();
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.FullName).HasMaxLength(200);
            e.HasIndex(x => x.AuthUserId);
            e.Property(x => x.InvitedBy).HasMaxLength(200);
        });

        b.Entity<ClientRole>(e =>
        {
            e.ToTable("ClientRoles");
            e.HasIndex(x => new { x.ClientId, x.Name }).IsUnique();
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.Description).HasMaxLength(300);
            e.HasMany(x => x.Permissions).WithOne().HasForeignKey(p => p.RoleId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ClientRolePermission>(e =>
        {
            e.ToTable("ClientRolePermissions");
            e.HasIndex(x => new { x.RoleId, x.Permission }).IsUnique();
            e.Property(x => x.Permission).HasMaxLength(80);
        });

        b.Entity<ClientUserRole>(e =>
        {
            e.ToTable("ClientUserRoles");
            e.HasIndex(x => new { x.UserId, x.RoleId }).IsUnique();
        });

        b.Entity<UserSiteAssignment>(e =>
        {
            e.ToTable("UserSiteAssignments");
            e.HasIndex(x => new { x.UserId, x.SiteId }).IsUnique();
        });

        b.Entity<ActivityLog>(e =>
        {
            e.ToTable("ActivityLogs");
            e.HasIndex(x => new { x.ClientId, x.At });
            e.HasIndex(x => x.EntityId);
            e.Property(x => x.Action).HasMaxLength(60);
            e.Property(x => x.ActorName).HasMaxLength(200);
            e.Property(x => x.Entity).HasMaxLength(60);
            e.Property(x => x.Detail).HasMaxLength(500);
            e.Property(x => x.Ip).HasMaxLength(64);
        });

        b.Entity<PortalNotification>(e =>
        {
            e.ToTable("PortalNotifications");
            e.HasIndex(x => new { x.ClientId, x.CreatedAt });
            e.Property(x => x.Type).HasMaxLength(60);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Body).HasMaxLength(1000);
            e.Property(x => x.Link).HasMaxLength(300);
            e.Property(x => x.RequiredPermission).HasMaxLength(100);
        });

        b.Entity<PortalNotificationRead>(e =>
        {
            e.ToTable("PortalNotificationReads");
            e.HasIndex(x => new { x.NotificationId, x.UserId }).IsUnique();
            e.HasIndex(x => x.UserId);
        });
    }

    private static void ConfigureBilling(ModelBuilder b)
    {
        b.Entity<ClientBillingProfile>(e =>
        {
            e.ToTable("ClientBillingProfiles");
            e.HasIndex(x => x.ClientId).IsUnique();
            e.Property(x => x.LegalName).HasMaxLength(200);
            e.Property(x => x.Address).HasMaxLength(400);
            e.Property(x => x.Tin).HasMaxLength(40);
            e.Property(x => x.BillingEmails).HasMaxLength(1000);
            e.Property(x => x.PaymentInstructions).HasMaxLength(2000);
            e.Property(x => x.Cycle).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.DefaultSource).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.DefaultDelivery).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.VatRate).HasPrecision(6, 4);
            e.Property(x => x.WithholdingRate).HasPrecision(6, 4);
            e.Property(x => x.OvertimeMultiplier).HasPrecision(6, 4);
            e.Property(x => x.NightDiffPremium).HasPrecision(6, 4);
            e.Property(x => x.HolidayPremium).HasPrecision(6, 4);
        });

        b.Entity<ContractRate>(e =>
        {
            e.ToTable("ContractRates");
            e.HasIndex(x => new { x.ClientId, x.SiteId, x.EffectiveFrom });
            e.Property(x => x.ShiftName).HasMaxLength(60);
            e.Property(x => x.Unit).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Amount).HasPrecision(14, 4);
            e.Property(x => x.HoursPerDay).HasPrecision(6, 2);
            e.Property(x => x.DaysPerMonth).HasPrecision(6, 2);
        });

        b.Entity<Invoice>(e =>
        {
            e.ToTable("Invoices");
            e.HasIndex(x => new { x.AgencyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.AgencyId, x.ExternalSource, x.ExternalId }).IsUnique();
            e.HasIndex(x => new { x.ClientId, x.Status });
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Source).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.PaymentStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Delivery).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Subtotal).HasPrecision(16, 2);
            e.Property(x => x.VatAmount).HasPrecision(16, 2);
            e.Property(x => x.Total).HasPrecision(16, 2);
            e.Property(x => x.WithholdingExpected).HasPrecision(16, 2);
            e.Property(x => x.AmountPaid).HasPrecision(16, 2);
            e.Property(x => x.MemoTotal).HasPrecision(16, 2);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.FileKey).HasMaxLength(300);
            e.Property(x => x.FileName).HasMaxLength(260);
            e.Property(x => x.FileContentType).HasMaxLength(100);
            e.Property(x => x.ExternalSource).HasMaxLength(100);
            e.Property(x => x.ExternalId).HasMaxLength(100);
            e.Property(x => x.VoidReason).HasMaxLength(500);
            e.Property(x => x.CreatedBy).HasMaxLength(200);
            e.Property(x => x.SubmittedBy).HasMaxLength(200);
            e.Property(x => x.ApprovedBy).HasMaxLength(200);
            e.Property(x => x.IssuedBy).HasMaxLength(200);
            e.Property(x => x.VoidedBy).HasMaxLength(200);
            e.HasIndex(x => x.BillingRunId);
            e.HasIndex(x => new { x.ArrangementId, x.PeriodFrom });
            e.Property(x => x.ReferenceNo).HasMaxLength(60);
            e.Property(x => x.FormatSnapshot).HasColumnType("longtext");
            e.Property(x => x.Computation).HasColumnType("longtext");
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<InvoiceLine>(e =>
        {
            e.ToTable("InvoiceLines");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Description).HasMaxLength(300);
            e.Property(x => x.ShiftName).HasMaxLength(60);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.GroupKey).HasMaxLength(60);
            e.Property(x => x.Quantity).HasPrecision(12, 2);
            e.Property(x => x.UnitRate).HasPrecision(14, 4);
            e.Property(x => x.Amount).HasPrecision(16, 2);
        });

        b.Entity<InvoiceDtrSnapshot>(e =>
        {
            e.ToTable("InvoiceDtrSnapshots");
            e.HasIndex(x => x.InvoiceId).IsUnique();
        });

        b.Entity<InvoiceFileVersion>(e =>
        {
            e.ToTable("InvoiceFileVersions");
            e.HasIndex(x => x.InvoiceId);
            e.Property(x => x.FileKey).HasMaxLength(300);
            e.Property(x => x.FileName).HasMaxLength(260);
            e.Property(x => x.ReplacedBy).HasMaxLength(200);
        });

        b.Entity<InvoiceDelivery>(e =>
        {
            e.ToTable("InvoiceDeliveries");
            e.HasIndex(x => x.InvoiceId);
            e.Property(x => x.ToEmails).HasMaxLength(1000);
            e.Property(x => x.Error).HasMaxLength(500);
            e.Property(x => x.SentBy).HasMaxLength(200);
        });

        b.Entity<InvoiceSequence>(e =>
        {
            e.ToTable("InvoiceSequences");
            e.HasIndex(x => new { x.AgencyId, x.Prefix, x.Year }).IsUnique();
            e.Property(x => x.Prefix).HasMaxLength(20);
        });

        b.Entity<Payment>(e =>
        {
            e.ToTable("Payments");
            e.HasIndex(x => new { x.ClientId, x.PaymentDate });
            e.Property(x => x.Amount).HasPrecision(16, 2);
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.CheckStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.Property(x => x.SubmittedBy).HasMaxLength(200);
            e.Property(x => x.ProofKey).HasMaxLength(300);
            e.Property(x => x.ProofFileName).HasMaxLength(260);
            e.Property(x => x.ProofContentType).HasMaxLength(100);
            e.Property(x => x.CheckNumber).HasMaxLength(60);
            e.Property(x => x.CheckBank).HasMaxLength(100);
            e.Property(x => x.ReceiptNumber).HasMaxLength(60);
            e.Property(x => x.ReviewedBy).HasMaxLength(200);
            e.Property(x => x.RejectReason).HasMaxLength(500);
            e.Property(x => x.Notes).HasMaxLength(1000);
        });

        b.Entity<PaymentAllocation>(e =>
        {
            e.ToTable("PaymentAllocations");
            e.HasIndex(x => x.PaymentId);
            e.HasIndex(x => x.InvoiceId);
            e.Property(x => x.Amount).HasPrecision(16, 2);
        });

        b.Entity<GuardDocument>(e =>
        {
            e.ToTable("GuardDocuments");
            e.HasIndex(x => x.GuardId);
            e.HasIndex(x => new { x.AgencyId, x.ExpiresOn });
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Number).HasMaxLength(100);
            e.Property(x => x.FileKey).HasMaxLength(300);
            e.Property(x => x.FileName).HasMaxLength(260);
            e.Property(x => x.FileContentType).HasMaxLength(100);
            e.Property(x => x.UploadedBy).HasMaxLength(200);
        });

        b.Entity<AgencySetting>(e =>
        {
            e.ToTable("AgencySettings");
            e.HasIndex(x => x.AgencyId).IsUnique();
            e.Property(x => x.VaultAlertEmails).HasMaxLength(1000);
            e.Property(x => x.CoverageAlertEmails).HasMaxLength(1000);
        });

        b.Entity<AgencyBranding>(e =>
        {
            e.ToTable("AgencyBrandings");
            e.HasIndex(x => x.AgencyId).IsUnique();
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.LogoContentType).HasMaxLength(40);
            e.Property(x => x.Logo).HasColumnType("longblob");
        });

        b.Entity<ExpiryAlertLog>(e =>
        {
            e.ToTable("ExpiryAlertLogs");
            e.HasIndex(x => new { x.DocumentId, x.ThresholdDays }).IsUnique();
        });

        b.Entity<Notice>(e =>
        {
            e.ToTable("Notices");
            e.HasIndex(x => new { x.AgencyId, x.PublishAt });
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Body).HasMaxLength(8000);
            e.Property(x => x.CreatedBy).HasMaxLength(200);
        });

        b.Entity<Rating>(e =>
        {
            e.ToTable("Ratings");
            e.HasIndex(x => new { x.ClientId, x.Period });
            e.HasIndex(x => new { x.UserId, x.SiteId, x.GuardId, x.Period });
            e.Property(x => x.Period).HasMaxLength(7);
            e.Property(x => x.Comment).HasMaxLength(1000);
            e.Property(x => x.UserName).HasMaxLength(200);
        });

        b.Entity<ManpowerRequest>(e =>
        {
            e.ToTable("ManpowerRequests");
            e.HasIndex(x => new { x.ClientId, x.Status });
            e.HasIndex(x => new { x.AgencyId, x.Status, x.DispatchedAt });
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.Details).HasMaxLength(2000);
            e.Property(x => x.RaisedBy).HasMaxLength(200);
            e.Property(x => x.DecisionNote).HasMaxLength(1000);
            e.Property(x => x.DecidedBy).HasMaxLength(200);
        });

        b.Entity<CollectionNote>(e =>
        {
            e.ToTable("CollectionNotes");
            e.HasIndex(x => x.InvoiceId);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Contact).HasMaxLength(200);
            e.Property(x => x.Note).HasMaxLength(1000);
            e.Property(x => x.By).HasMaxLength(200);
        });

        b.Entity<ReminderLog>(e =>
        {
            e.ToTable("ReminderLogs");
            e.HasIndex(x => new { x.InvoiceId, x.OffsetDays }).IsUnique();
            e.Property(x => x.Error).HasMaxLength(500);
        });

        b.Entity<Dispute>(e =>
        {
            e.ToTable("Disputes");
            e.HasIndex(x => new { x.ClientId, x.Status });
            e.HasIndex(x => x.InvoiceId);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.DisputedAmount).HasPrecision(16, 2);
            e.Property(x => x.Reason).HasMaxLength(2000);
            e.Property(x => x.Outcome).HasMaxLength(2000);
            e.Property(x => x.RaisedBy).HasMaxLength(200);
            e.Property(x => x.ResolvedBy).HasMaxLength(200);
            e.Property(x => x.TimeLogLabel).HasMaxLength(300);
            e.Property(x => x.Resolution).HasConversion<string>().HasMaxLength(30);
            e.HasIndex(x => x.DtrRecordId);
        });

        b.Entity<DisputeComment>(e =>
        {
            e.ToTable("DisputeComments");
            e.HasIndex(x => x.DisputeId);
            e.Property(x => x.Author).HasMaxLength(200);
            e.Property(x => x.Body).HasMaxLength(2000);
        });

        b.Entity<Memo>(e =>
        {
            e.ToTable("Memos");
            e.HasIndex(x => new { x.AgencyId, x.Number }).IsUnique();
            e.HasIndex(x => x.InvoiceId);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Subtotal).HasPrecision(16, 2);
            e.Property(x => x.VatAmount).HasPrecision(16, 2);
            e.Property(x => x.Total).HasPrecision(16, 2);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.CreatedBy).HasMaxLength(200);
        });

        ConfigureBillingFormats(b);

        b.Entity<Withholding2307>(e =>
        {
            e.ToTable("Withholding2307s");
            e.HasIndex(x => x.InvoiceId);
            e.Property(x => x.AmountWithheld).HasPrecision(16, 2);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.Property(x => x.FileKey).HasMaxLength(300);
            e.Property(x => x.FileName).HasMaxLength(260);
            e.Property(x => x.FileContentType).HasMaxLength(100);
            e.Property(x => x.UploadedBy).HasMaxLength(200);
        });
    }

    private static void ConfigureBillingFormats(ModelBuilder b)
    {
        b.Entity<BillingFormat>(e =>
        {
            e.ToTable("BillingFormats");
            e.HasIndex(x => new { x.AgencyId, x.Name }).IsUnique();
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Title).HasMaxLength(120);
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.AgencyFeeMode).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.VatBase).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.WithholdingBase).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Rounding).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.DaysPerMonth).HasPrecision(6, 2);
            e.Property(x => x.HoursPerDay).HasPrecision(6, 2);
            e.Property(x => x.RegularHoursPerDay).HasPrecision(6, 2);
            e.Property(x => x.OvertimeMultiplier).HasPrecision(6, 4);
            e.Property(x => x.HolidayMultiplier).HasPrecision(6, 4);
            e.Property(x => x.NightDiffRate).HasPrecision(6, 4);
            e.Property(x => x.AgencyFeeRate).HasPrecision(6, 4);
            e.Property(x => x.VatRate).HasPrecision(6, 4);
            e.Property(x => x.WithholdingRate).HasPrecision(6, 4);
            e.Property(x => x.SectionsJson).HasColumnType("longtext");
            e.Property(x => x.SignatoriesJson).HasColumnType("longtext");
            e.Property(x => x.TerminologyJson).HasColumnType("longtext");
            e.Property(x => x.PresetKey).HasMaxLength(60);
            e.Property(x => x.UpdatedBy).HasMaxLength(200);
            // One built-in format per preset per agency. Custom formats have no preset key, and MySQL lets any number of NULLs share a unique index.
            e.HasIndex(x => new { x.AgencyId, x.PresetKey }).IsUnique();
        });

        b.Entity<NumberSeries>(e =>
        {
            e.ToTable("NumberSeries");
            e.HasIndex(x => new { x.AgencyId, x.Name }).IsUnique();
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Purpose).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Mode).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Pattern).HasMaxLength(40);
        });

        b.Entity<BillingArrangement>(e =>
        {
            e.ToTable("BillingArrangements");
            e.HasIndex(x => new { x.ClientId, x.Name }).IsUnique();
            e.HasIndex(x => x.BillingFormatId);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.ScopeLabel).HasMaxLength(100);
            e.Property(x => x.DocumentTitle).HasMaxLength(120);
            e.Property(x => x.SignatoryOverridesJson).HasColumnType("longtext");
            e.HasMany(x => x.Groups).WithOne().HasForeignKey(g => g.ArrangementId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ArrangementGroup>(e =>
        {
            e.ToTable("ArrangementGroups");
            e.HasIndex(x => new { x.ArrangementId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Label).HasMaxLength(120);
            e.Property(x => x.ShiftName).HasMaxLength(60);
            e.HasMany(x => x.Rates).WithOne().HasForeignKey(r => r.GroupId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ArrangementRate>(e =>
        {
            e.ToTable("ArrangementRates");
            e.HasIndex(x => new { x.GroupId, x.EffectiveFrom });
            e.Property(x => x.Basis).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Headcount).HasPrecision(10, 2);
            e.Property(x => x.Amount).HasPrecision(16, 4);
            e.Property(x => x.AgencyFeeMonthly).HasPrecision(16, 4);
            e.Property(x => x.DisplayRate).HasPrecision(16, 4);
            e.Property(x => x.CreatedBy).HasMaxLength(200);
        });

        b.Entity<BillingRun>(e =>
        {
            e.ToTable("BillingRuns");
            e.HasIndex(x => new { x.ClientId, x.PeriodFrom });
            e.HasIndex(x => new { x.AgencyId, x.PeriodFrom, x.PeriodTo });
            e.Property(x => x.ReferenceNo).HasMaxLength(60);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.CreatedBy).HasMaxLength(200);
        });

        b.Entity<BillingAdjustment>(e =>
        {
            e.ToTable("BillingAdjustments");
            e.HasIndex(x => new { x.ClientId, x.Status });
            e.HasIndex(x => x.AppliedInvoiceId);
            e.Property(x => x.Amount).HasPrecision(16, 2);
            e.Property(x => x.Description).HasMaxLength(300);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.CreatedBy).HasMaxLength(200);
        });

        b.Entity<InvoiceAttachment>(e =>
        {
            e.ToTable("InvoiceAttachments");
            e.HasIndex(x => x.InvoiceId);
            e.Property(x => x.Category).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.FileKey).HasMaxLength(300);
            e.Property(x => x.FileName).HasMaxLength(260);
            e.Property(x => x.ContentType).HasMaxLength(100);
            e.Property(x => x.UploadedBy).HasMaxLength(200);
        });
    }
}
