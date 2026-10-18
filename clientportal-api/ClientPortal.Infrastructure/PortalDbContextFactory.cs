using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace ClientPortal.Infrastructure;
public sealed class PortalDbContextFactory : IDesignTimeDbContextFactory<PortalDbContext>
{
    private const string ApiUserSecretsId = "6c29cdc7-b056-47ef-ab67-941a62741858";
    private const string ApiFolder = "ClientPortal.api";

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
    private static string ApiProjectDirectory()
    {
        var currentDirectory = Directory.GetCurrentDirectory();
        var sibling = Path.GetFullPath(Path.Combine(currentDirectory, "..", ApiFolder));
        return Directory.Exists(sibling) ? sibling : currentDirectory;
    }
}
