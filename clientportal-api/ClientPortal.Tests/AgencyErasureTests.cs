using ClientPortal.Domain.Entities;
using ClientPortal.Infrastructure;
using FluentAssertions;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Onepunch.Common.Lib.DTO;

namespace ClientPortal.Tests;

/// <summary>Two platform operators erased an agency's account: everything the portal holds for it goes, and nothing of any other agency.</summary>
public class AgencyErasureTests
{
    private static readonly Guid AgencyA = Guid.NewGuid();
    private static readonly Guid AgencyB = Guid.NewGuid();

    private readonly PortalDbContext _db = new(new DbContextOptionsBuilder<PortalDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly MemoryFileStore _files = new();

    private async Task SeedAsync(Guid agency)
    {
        var client = new Client { AgencyId = agency, Code = "C1", Name = "Client One", ExternalId = Guid.NewGuid().ToString() };
        _db.Clients.Add(client);
        _db.Sites.Add(new Site { AgencyId = agency, ClientId = client.Id, Code = "S1", Name = "Main gate" });
        _db.Notices.Add(new Notice { AgencyId = agency, Title = "Hello", Body = "Welcome", PublishAt = DateTime.UtcNow, CreatedBy = "agency" });
        await _db.SaveChangesAsync();
        await _files.SaveAsync($"{agency:N}/{client.Id:N}/invoices/inv-1.pdf", new MemoryStream([1, 2, 3]), "application/pdf");
    }

    private Task ConsumeAsync(Guid agency, CompanyPurgeStage stage)
    {
        var consumer = new HrisCompanyPurgeConsumer(
            new AgencyDataEraser(_db, _files, NullLogger<AgencyDataEraser>.Instance), NullLogger<HrisCompanyPurgeConsumer>.Instance);
        var context = new Mock<ConsumeContext<PurgeCompanyData>>();
        context.SetupGet(c => c.Message).Returns(new PurgeCompanyData { TenantId = agency, Stage = stage });
        context.SetupGet(c => c.CancellationToken).Returns(CancellationToken.None);
        return consumer.Consume(context.Object);
    }

    private async Task<int> RowsAsync(Guid agency) =>
        await _db.Clients.CountAsync(c => c.AgencyId == agency)
        + await _db.Sites.CountAsync(s => s.AgencyId == agency)
        + await _db.Notices.CountAsync(n => n.AgencyId == agency);

    [Fact]
    public async Task An_erasure_deletes_every_row_and_file_of_the_agency_and_nothing_of_another()
    {
        await SeedAsync(AgencyA);
        await SeedAsync(AgencyB);

        await ConsumeAsync(AgencyA, CompanyPurgeStage.HardDelete);

        (await RowsAsync(AgencyA)).Should().Be(0);
        _files.Files.Keys.Should().NotContain(k => k.StartsWith($"{AgencyA:N}/"));
        (await RowsAsync(AgencyB)).Should().Be(3);
        _files.Files.Keys.Should().ContainSingle(k => k.StartsWith($"{AgencyB:N}/"));
    }

    [Fact]
    public async Task The_yearly_purge_of_a_locked_account_leaves_the_portal_alone()
    {
        await SeedAsync(AgencyA);

        await ConsumeAsync(AgencyA, CompanyPurgeStage.ArchiveAndPurge);

        (await RowsAsync(AgencyA)).Should().Be(3);
        _files.Files.Should().HaveCount(1);
    }

    [Fact]
    public async Task Erasing_twice_is_harmless()
    {
        await SeedAsync(AgencyA);

        await ConsumeAsync(AgencyA, CompanyPurgeStage.HardDelete);
        await ConsumeAsync(AgencyA, CompanyPurgeStage.HardDelete);

        (await RowsAsync(AgencyA)).Should().Be(0);
    }

    [Fact]
    public async Task The_local_file_store_deletes_a_whole_agency_folder()
    {
        var root = Path.Combine(Path.GetTempPath(), $"portal-files-{Guid.NewGuid():N}");
        try
        {
            var store = new LocalFileStore(root);
            await store.SaveAsync($"{AgencyA:N}/x/a.pdf", new MemoryStream([1]), "application/pdf");
            await store.SaveAsync($"{AgencyA:N}/y/b.pdf", new MemoryStream([1]), "application/pdf");
            await store.SaveAsync($"{AgencyB:N}/x/c.pdf", new MemoryStream([1]), "application/pdf");

            (await store.DeleteFolderAsync($"{AgencyA:N}")).Should().Be(2);
            (await store.DeleteFolderAsync($"{AgencyA:N}")).Should().Be(0);
            await using (var kept = await store.OpenAsync($"{AgencyB:N}/x/c.pdf"))
                kept.Should().NotBeNull();
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
