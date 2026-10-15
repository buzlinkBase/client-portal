using System.Net;
using System.Text.Json;
using ClientPortal.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace ClientPortal.Infrastructure;

/// <summary>
/// One call to a platform service (AuthApi, Tenant Service), which answer in the same envelope: <c>{status, message, data}</c>, with the
/// reason for an error in <c>data.detail</c> (a problem document) or in <c>data</c> itself (a plain message). Their refusals are passed on
/// with their own status; anything else becomes a plain "unavailable" so what the service said (a stack trace, a connection string)
/// never reaches a caller.
/// </summary>
internal static class ServiceCall
{
    private static readonly JsonElement Empty = JsonDocument.Parse("{}").RootElement.Clone();

    /// <summary>The statuses whose reason is the caller's to see. Everything else (a 500, a 502 page, a 404 for a missing endpoint) is "unavailable".</summary>
    public static readonly IReadOnlySet<HttpStatusCode> Refusals = new HashSet<HttpStatusCode>
    {
        HttpStatusCode.BadRequest, HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests,
    };

    public static async Task<JsonElement> SendAsync(
        HttpClient http, HttpRequestMessage request, ILogger logger, string path, string unavailable, IReadOnlySet<HttpStatusCode> refusals, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "{Path} could not be reached", path);
            throw new PortalException(unavailable, 503);
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            JsonElement root = default;
            try
            {
                if (!string.IsNullOrWhiteSpace(text))
                    root = JsonDocument.Parse(text).RootElement.Clone();
            }
            catch (JsonException)
            {
                // Not our envelope (a proxy error page, say): handled by the status below.
            }

            if (response.IsSuccessStatusCode)
                return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var data) && data.ValueKind != JsonValueKind.Null
                    ? data
                    : Empty;

            var status = (int)response.StatusCode;
            if (refusals.Contains(response.StatusCode))
                throw new PortalException(ReasonOf(root) ?? "Request refused.", status);

            logger.LogWarning("{Path} answered {Status}", path, status);
            throw new PortalException(unavailable, 503);
        }
    }

    private static string? ReasonOf(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            return null;
        if (root.TryGetProperty("data", out var data))
        {
            if (data.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(data.GetString()))
                return data.GetString();
            if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String)
                return detail.GetString();
        }
        return root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String ? message.GetString() : null;
    }
}
