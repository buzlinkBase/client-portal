using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Security;
using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ClientPortal.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Wires the ports to their implementations. The host registers <see cref="PortalDbContext"/> itself (connection string and server version).</summary>
    public static IServiceCollection AddPortalInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddScoped<IPortalDb>(sp => sp.GetRequiredService<PortalDbContext>());

        // Sign-in is AuthApi's: the portal's server calls it, the browser never does.
        services.Configure<ClientAuthSettings>(config.GetSection(ClientAuthSettings.Section));
        services.PostConfigure<ClientAuthSettings>(s =>
        {
            if (string.IsNullOrWhiteSpace(s.AuthServiceUrl))
                s.AuthServiceUrl = config["AgencyAuth:AuthServiceUrl"] ?? string.Empty;
        });
        services.AddHttpClient<IIdentityProvider, AuthApiIdentityProvider>((sp, client) =>
        {
            var url = sp.GetRequiredService<IOptions<ClientAuthSettings>>().Value.AuthServiceUrl;
            if (Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var baseAddress))
                client.BaseAddress = baseAddress;
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddHttpClient<IInvitations, AuthApiInvitations>((sp, client) =>
        {
            var url = sp.GetRequiredService<IOptions<ClientAuthSettings>>().Value.AuthServiceUrl;
            if (Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var baseAddress))
                client.BaseAddress = baseAddress;
            client.Timeout = TimeSpan.FromSeconds(15);
        });

        // Who belongs to each client and what their roles allow is Tenant Service's; the portal's server calls it, the browser never does.
        services.Configure<TenantServiceSettings>(config.GetSection(TenantServiceSettings.Section));
        services.PostConfigure<TenantServiceSettings>(s =>
        {
            if (string.IsNullOrWhiteSpace(s.Url))
                s.Url = config["AgencyAuth:TenantServiceUrl"] ?? string.Empty;
        });
        services.AddHttpClient<ITenantAccess, TenantServiceClient>((sp, client) =>
        {
            var url = sp.GetRequiredService<IOptions<TenantServiceSettings>>().Value.Url;
            if (Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var baseAddress))
                client.BaseAddress = baseAddress;
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.Configure<EmailSettings>(config.GetSection(EmailSettings.Section));
        // Mail goes to Notification Service over the message bus. Without a broker (development) it is only written to the log.
        var broker = config.GetSection(RabbitMqSettings.Section).Get<RabbitMqSettings>() ?? new RabbitMqSettings();
        var logOnly = config.GetSection(EmailSettings.Section).Get<EmailSettings>()?.LogOnly ?? false;
        if (!logOnly && !string.IsNullOrWhiteSpace(broker.Uri))
        {
            services.AddMassTransit(x =>
            {
                // Hears HRIS's "a client changed", so the portal's copy (and its users' access) follows HRIS without anyone setting a client up here.
                x.AddConsumer<ClientChangedConsumer>();
                // Hears HRIS's attendance: posted DTR rows to add or replace, and rows it deleted or unposted. Answers each message.
                x.AddConsumer<HrisAttendanceConsumer, HrisAttendanceConsumerDefinition>();
                // Hears HRIS's live feed: punches as they are saved, and the manning planned for the coming week.
                x.AddConsumer<HrisLiveConsumer, HrisLiveConsumerDefinition>();
                // Hears Tenant Service's erasure of an agency's whole account (two platform operators approved it) and deletes the agency's data.
                x.AddConsumer<HrisCompanyPurgeConsumer, HrisCompanyPurgeConsumerDefinition>();
                // Hears Tenant Service's "what this person may do changed" and the portal's own live signals. Every instance must hear each one
                // (it holds its own browsers and remembered answers), so it is bound to a queue of its own below rather than the shared one.
                x.AddConsumer<LivePushConsumer>();
                x.UsingRabbitMq((context, cfg) =>
                {
                    cfg.Host(new Uri(broker.Uri));
                    cfg.SetQuorumQueue();
                    cfg.UseMessageRetry(r => r.Exponential(5, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(2)));
                    cfg.ConfigureEndpoints(context, filter => filter.Exclude<LivePushConsumer>());

                    // One queue per running instance, gone when it stops: a signal is only useful to browsers connected right now, so
                    // nothing is kept for an instance that isn't there, and a restart doesn't replay old signals. Quorum queues can't be
                    // temporary, so this one is explicitly a classic, non-durable, auto-delete queue.
                    cfg.ReceiveEndpoint($"clientportal-live-{Environment.MachineName}-{Guid.NewGuid():N}", e =>
                    {
                        e.Durable = false;
                        e.AutoDelete = true;
                        e.SetQueueArgument("x-queue-type", "classic");
                        e.ConfigureConsumer<LivePushConsumer>(context);
                    });
                });
            });
            services.AddScoped<IEmailSender, NotificationEmailSender>();
            services.AddScoped<ILiveEvents, BusLiveEvents>();
        }
        else
        {
            services.AddScoped<IEmailSender, LoggingEmailSender>();
            // No broker: one server, so the signals go straight to the browsers connected to it.
            services.AddScoped<ILiveEvents, DirectLiveEvents>();
        }
        services.AddScoped<AgencyDataEraser>();
        services.AddSingleton<IFileStore>(_ => new LocalFileStore(config["Storage:Root"] ?? Path.Combine(AppContext.BaseDirectory, "App_Data", "files")));
        // Billing packets (format-priced invoices) as PDF.
        services.AddSingleton<ClientPortal.Core.Services.Billing.Documents.IPacketRenderer, QuestPdfPacketRenderer>();
        return services;
    }
}

/// <summary>Development sender: writes the message to the log instead of sending it.</summary>
public sealed class LoggingEmailSender(ILogger<LoggingEmailSender> logger) : IEmailSender
{
    public Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default)
    {
        logger.LogInformation("EMAIL to {To}: {Subject}\n{Body}", to, subject, htmlBody);
        return Task.CompletedTask;
    }
}

