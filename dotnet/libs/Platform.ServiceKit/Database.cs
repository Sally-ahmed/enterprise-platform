using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Platform.Clients;

namespace Platform.ServiceKit;

/// <summary>
/// Base for every service database. Keeps one model working on Oracle and SQL Server:
/// UPPER_SNAKE_CASE names (no quoting needed in SQL tools), UTC dates, enums stored as text.
/// Give every string that is a key, indexed or sorted a [MaxLength]; the rest become CLOB / nvarchar(max).
/// </summary>
public abstract partial class PlatformDbContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcConverter>();

    protected sealed override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OutboxMessage>().HasIndex(x => new { x.State, x.NextAttemptAt });
        Configure(modelBuilder);

        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            entity.SetTableName(Snake(entity.ClrType.Name));
            foreach (var p in entity.GetProperties())
            {
                p.SetColumnName(Snake(p.Name));
                // Oracle's default for unlimited text is NVARCHAR2(2000), which rejects anything longer.
                if (p.ClrType == typeof(string) && p.GetMaxLength() is null && Database.IsOracle()) p.SetColumnType("NCLOB");
                var type = Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType;
                if (type.IsEnum)
                {
                    p.SetProviderClrType(typeof(string));
                    p.SetMaxLength(30);
                }
            }
            foreach (var k in entity.GetKeys()) k.SetName($"PK_{entity.GetTableName()}");
            foreach (var i in entity.GetIndexes())
                i.SetDatabaseName($"IX_{entity.GetTableName()}_{string.Join('_', i.Properties.Select(p => Snake(p.Name)))}");
            foreach (var f in entity.GetForeignKeys())
                f.SetConstraintName($"FK_{entity.GetTableName()}_{Snake(f.PrincipalEntityType.ClrType.Name)}");
        }
    }

    protected virtual void Configure(ModelBuilder b) { }

    private static string Snake(string s) => Boundary().Replace(s, "_").ToUpperInvariant();
    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])")] private static partial Regex Boundary();

    private sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : v,
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}

public enum OutboxState { Pending, Done, Dead }

/// <summary>Work for another service, saved in the same transaction as the change that caused it.</summary>
public class OutboxMessage
{
    public Guid Id { get; set; }
    [MaxLength(40)] public string Kind { get; set; } = "";
    public string Payload { get; set; } = "";
    public OutboxState State { get; set; }
    public int Attempts { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime NextAttemptAt { get; set; }
    [MaxLength(1000)] public string? LastError { get; set; }
}

public static class DatabaseExtensions
{
    internal static void AddPlatformDatabase<TDb>(this IHostApplicationBuilder builder) where TDb : PlatformDbContext
    {
        var config = builder.Configuration;
        var provider = config["Database:Provider"];
        var cs = config["Database:ConnectionString"] ?? throw new InvalidOperationException("Missing setting Database:ConnectionString.");
        builder.Services.AddDbContext<TDb>(o =>
        {
            switch (provider)
            {
                case "Oracle":
                    o.UseOracle(cs, x => x.UseOracleSQLCompatibility(config["Database:OracleVersion"] switch
                    {
                        "23" => OracleSQLCompatibility.DatabaseVersion23,
                        "21" => OracleSQLCompatibility.DatabaseVersion21,
                        null or "19" => OracleSQLCompatibility.DatabaseVersion19,
                        var v => throw new InvalidOperationException($"Database:OracleVersion '{v}' is not supported; use 19, 21 or 23."),
                    }));
                    break;
                case "SqlServer":
                    o.UseSqlServer(cs);
                    break;
                case "Sqlite" when builder.Environment.IsDevelopment():
                    o.UseSqlite(cs);
                    break;
                default:
                    throw new InvalidOperationException("Set Database:Provider to Oracle or SqlServer (Sqlite is for local development only).");
            }
        });
    }

    public static async Task<PagedResult<T>> ToPagedAsync<T>(this IQueryable<T> query, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var total = await query.CountAsync(ct);
        var items = total == 0 ? [] : await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new(items, total, page, pageSize);
    }
}
