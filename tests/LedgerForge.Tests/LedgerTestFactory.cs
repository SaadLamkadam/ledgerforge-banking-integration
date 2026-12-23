using LedgerForge.Api.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerForge.Tests;

public sealed class LedgerTestFactory : WebApplicationFactory<Program>, IDisposable
{
    private readonly SqliteConnection? _sqliteConnection;
    private readonly string? _sqlServerCatalog;

    public bool UsingSqlServer => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LEDGERFORGE_TEST_SQLSERVER"));

    public LedgerTestFactory()
    {
        if (UsingSqlServer)
        {
            _sqlServerCatalog = $"LedgerForgeTest_{Guid.NewGuid():N}";
        }
        else
        {
            _sqliteConnection = new SqliteConnection("DataSource=:memory:");
            _sqliteConnection.Open();
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<LedgerForgeDbContext>>();
            services.RemoveAll<DbContextOptions>();
            foreach (var d in services.Where(s => s.ServiceType.FullName?.Contains("IDbContextOptionsConfiguration") == true).ToList())
            {
                services.Remove(d);
            }

            if (UsingSqlServer)
            {
                var baseConn = Environment.GetEnvironmentVariable("LEDGERFORGE_TEST_SQLSERVER")!;
                var conn = $"{baseConn.TrimEnd(';')};Database={_sqlServerCatalog};TrustServerCertificate=True;Encrypt=False";
                services.AddDbContext<LedgerForgeDbContext>(options => options.UseSqlServer(conn));
            }
            else
            {
                services.AddDbContext<LedgerForgeDbContext>(options => options.UseSqlite(_sqliteConnection!));
            }

            using var sp = services.BuildServiceProvider();
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<LedgerForgeDbContext>();
            if (UsingSqlServer)
            {
                db.Database.Migrate();
            }
            else
            {
                db.Database.EnsureCreated();
            }
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _sqliteConnection?.Dispose();
        }
    }
}
