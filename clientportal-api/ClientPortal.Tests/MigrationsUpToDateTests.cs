using ClientPortal.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Tests;

/// <summary>
/// A table or field change must ship with its migration: until it does, the live database doesn't have it, and an operator's erasure (which
/// deletes from every table the model knows) fails on the missing table and leaves the rest of the agency's data behind. Built the way the EF
/// tools build the context (MySQL 8.4); no database is contacted.
/// </summary>
public class MigrationsUpToDateTests
{
    [Fact]
    public void The_portal_model_has_no_changes_without_a_migration()
    {
        var options = new DbContextOptionsBuilder<PortalDbContext>()
            .UseMySql("server=localhost;port=1;database=none;user=none;pwd=none", new MySqlServerVersion(new Version(8, 4, 8)))
            .Options;
        using var db = new PortalDbContext(options);

        db.Database.HasPendingModelChanges().Should().BeFalse(
            "the PortalDbContext model changed without a migration -- add one (dotnet ef migrations add) before it ships");
    }
}
