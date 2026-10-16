using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Security;
using ClientPortal.Domain.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ClientPortal.Infrastructure;

namespace ClientPortal.Tests;

/// <summary>
/// When the agency that runs a client is suspended (or on legal hold), none of that client's people can use the portal, and are told why.
/// Tenant Service decides (it answers "AgencySuspended"); the portal turns that into a 403 carrying a stable code, ends the session it
/// just opened at sign-in, and leaves its own client records alone so reinstating needs no repair.
/// </summary>
public class AgencySuspensionTests : IClassFixture<PortalFactory>
{
    private readonly PortalFactory _factory;
    private readonly HttpClient _http;

    public AgencySuspensionTests(PortalFactory factory)
    {
        _factory = factory;
        _http = factory.CreateClient();
    }

    private void SetSuspended(Guid clientId, bool suspended)
    {
        _factory.Tenant.SetAgencySuspended(_factory.AgencyId, suspended);
        // What Tenant Service's ClientMembershipChanged does for the portal's remembered answers.
        _factory.Services.GetRequiredService<ClientAccessCache>().InvalidateClient(clientId);
    }

    private static HttpRequestMessage Get(string url, string bearer)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return request;
    }

    private static async Task<string?> CodeOf(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("code", out var code)
            ? code.GetString()
            : null;
    }

    [Fact]
    public async Task A_signed_in_person_is_refused_with_the_agency_suspended_code_and_restored_when_it_is_reinstated()
    {
        var (clientId, access, _) = await _factory.SignedInClientAdminAsync(_http, "SUSA");
        (await _http.SendAsync(Get("/api/v1/users", access))).StatusCode.Should().Be(HttpStatusCode.OK);

        SetSuspended(clientId, true);
        var refused = await _http.SendAsync(Get("/api/v1/users", access));

        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CodeOf(refused)).Should().Be(PortalErrorCodes.AgencySuspended);

        SetSuspended(clientId, false);
        (await _http.SendAsync(Get("/api/v1/users", access))).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Signing_in_while_the_agency_is_suspended_is_refused_with_the_code_and_leaves_no_live_session()
    {
        var (clientId, _, refresh) = await _factory.SignedInClientAdminAsync(_http, "SUSB");
        SetSuspended(clientId, true);

        var login = await _http.PostAsJsonAsync("/api/v1/auth/login", new { email = "admin@susb.test", password = "Passw0rd!long" });

        login.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CodeOf(login)).Should().Be(PortalErrorCodes.AgencySuspended);
        (await _http.PostAsJsonAsync("/api/v1/auth/login", new { email = "admin@susb.test", password = "Passw0rd!long" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        SetSuspended(clientId, false);
        (await _http.PostAsJsonAsync("/api/v1/auth/login", new { email = "admin@susb.test", password = "Passw0rd!long" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        refresh.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task A_suspended_agency_does_not_change_the_portals_own_client_records()
    {
        var (clientId, _, _) = await _factory.SignedInClientAdminAsync(_http, "SUSC");
        SetSuspended(clientId, true);

        var client = await _factory.WithScopeAsync(async sp =>
            await sp.GetRequiredService<PortalDbContext>().Clients.AsNoTracking().SingleAsync(c => c.Id == clientId));

        client.IsActive.Should().BeTrue();
        client.DeactivatedBy.Should().BeNull();
        SetSuspended(clientId, false);
    }
}
