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
        ConfigureOperations(b);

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

    private static void ConfigureOperations(ModelBuilder b)
    {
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

    }
}
