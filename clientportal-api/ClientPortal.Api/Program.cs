using Asp.Versioning;
using Asp.Versioning.ApiExplorer;
using ClientPortal.Api.Infrastructure;
using ClientPortal.Api.Security;
using ClientPortal.Core;
using ClientPortal.Core.Abstractions;
using ClientPortal.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Text;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

builder.Services.Configure<PortalSettings>(config.GetSection(PortalSettings.Section));
var settings = config.GetSection(PortalSettings.Section).Get<PortalSettings>() ?? new PortalSettings();
var clientAuth = config.GetSection(ClientAuthSettings.Section).Get<ClientAuthSettings>() ?? new ClientAuthSettings();
var agencyIssuer = config["AgencyAuth:Issuer"] ?? "Onepunch";

// A mis-set production server should fail to start, not fail on the first request.
if (!builder.Environment.IsDevelopment())
{
    if (string.IsNullOrWhiteSpace(config.GetConnectionString("PortalConnection")))
        throw new InvalidOperationException("ConnectionStrings:PortalConnection is not configured.");
    if (string.IsNullOrWhiteSpace(config["AgencyAuth:AuthServiceUrl"]))
        throw new InvalidOperationException("AgencyAuth:AuthServiceUrl is not configured; agency staff could not sign in.");
    if (string.IsNullOrWhiteSpace(config["RabbitMqSettings:Uri"]) && !config.GetValue<bool>("Email:LogOnly"))
        throw new InvalidOperationException("RabbitMqSettings:Uri is not configured; invoices, reminders and invitations could not be emailed. Set Email:LogOnly=true to only log them.");
    if (string.IsNullOrWhiteSpace(clientAuth.ServiceKey))
        throw new InvalidOperationException("ClientAuth:ServiceKey is not configured; invited people could not set up their login.");
    if (string.IsNullOrWhiteSpace(config["Hub:TicketKey"]))
        throw new InvalidOperationException("Hub:TicketKey is not configured; every API instance must share it or live updates would fail between them.");
    if (string.IsNullOrWhiteSpace(config["TenantService:ApiKey"]))
        throw new InvalidOperationException("TenantService:ApiKey is not configured; nobody could be given access to a client or sign in to one.");
    if (string.IsNullOrWhiteSpace(config["TenantService:Url"] ?? config["AgencyAuth:TenantServiceUrl"]))
        throw new InvalidOperationException("TenantService:Url is not configured; nobody could be given access to a client or sign in to one.");
    if (!Uri.TryCreate(settings.PortalBaseUrl, UriKind.Absolute, out var baseUrl) || baseUrl.Scheme != Uri.UriSchemeHttps)
        throw new InvalidOperationException("Portal:PortalBaseUrl must be the public https address of the client portal (it is put in emailed links).");
}

builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = settings.MaxRequestBodyBytes);
builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
    // Only the listed proxies may say who the client is; anyone else's X-Forwarded-For is ignored, so rate limits cannot be dodged by faking it.
    foreach (var proxy in settings.TrustedProxies)
    {
        if (System.Net.IPAddress.TryParse(proxy, out var address))
            o.KnownProxies.Add(address);
    }
});

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.Headers.RetryAfter = "60";
        await context.HttpContext.Response.WriteAsJsonAsync(new Envelope<object>("Too many requests. Wait a minute and try again.", 429, null), token);
    };
    // Sign-in, invite acceptance and password reset: guessing is slowed per client address.
    o.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = settings.AuthRateLimitPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // Ingestion: per API key (its public prefix), falling back to the address, so one noisy integration cannot starve the others.
    o.AddPolicy("ingest", http =>
    {
        var key = http.Request.Headers[ApiKeyDefaults.Header].ToString();
        var partition = key.Length >= 12 ? key[..12] : http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(partition,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = settings.IngestRateLimitPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
    });
});

builder.Services.AddControllers(o => o.Filters.Add<ResponseWrapperFilter>())
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        o.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
    });
builder.Services.AddApiVersioning(o =>
{
    o.DefaultApiVersion = new ApiVersion(1, 0);
    o.AssumeDefaultVersionWhenUnspecified = true;
    o.ReportApiVersions = true;
}).AddMvc().AddApiExplorer(o =>
{
    o.GroupNameFormat = "'v'VVV";
    o.SubstituteApiVersionInUrl = true;
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient();
builder.Services.AddExceptionHandler<PortalExceptionHandler>();
builder.Services.AddProblemDetails();

builder.Services.AddPortalCore();
builder.Services.AddPortalInfrastructure(config);
builder.Services.AddSingleton<JwksKeyProvider>();
builder.Services.AddSingleton<ISigningKeyResolver>(sp => sp.GetRequiredService<JwksKeyProvider>());
builder.Services.AddScoped<IActorAccessor, ActorAccessor>();

// The live line to open browsers: a hub that only pushes "something changed" signals, opened with a signed ticket (see HubTickets).
builder.Services.AddSignalR();
builder.Services.Configure<HubSettings>(config.GetSection(HubSettings.Section));
builder.Services.AddSingleton<IHubTickets, HubTickets>();
// Replaces the do-nothing default registered by AddPortalCore: the signals now reach this instance's browsers.
builder.Services.AddSingleton<ILivePush, HubLivePush>();
builder.Services.AddSingleton<IClientAddress, HttpClientAddress>();
if (settings.RunBackgroundJobs)
{
    builder.Services.AddHostedService<ReminderWorker>();
    builder.Services.AddHostedService<NotificationWorker>();
    builder.Services.AddHostedService<LiveMonitorWorker>();
}
var sqlVersion = new MySqlServerVersion(new Version(8, 4, 8));
builder.Services.AddDbContext<PortalDbContext>(options =>
{
    var connectionString = builder.Configuration.GetConnectionString("PortalConnection");
    options.UseMySql(connectionString, sqlVersion);
    //options.AddInterceptors(new SoftDeleteInterceptor());
    //options.UseLazyLoadingProxies(true);
});
// Both kinds of caller sign in through the platform's AuthApi and are validated against its JWKS; they differ in audience. Client
// users carry the portal audience and are then looked up in the portal's own data (see ClientPrincipal); agency staff carry the HRIS
// audience. Neither token passes for the other. The "Portal" policy scheme routes each request by the token's audience.
builder.Services.AddAuthentication(o =>
    {
        o.DefaultScheme = "Portal";
        o.DefaultChallengeScheme = "Portal";
    })
    .AddPolicyScheme("Portal", "Client or agency token", o =>
    {
        o.ForwardDefaultSelector = ctx =>
        {
            var header = ctx.Request.Headers.Authorization.ToString();
            if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var jwt = new JwtSecurityTokenHandler().ReadJwtToken(header["Bearer ".Length..].Trim());
                    if (jwt.Audiences.Contains(clientAuth.Audience))
                        return "Client";
                }
                catch (ArgumentException)
                {
                    // malformed token: let the agency scheme reject it
                }
            }
            return "Agency";
        };
    })
    .AddJwtBearer("Client", o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = agencyIssuer,
            ValidateAudience = true,
            ValidAudience = clientAuth.Audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ClockSkew = TimeSpan.FromSeconds(30),
        };
        o.Events = new JwtBearerEvents { OnTokenValidated = ClientPrincipal.EnrichAsync };
    })
    .AddJwtBearer("Agency", o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = agencyIssuer,
            ValidateAudience = true,
            ValidAudience = config["AgencyAuth:Audience"] ?? "Onepunch.AuthService",
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
        };
    })
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, ApiKeyHandler>(ApiKeyDefaults.Scheme, null)
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, HubTicketHandler>(HubTicketDefaults.Scheme, null);
foreach (var scheme in new[] { "Agency", "Client" })
{
    builder.Services.AddOptions<JwtBearerOptions>(scheme).Configure<ISigningKeyResolver>((o, keys) =>
        o.TokenValidationParameters.IssuerSigningKeyResolver = (_, _, kid, _) => keys.Resolve(kid));
}

builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder("Portal").RequireAuthenticatedUser().Build());

var origins = config.GetSection("Cors:Origins").Get<string[]>() ?? [];
// Credentials are allowed because the HRIS app's HTTP client always sends them (withCredentials): without Access-Control-Allow-Credentials the
// browser refuses every response, which the HRIS shows as "can't reach the client portal service". Safe with an explicit origin list (never "*").
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

var app = builder.Build();

app.UseForwardedHeaders();
app.UseExceptionHandler();
if (app.Environment.IsDevelopment())
{
    var apiVersionProvider = app.Services.GetRequiredService<IApiVersionDescriptionProvider>();
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.DocExpansion(Swashbuckle.AspNetCore.SwaggerUI.DocExpansion.None);
        options.DefaultModelsExpandDepth(-1);
        options.EnablePersistAuthorization();
        foreach (var description in apiVersionProvider.ApiVersionDescriptions)
        {
            options.SwaggerEndpoint($"{description.GroupName}/swagger.json",
                            $"Client API {description.ApiVersion}");
            options.ConfigObject.PersistAuthorization = true;
        }
        options.RoutePrefix = "swagger";
    });
}
else
{
    app.UseHsts();
}

// Responses are API data or downloads, never pages to be framed or sniffed, and never worth caching in a shared cache.
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        var headers = context.Response.Headers;
        headers.TryAdd("X-Content-Type-Options", "nosniff");
        headers.TryAdd("Referrer-Policy", "no-referrer");
        headers.TryAdd("X-Frame-Options", "DENY");
        headers.TryAdd("Cache-Control", "no-store");
        if (!app.Environment.IsDevelopment())
            headers.TryAdd("Content-Security-Policy", "default-src 'none'; frame-ancestors 'none'");
        return Task.CompletedTask;
    });
    await next();
});

app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHub<PortalHub>("/hubs/portal");
app.MapGet("/health", () => Results.Ok("ok")).AllowAnonymous();
// Ready = the database answers. A load balancer should use this one; /health only says the process is up.
app.MapGet("/health/ready", async (PortalDbContext db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct) ? Results.Ok("ready") : Results.StatusCode(StatusCodes.Status503ServiceUnavailable)).AllowAnonymous();
app.Run();

public partial class Program;
