using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace ClientPortal.Infrastructure;

/// <summary>
/// Lets <c>dotnet ef</c> build the context when this project is the startup project (no Program.cs, no appsettings).
/// Never connects: the server version is fixed so migrations can be scaffolded offline.
/// Set PORTAL_CONNECTION to point <c>dotnet ef database update</c> at a real database.
/// </summary>
public sealed class PortalDbContextFactory : IDesignTimeDbContextFactory<PortalDbContext>
{
    // ClientPortal.Api.csproj's <UserSecretsId>. Infrastructure can't reference the API project
    // (the API references Infrastructure), so its secrets are loaded by id.
    private const string ApiUserSecretsId = "6c29cdc7-b056-47ef-ab67-941a62741858";
    private const string ApiFolder = "ClientPortal.Api";

    public PortalDbContext CreateDbContext(string[] args)
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(ApiProjectDirectory())
            .AddJsonFile("appsettings.Development.json", optional: true)
            .AddUserSecrets(ApiUserSecretsId)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = configuration.GetConnectionString("PortalConnection");
        if (string.IsNullOrEmpty(connectionString))
        {
            throw new InvalidOperationException(
                "Could not find 'PortalConnection'. Set it in ClientPortal.Api/appsettings.Development.json, the API's " +
                "user secrets (ConnectionStrings:PortalConnection) or the ConnectionStrings__PortalConnection env var.");
        }

        var optionsBuilder = new DbContextOptionsBuilder<PortalDbContext>();
        var serverVersion = new MySqlServerVersion(new Version(8, 4, 8));
        optionsBuilder.UseMySql(connectionString, serverVersion);
        return new PortalDbContext(optionsBuilder.Options);
    }

    // The EF tools run from this project's or the API project's directory; either way the API's
    // settings sit in the sibling API folder.
    private static string ApiProjectDirectory()
    {
        var currentDirectory = Directory.GetCurrentDirectory();
        var sibling = Path.GetFullPath(Path.Combine(currentDirectory, "..", ApiFolder));
        return Directory.Exists(sibling) ? sibling : currentDirectory;
    }
}
