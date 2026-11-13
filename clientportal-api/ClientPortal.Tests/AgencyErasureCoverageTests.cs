using ClientPortal.Domain.Entities;
using ClientPortal.Infrastructure;
using FluentAssertions;
using MassTransit;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Onepunch.Common.Lib.DTO;

namespace ClientPortal.Tests;

/// <summary>
/// The safety net for an operator's erasure in the portal: one row of EVERY table is seeded for two agencies (read from the EF model, on a
/// real SQLite database so the production set-based delete runs), and every row of the erased agency must go while the other's stay. If this
/// fails after you added an entity, make it inherit <see cref="BaseEntity"/> (so it carries the AgencyId the eraser deletes by).
/// </summary>
public class AgencyErasureCoverageTests : IDisposable
{
    private static readonly Guid AgencyA = Guid.NewGuid();
    private static readonly Guid AgencyB = Guid.NewGuid();

    /// <summary>MassTransit's inbox and outbox: transient, not agency data.</summary>
    private static readonly HashSet<string> MessagingTables = ["InboxState", "OutboxMessage", "OutboxState"];

    private readonly SqliteConnection _keepAlive;
    private readonly DbContextOptions<PortalDbContext> _options;
    private readonly MemoryFileStore _files = new();

    public AgencyErasureCoverageTests()
    {
        var connectionString = $"Data Source=file:{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        _keepAlive = new SqliteConnection(connectionString);
        _keepAlive.Open();
        _options = new DbContextOptionsBuilder<PortalDbContext>().UseSqlite(connectionString).Options;
        using var db = NewContext();
        db.Database.EnsureCreated();
    }

    public void Dispose() => _keepAlive.Dispose();

    private PortalDbContext NewContext() => new(_options);

    private static SeedUnit Unit(Guid agency) => new(new Dictionary<string, object> { ["AgencyId"] = agency }, new Dictionary<string, object>());

    [Fact]
    public void Every_portal_entity_carries_the_agency_it_belongs_to()
    {
        using var db = NewContext();

        var missing = db.Model.GetEntityTypes()
            .Where(t => t.GetTableName() is { } table && !MessagingTables.Contains(table))
            .Where(t => !typeof(BaseEntity).IsAssignableFrom(t.ClrType))
            .Select(t => t.ClrType.Name)
            .ToList();

        missing.Should().BeEmpty("the erasure deletes by AgencyId; an entity without it would outlive its agency");
    }

    [Fact]
    public async Task An_erasure_deletes_the_agencys_row_in_every_table_and_no_one_elses()
    {
        SeededRows rows;
        using (var db = NewContext()) rows = ModelRowSeeder.Seed(db, [Unit(AgencyA), Unit(AgencyB)], MessagingTables);
        rows.Tables.Should().HaveCountGreaterThan(25, "every portal table is seeded");

        await using (var db = NewContext())
            await new AgencyDataEraser(db, _files, NullLogger<AgencyDataEraser>.Instance).EraseAsync(AgencyA, CancellationToken.None);

        await using var check = NewContext();
        rows.Tables.Where(t => ModelRowSeeder.Exists(check, rows, t, 0)).Should().BeEmpty("nothing of an erased agency may be left");
        rows.Tables.Where(t => !ModelRowSeeder.Exists(check, rows, t, 1)).Should().BeEmpty("another agency's rows are never touched");
    }

    // ── The answer to Tenant Service ──────────────────────────────────────────

    private static readonly Guid Owner = Guid.NewGuid();
    private static readonly Guid Subscription = Guid.NewGuid();

    private async Task<(CompanyDataPurged? Message, Dictionary<string, object?> Headers)> ConsumeAsync(
        AgencyDataEraser eraser, Guid agency, CompanyPurgeStage stage)
    {
        CompanyDataPurged? published = null;
        var headers = new Dictionary<string, object?>();
        var context = new Mock<ConsumeContext<PurgeCompanyData>>();
        context.SetupGet(c => c.Message).Returns(new PurgeCompanyData
        {
            TenantId = agency, Stage = stage, OwnerUserId = Owner, SubscriptionId = Subscription,
        });
        context.SetupGet(c => c.CancellationToken).Returns(CancellationToken.None);
        context.Setup(c => c.Publish(It.IsAny<CompanyDataPurged>(), It.IsAny<IPipe<PublishContext<CompanyDataPurged>>>(), It.IsAny<CancellationToken>()))
            .Callback<CompanyDataPurged, IPipe<PublishContext<CompanyDataPurged>>, CancellationToken>((message, pipe, _) =>
            {
                published = message;
                var sendHeaders = new Mock<SendHeaders>();
                sendHeaders.Setup(h => h.Set(It.IsAny<string>(), It.IsAny<string>()))
                    .Callback<string, string>((key, value) => headers[key] = value);
                var publishContext = new Mock<PublishContext<CompanyDataPurged>>();
                publishContext.SetupGet(p => p.Headers).Returns(sendHeaders.Object);
                pipe.Send(publishContext.Object).GetAwaiter().GetResult();
            })
            .Returns(Task.CompletedTask);

        await new HrisCompanyPurgeConsumer(eraser, NullLogger<HrisCompanyPurgeConsumer>.Instance).Consume(context.Object);
        return (published, headers);
    }

    [Fact]
    public async Task An_erasure_answers_tenant_service_as_the_portal()
    {
        await using var db = NewContext();
        db.Clients.Add(new Client { AgencyId = AgencyA, Code = "C1", Name = "Client One", ExternalId = "x" });
        await db.SaveChangesAsync();

        var (answer, headers) = await ConsumeAsync(new AgencyDataEraser(db, _files, NullLogger<AgencyDataEraser>.Instance), AgencyA, CompanyPurgeStage.HardDelete);

        answer.Should().NotBeNull();
        answer!.Succeeded.Should().BeTrue(answer.Error);
        answer.TenantId.Should().Be(AgencyA);
        answer.OwnerUserId.Should().Be(Owner);
        answer.SubscriptionId.Should().Be(Subscription);
        answer.Stage.Should().Be(CompanyPurgeStage.HardDelete);
        answer.RowsDeleted.Should().Be(1);
        headers[HrisCompanyPurgeConsumer.SourceHeader].Should().Be(HrisCompanyPurgeConsumer.Source);
    }

    [Fact]
    public async Task A_failed_erasure_is_reported_not_swallowed()
    {
        await using var db = NewContext();
        var files = new Mock<ClientPortal.Core.Abstractions.IFileStore>();
        files.Setup(f => f.DeleteFolderAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("storage down"));

        var (answer, headers) = await ConsumeAsync(new AgencyDataEraser(db, files.Object, NullLogger<AgencyDataEraser>.Instance), AgencyA, CompanyPurgeStage.HardDelete);

        answer!.Succeeded.Should().BeFalse();
        answer.Error.Should().Contain("storage down");
        headers[HrisCompanyPurgeConsumer.SourceHeader].Should().Be(HrisCompanyPurgeConsumer.Source);
    }

    [Fact]
    public async Task The_yearly_purge_gets_no_answer_from_the_portal()
    {
        await using var db = NewContext();

        var (answer, _) = await ConsumeAsync(new AgencyDataEraser(db, _files, NullLogger<AgencyDataEraser>.Instance), AgencyA, CompanyPurgeStage.ArchiveAndPurge);

        answer.Should().BeNull();
    }
}
