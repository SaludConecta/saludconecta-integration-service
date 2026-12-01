using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using SaludConecta.Integration.Application.Abstractions;
using SaludConecta.Integration.Domain.Documents;
using SaludConecta.Integration.Domain.Resources;
using SaludConecta.Integration.Domain.Runs;
using SaludConecta.Integration.Domain.Sources;
using SaludConecta.Integration.Domain.Sync;

namespace SaludConecta.Integration.Infrastructure.Persistence;

public sealed class IntegrationDbContext(DbContextOptions<IntegrationDbContext> options, INetworkContext network) : DbContext(options)
{
    public const string NetworkIdProperty = "NetworkId";

    private readonly string _networkId = network.NetworkId;

    public DbSet<IntegrationRun> IntegrationRuns => Set<IntegrationRun>();
    public DbSet<SourceResult> SourceResults => Set<SourceResult>();
    public DbSet<IntegratedResource> IntegratedResources => Set<IntegratedResource>();
    public DbSet<ClinicalSource> ClinicalSources => Set<ClinicalSource>();
    public DbSet<DocumentContent> DocumentContents => Set<DocumentContent>();
    public DbSet<SyncSubscription> SyncSubscriptions => Set<SyncSubscription>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();

    public string NetworkId => _networkId;

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // PostgreSQL timestamptz only accepts UTC offsets.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcDateTimeOffsetConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IntegrationDbContext).Assembly);

        modelBuilder.Entity<IntegrationRun>().HasQueryFilter(run => run.NetworkId == _networkId);
        modelBuilder.Entity<SourceResult>().HasQueryFilter(result => EF.Property<string>(result, NetworkIdProperty) == _networkId);
        modelBuilder.Entity<IntegratedResource>().HasQueryFilter(resource => resource.NetworkId == _networkId);
        modelBuilder.Entity<ClinicalSource>().HasQueryFilter(source => source.NetworkId == _networkId);
        modelBuilder.Entity<DocumentContent>().HasQueryFilter(document => document.NetworkId == _networkId);
        modelBuilder.Entity<SyncSubscription>().HasQueryFilter(subscription => subscription.NetworkId == _networkId);
        modelBuilder.Entity<OutboxMessage>().HasQueryFilter(message => message.NetworkId == _networkId);
        modelBuilder.Entity<InboxMessage>().HasQueryFilter(message => message.NetworkId == _networkId);

        ApplySnakeCaseNames(modelBuilder);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var entry in ChangeTracker.Entries<SourceResult>().Where(entry => entry.State == EntityState.Added))
        {
            entry.Property(NetworkIdProperty).CurrentValue = _networkId;
        }

        return base.SaveChangesAsync(cancellationToken);
    }

    private static void ApplySnakeCaseNames(ModelBuilder modelBuilder)
    {
        // Owned types share the owner's table and have explicit column names.
        foreach (var entity in modelBuilder.Model.GetEntityTypes().Where(entity => !entity.IsOwned()))
        {
            if (entity.GetTableName() is { } tableName)
            {
                entity.SetTableName(ToSnakeCase(tableName));
            }

            foreach (var property in entity.GetProperties())
            {
                if (property.GetColumnName() is { } columnName && !columnName.Contains('_', StringComparison.Ordinal))
                {
                    property.SetColumnName(ToSnakeCase(columnName));
                }
            }

            foreach (var key in entity.GetKeys())
            {
                key.SetName(ToSnakeCase(key.GetName()!));
            }

            foreach (var foreignKey in entity.GetForeignKeys())
            {
                foreignKey.SetConstraintName(ToSnakeCase(foreignKey.GetConstraintName()!));
            }

            foreach (var index in entity.GetIndexes())
            {
                index.SetDatabaseName(ToSnakeCase(index.GetDatabaseName()!));
            }
        }
    }

    public static string ToSnakeCase(string name)
    {
        var builder = new StringBuilder(name.Length + 8);
        for (var index = 0; index < name.Length; index++)
        {
            var character = name[index];
            if (char.IsUpper(character))
            {
                if (index > 0 && name[index - 1] != '_' && (char.IsLower(name[index - 1]) || (index + 1 < name.Length && char.IsLower(name[index + 1]))))
                {
                    builder.Append('_');
                }

                builder.Append(char.ToLowerInvariant(character));
            }
            else
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    private sealed class UtcDateTimeOffsetConverter() : ValueConverter<DateTimeOffset, DateTimeOffset>(
        value => value.ToUniversalTime(),
        value => value.ToUniversalTime());
}
