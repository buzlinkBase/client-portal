using ClientPortal.Core.Abstractions;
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
                // Hears Tenant Service's "what this person may do changed", to drop what was remembered about them.
                x.AddConsumer<ClientMembershipChangedConsumer>();
                x.UsingRabbitMq((context, cfg) =>
                {
                    cfg.Host(new Uri(broker.Uri));
                    cfg.SetQuorumQueue();
                    cfg.ConfigureEndpoints(context);
                });
            });
            services.AddScoped<IEmailSender, NotificationEmailSender>();
        }
        else
        {
            services.AddScoped<IEmailSender, LoggingEmailSender>();
        }
        services.AddSingleton<IFileStore>(_ => new LocalFileStore(config["Storage:Root"] ?? Path.Combine(AppContext.BaseDirectory, "App_Data", "files")));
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

