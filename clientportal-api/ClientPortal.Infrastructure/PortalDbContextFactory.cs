using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ClientPortal.Infrastructure;

/// <summary>
/// Lets <c>dotnet ef</c> build the context when this project is the startup project (no Program.cs, no appsettings).
/// Never connects: the server version is fixed so migrations can be scaffolded offline.
/// Set PORTAL_CONNECTION to point <c>dotnet ef database update</c> at a real database.
/// </summary>
public sealed class PortalDbContextFactory : IDesignTimeDbContextFactory<PortalDbContext>
{
    public PortalDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("PORTAL_CONNECTION")
                         ?? "Server=localhost;Database=clientportal;User=root;Password=;";
        var options = new DbContextOptionsBuilder<PortalDbContext>()
            .UseMySql(connection, new MySqlServerVersion(new Version(8, 0, 36)))
            .Options;
        return new PortalDbContext(options);
    }
}
