using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SaludConecta.Integration.Domain.Runs;

namespace SaludConecta.Integration.Infrastructure.Persistence.Configurations;

internal sealed class IntegrationRunConfiguration : IEntityTypeConfiguration<IntegrationRun>
{
    public const string RunningRunIndex = "ux_integration_runs_running_patient";

    public void Configure(EntityTypeBuilder<IntegrationRun> builder)
    {
        builder.HasKey(run => run.Id);
        builder.Property(run => run.Id).ValueGeneratedNever();
        builder.Property(run => run.NetworkId).HasMaxLength(64).IsRequired();
        builder.Property(run => run.Trigger).HasConversion<string>().HasMaxLength(32);
        builder.Property(run => run.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(run => run.Coverage).HasConversion<string>().HasMaxLength(16);
        builder.Property(run => run.CorrelationId).HasMaxLength(128);
        builder.Property(run => run.FailureReason).HasMaxLength(64);

        builder.HasMany(run => run.SourceResults)
            .WithOne()
            .HasForeignKey(result => result.RunId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(run => run.SourceResults).HasField("_sourceResults").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

        // Only one RUNNING run per patient (409 on POST, skipped preload otherwise).
        builder.HasIndex(run => new { run.NetworkId, run.PatientId })
            .HasDatabaseName(RunningRunIndex)
            .IsUnique()
            .HasFilter("status = 'Running'");
        builder.HasIndex(run => new { run.PatientId, run.StartedAt });
    }
}

internal sealed class SourceResultConfiguration : IEntityTypeConfiguration<SourceResult>
{
    public void Configure(EntityTypeBuilder<SourceResult> builder)
    {
        builder.HasKey(result => result.Id);
        builder.Property(result => result.Id).ValueGeneratedNever();
        builder.Property<string>(IntegrationDbContext.NetworkIdProperty).HasMaxLength(64).IsRequired();
        builder.Property(result => result.SourceId).HasMaxLength(64).IsRequired();
        builder.Property(result => result.SourceName).HasMaxLength(200).IsRequired();
        builder.Property(result => result.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(result => result.ErrorCode).HasMaxLength(64);
        builder.HasIndex(result => new { result.SourceId, result.Status });
    }
}
