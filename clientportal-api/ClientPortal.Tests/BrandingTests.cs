using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Services;
using ClientPortal.Core.Services.Dtr;
using ClientPortal.Core.Services.Operations;
using ClientPortal.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ClientPortal.Tests;

/// <summary>The agency's name and logo, sent by HRIS and shown to its clients.</summary>
public class BrandingTests : IClassFixture<PortalFactory>
{
    // A real (1x1) PNG, a JPEG header and a WebP header: enough for the byte check.
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46];
    private static readonly byte[] Webp = [.. "RIFF"u8.ToArray(), 0, 0, 0, 0, .. "WEBPVP8 "u8.ToArray()];

    private readonly PortalFactory _factory;
    private readonly HttpClient _http;

    public BrandingTests(PortalFactory factory)
    {
        _factory = factory;
        _http = factory.CreateClient();
    }

    private static PortalDbContext NewDb() =>
        new(new DbContextOptionsBuilder<PortalDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static IngestContext Ctx(Guid agency) => new(agency, Guid.NewGuid(), "HRIS");

    // ── Service ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Saves_the_name_and_logo_and_bumps_the_version_only_when_something_changed()
    {
        await using var db = NewDb();
        var service = new BrandingService(db, TimeProvider.System);
        var agency = Guid.NewGuid();

        (await service.UpsertAsync(Ctx(agency), [new("  Acme Security  ", Convert.ToBase64String(Png))])).Accepted.Should().Be(1);
        var first = await service.GetAsync(agency);
        first.Should().BeEquivalentTo(new BrandingDto(agency, "Acme Security", true, 1));

        await service.UpsertAsync(Ctx(agency), [new("Acme Security", Convert.ToBase64String(Png))]);
        (await service.GetAsync(agency))!.Version.Should().Be(1);

        await service.UpsertAsync(Ctx(agency), [new("Acme Guards", Convert.ToBase64String(Png))]);
        (await service.GetAsync(agency))!.Should().BeEquivalentTo(new BrandingDto(agency, "Acme Guards", true, 2));
    }

    [Fact]
    public async Task A_row_with_no_logo_removes_it()
    {
        await using var db = NewDb();
        var service = new BrandingService(db, TimeProvider.System);
        var agency = Guid.NewGuid();
        await service.UpsertAsync(Ctx(agency), [new("Acme", Convert.ToBase64String(Png))]);

        await service.UpsertAsync(Ctx(agency), [new("Acme", null)]);

        (await service.GetAsync(agency))!.HasLogo.Should().BeFalse();
        (await service.GetLogoAsync(agency)).Should().BeNull();
    }

    [Theory]
    [InlineData("png")]
    [InlineData("jpeg")]
    [InlineData("webp")]
    public async Task Keeps_the_type_the_bytes_say_not_the_one_claimed(string kind)
    {
        await using var db = NewDb();
        var service = new BrandingService(db, TimeProvider.System);
        var agency = Guid.NewGuid();
        var bytes = kind switch { "png" => Png, "jpeg" => Jpeg, _ => Webp };

        await service.UpsertAsync(Ctx(agency), [new("Acme", Convert.ToBase64String(bytes))]);

        (await service.GetLogoAsync(agency))!.ContentType.Should().Be($"image/{kind}");
    }

    [Fact]
    public async Task Refuses_svg_text_empty_names_and_oversized_logos_and_saves_nothing()
    {
        await using var db = NewDb();
        var service = new BrandingService(db, TimeProvider.System);
        var agency = Guid.NewGuid();
        var svg = Convert.ToBase64String("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>"u8.ToArray());
        var huge = Convert.ToBase64String([.. Png, .. new byte[BrandingService.MaxLogoBytes]]);

        (await service.UpsertAsync(Ctx(agency), [new("Acme", svg)])).Rejected.Should().Be(1);
        (await service.UpsertAsync(Ctx(agency), [new("Acme", "not base64!!")])).Rejected.Should().Be(1);
        (await service.UpsertAsync(Ctx(agency), [new("Acme", huge)])).Rejected.Should().Be(1);
        (await service.UpsertAsync(Ctx(agency), [new("   ", null)])).Rejected.Should().Be(1);
        (await service.UpsertAsync(Ctx(agency), [new(new string('x', BrandingService.MaxNameLength + 1), null)])).Rejected.Should().Be(1);

        (await service.GetAsync(agency)).Should().BeNull();
    }

    [Fact]
    public async Task One_agency_never_sees_or_overwrites_anothers_brand()
    {
        await using var db = NewDb();
        var service = new BrandingService(db, TimeProvider.System);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();

        await service.UpsertAsync(Ctx(a), [new("Alpha", Convert.ToBase64String(Png))]);
        await service.UpsertAsync(Ctx(b), [new("Beta", null)]);

        (await service.GetAsync(a))!.Name.Should().Be("Alpha");
        (await service.GetAsync(b))!.Name.Should().Be("Beta");
        (await service.GetLogoAsync(b)).Should().BeNull();
    }

    // ── Over HTTP ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task HRIS_pushes_the_brand_and_it_is_readable_by_the_agency_id_and_by_the_signed_in_client()
    {
        var created = await _factory.WithScopeAsync(sp => sp.GetRequiredService<IIntegrationSourceService>().CreateAsync(_factory.AgencyActor, new CreateSourceRequest("HRIS")));
        var push = new HttpRequestMessage(HttpMethod.Put, "/api/v1/ingest/branding")
        {
            Content = JsonContent.Create(new[] { new { name = "Acme Security", logoBase64 = Convert.ToBase64String(Png) } }),
        };
        push.Headers.Add("X-Api-Key", created.ApiKey);
        (await _http.SendAsync(push)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Anyone may read an agency's brand by its id (the sign-in page has no session yet)...
        var info = await _http.GetFromJsonAsync<JsonElement>($"/api/v1/branding/{_factory.AgencyId}");
        info.GetProperty("data").GetProperty("name").GetString().Should().Be("Acme Security");
        var logo = await _http.GetAsync($"/api/v1/branding/{_factory.AgencyId}/logo");
        logo.StatusCode.Should().Be(HttpStatusCode.OK);
        logo.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        (await logo.Content.ReadAsByteArrayAsync()).Should().Equal(Png);

        // ...and a signed-in client reads their own agency's without knowing the id.
        var (_, access, _) = await _factory.SignedInClientAdminAsync(_http, "BRND");
        var current = new HttpRequestMessage(HttpMethod.Get, "/api/v1/branding/current");
        current.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        var mine = await _http.SendAsync(current);
        mine.StatusCode.Should().Be(HttpStatusCode.OK);
        (await mine.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("agencyId").GetGuid().Should().Be(_factory.AgencyId);
    }

    [Fact]
    public async Task Pushing_a_brand_needs_an_api_key_and_an_unknown_agency_has_none()
    {
        var anonymous = new HttpRequestMessage(HttpMethod.Put, "/api/v1/ingest/branding") { Content = JsonContent.Create(new[] { new { name = "X" } }) };
        (await _http.SendAsync(anonymous)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await _http.GetAsync($"/api/v1/branding/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _http.GetAsync($"/api/v1/branding/{Guid.NewGuid()}/logo")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
