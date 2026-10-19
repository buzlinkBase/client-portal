using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services;
using ClientPortal.Core.Services.Billing;
using ClientPortal.Core.Services.Dtr;
using ClientPortal.Core.Services.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace ClientPortal.Core;

public static class DependencyInjection
{
    public static IServiceCollection AddPortalCore(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IPermissionResolver, PermissionResolver>();
        // What Tenant Service said a person may do, kept for seconds (see ClientAccessCache); one for the whole process.
        services.AddMemoryCache();
        services.AddSingleton<ClientAccessCache>();
        services.AddScoped<IClientAccessResolver, ClientAccessResolver>();
        services.AddScoped<IActivityRecorder, ActivityRecorder>();
        services.AddScoped<IClientAuthService, ClientAuthService>();
        services.AddScoped<IClientUserService, ClientUserService>();
        services.AddScoped<IClientRoleService, ClientRoleService>();
        services.AddScoped<IAgencyClientService, AgencyClientService>();
        services.AddScoped<IClientDirectory, ClientDirectory>();
        // Nobody is listening until a host that has a hub (or a bus) says so: these are the defaults it replaces.
        services.AddSingleton<ILivePush, NullLivePush>();
        services.AddScoped<ILiveEvents, NullLiveEvents>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<INotificationMaintenance, NotificationMaintenance>();
        services.AddScoped<IIngestionService, IngestionService>();
        // Attendance HRIS sends over the message bus (see HrisAttendanceConsumer).
        services.AddScoped<IHrisAttendanceService, HrisAttendanceService>();
        services.AddScoped<IBrandingService, BrandingService>();
        services.AddScoped<IIntegrationSourceService, IntegrationSourceService>();
        services.AddScoped<IDtrQueryService, DtrQueryService>();
        services.AddScoped<IDtrPeriodService, DtrPeriodService>();
        services.AddScoped<IBillingProfileService, BillingProfileService>();
        services.AddScoped<IInvoiceMailer, InvoiceMailer>();
        services.AddScoped<IInvoiceService, InvoiceService>();
        services.AddScoped<IPaymentService, PaymentService>();
        services.AddScoped<IMemoService, MemoService>();
        services.AddScoped<IDisputeService, DisputeService>();
        services.AddScoped<IWithholding2307Service, Withholding2307Service>();
        services.AddScoped<ICollectionsService, CollectionsService>();
        services.AddScoped<IStatementService, StatementService>();
        services.AddScoped<IVaultService, VaultService>();
        services.AddScoped<IVaultAlertService, VaultAlertService>();
        services.AddScoped<INoticeService, NoticeService>();
        services.AddScoped<IRatingService, RatingService>();
        services.AddScoped<IManpowerService, ManpowerService>();
        return services;
    }
}



