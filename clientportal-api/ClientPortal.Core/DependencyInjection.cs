using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services;
using ClientPortal.Core.Services.Billing;
using ClientPortal.Core.Services.Billing.Documents;
using ClientPortal.Core.Services.Billing.Formats;
using ClientPortal.Core.Services.Billing.Pricing;
using ClientPortal.Core.Services.Dtr;
using ClientPortal.Core.Services.Live;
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
        // Billing formats: one strategy per pricing method, chosen by the format (see BillingEngine).
        services.AddSingleton<IPricingStrategy, ContractDeductionStrategy>();
        services.AddSingleton<IPricingStrategy, RequiredVsActualStrategy>();
        services.AddSingleton<IPricingStrategy, DailyActualStrategy>();
        services.AddSingleton<IPricingStrategy, HourlyActualStrategy>();
        services.AddSingleton<IPricingStrategy, FixedStrategy>();
        services.AddSingleton<IPricingStrategy, HolidayPremiumStrategy>();
        services.AddSingleton<IBillingEngine, BillingEngine>();
        services.AddScoped<IBillingFormatService, BillingFormatService>();
        services.AddScoped<INumberSeriesService, NumberSeriesService>();
        services.AddScoped<IArrangementService, ArrangementService>();
        services.AddScoped<IBillingRunService, BillingRunService>();
        services.AddScoped<IInvoiceAttachmentService, InvoiceAttachmentService>();
        services.AddScoped<IBillingDocumentService, BillingDocumentService>();
        services.AddScoped<IBillingAdjustmentService, BillingAdjustmentService>();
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
        // Live attendance: HRIS's punches and planned manning (see HrisLiveConsumer), and the dashboards built on them.
        services.AddScoped<IHrisLiveService, HrisLiveService>();
        services.AddScoped<ILiveDashboardService, LiveDashboardService>();
        return services;
    }
}



