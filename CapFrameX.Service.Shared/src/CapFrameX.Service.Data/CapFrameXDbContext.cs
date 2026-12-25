using CapFrameX.Service.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace CapFrameX.Service.Data;

/// <summary>
/// Entity Framework Core database context for CapFrameX.
/// Manages benchmark suites, sessions, and runs with SQLite storage.
/// </summary>
public class CapFrameXDbContext : DbContext
{
    public CapFrameXDbContext(DbContextOptions<CapFrameXDbContext> options)
        : base(options)
    {
    }

    public DbSet<Suite> Suites => Set<Suite>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<SessionRun> SessionRuns => Set<SessionRun>();
    public DbSet<CaptureFile> CaptureFiles => Set<CaptureFile>();
    public DbSet<ComparisonSet> ComparisonSets => Set<ComparisonSet>();
    public DbSet<ComparisonSetItem> ComparisonSetItems => Set<ComparisonSetItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Configure Suite
        modelBuilder.Entity<Suite>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Description).HasMaxLength(1000);
            entity.Property(e => e.Type).IsRequired();
            entity.Property(e => e.CreatedAt).IsRequired();
            entity.Property(e => e.UpdatedAt).IsRequired();

            // Index for common queries
            entity.HasIndex(e => e.Type);
            entity.HasIndex(e => e.CreatedAt);
            entity.HasIndex(e => new { e.Type, e.CreatedAt });

            // One-to-many relationship with Sessions
            entity.HasMany(e => e.Sessions)
                .WithOne(e => e.Suite)
                .HasForeignKey(e => e.SuiteId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Configure Session
        modelBuilder.Entity<Session>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Hash).HasMaxLength(100);
            entity.Property(e => e.CreatedAt).IsRequired();
            entity.Property(e => e.GameName).IsRequired().HasMaxLength(200);
            entity.Property(e => e.ProcessName).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Comment).HasMaxLength(2000);
            entity.Property(e => e.Processor).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Motherboard).HasMaxLength(200);
            entity.Property(e => e.SystemRam).HasMaxLength(100);
            entity.Property(e => e.Gpu).IsRequired().HasMaxLength(200);
            entity.Property(e => e.BaseDriverVersion).HasMaxLength(50);
            entity.Property(e => e.DriverPackage).HasMaxLength(100);
            entity.Property(e => e.GpuDriverVersion).HasMaxLength(50);
            entity.Property(e => e.Os).IsRequired().HasMaxLength(100);
            entity.Property(e => e.ApiInfo).HasMaxLength(50);
            entity.Property(e => e.PresentationMode).HasMaxLength(50);
            entity.Property(e => e.ResolutionInfo).HasMaxLength(50);

            // Indexes for REST API queries
            entity.HasIndex(e => e.GameName);
            entity.HasIndex(e => e.ProcessName);
            entity.HasIndex(e => e.CreatedAt);
            entity.HasIndex(e => e.Processor);
            entity.HasIndex(e => e.Gpu);
            entity.HasIndex(e => new { e.GameName, e.CreatedAt });
            entity.HasIndex(e => new { e.SuiteId, e.CreatedAt });

            // The indexer looks a record up by its file, and a file must not enter the index
            // twice. Filtered so the rows of self-recorded sessions, which have no file, do not
            // all collide on NULL.
            entity.HasIndex(e => e.SourceFilePath)
                .IsUnique()
                .HasFilter("\"SourceFilePath\" IS NOT NULL");
            entity.HasIndex(e => e.IndexVersion);

            // A capture is one record however it got here. Filtered, because rows written before
            // the hash was stored have none and would all collide on NULL.
            entity.HasIndex(e => e.Hash)
                .IsUnique()
                .HasFilter("\"Hash\" IS NOT NULL");

            // One-to-many relationship with SessionRuns
            entity.HasMany(e => e.Runs)
                .WithOne(e => e.Session)
                .HasForeignKey(e => e.SessionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Configure SessionRun
        modelBuilder.Entity<SessionRun>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Hash).HasMaxLength(100);
            entity.Property(e => e.CreatedAt).IsRequired();
            entity.Property(e => e.PresentMonRuntime).HasMaxLength(50);
            entity.Property(e => e.SampleTime).IsRequired();

            // JSON columns for large data arrays. Optional on purpose: a record that lives as a
            // capture file on disk is indexed, not copied, so its runs carry no frame data here.
            // Packed, so bytes. SQLite keeps bytes in a column of text as they are, and to call the columns otherwise would
            // copy the whole table: all captures there are, once more on the drive.
            entity.Property(e => e.CaptureData).HasColumnType("TEXT");
            entity.Property(e => e.SensorData).HasColumnType("TEXT");
            entity.Property(e => e.RtssFrameTimes).HasColumnType("TEXT");
            entity.Property(e => e.PmdGpuPower).HasColumnType("TEXT");
            entity.Property(e => e.PmdCpuPower).HasColumnType("TEXT");
            entity.Property(e => e.PmdSystemPower).HasColumnType("TEXT");

            // Indexes for metric queries (REST API filtering/sorting)
            entity.HasIndex(e => e.SessionId);
            entity.HasIndex(e => e.CreatedAt);
            entity.HasIndex(e => e.AverageFps);
            entity.HasIndex(e => e.P1Fps);
            entity.HasIndex(e => e.P99Fps);
            entity.HasIndex(e => new { e.SessionId, e.CreatedAt });

            // How a capture's runs are read back in the order they were recorded.
            entity.HasIndex(e => new { e.SessionId, e.RunIndex });
        });

        // Configure CaptureFile: a file that was read and that no record points at.
        modelBuilder.Entity<CaptureFile>(entity =>
        {
            entity.HasKey(e => e.Path);
            entity.HasIndex(e => e.SessionId);

            entity.HasOne(e => e.Session)
                .WithMany()
                .HasForeignKey(e => e.SessionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Configure ComparisonSet: a saved comparison of records it refers to, not owns.
        modelBuilder.Entity<ComparisonSet>(entity =>
        {
            entity.HasKey(e => e.Id);

            // Unique as the user reads it: "Driver test" and "driver test" are one name in a list.
            entity.Property(e => e.Name).IsRequired().HasMaxLength(200).UseCollation("NOCASE");
            entity.Property(e => e.Description).HasMaxLength(1000);
            entity.Property(e => e.OptionsJson).IsRequired();
            entity.Property(e => e.CreatedAt).IsRequired();
            entity.Property(e => e.UpdatedAt).IsRequired();

            entity.HasIndex(e => e.Name).IsUnique();

            entity.HasMany(e => e.Items)
                .WithOne(e => e.Set)
                .HasForeignKey(e => e.SetId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Configure ComparisonSetItem. RecordId deliberately has no foreign key to Sessions: a
        // deleted record stays in the sets that name it, reported as missing.
        modelBuilder.Entity<ComparisonSetItem>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Label).HasMaxLength(200);
            entity.Property(e => e.Caption).HasMaxLength(300);

            entity.HasIndex(e => new { e.SetId, e.Position }).IsUnique();

            // Which sets name a record.
            entity.HasIndex(e => e.RecordId);
        });
    }
}
