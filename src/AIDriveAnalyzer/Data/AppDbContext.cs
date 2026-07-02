using AIDriveAnalyzer.Models;
using Microsoft.EntityFrameworkCore;

namespace AIDriveAnalyzer.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<AnalyzedFile> AnalyzedFiles => Set<AnalyzedFile>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AnalyzedFile>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.DriveFileId).IsUnique();
            entity.Property(e => e.DriveFileId).IsRequired();
            entity.Property(e => e.FileName).IsRequired();
            entity.Property(e => e.FolderName).IsRequired();
            entity.Property(e => e.FolderId).IsRequired();
            entity.Property(e => e.FileType).HasConversion<string>();
            entity.Property(e => e.Status).HasConversion<string>();
            entity.Property(e => e.CostUsd).HasPrecision(18, 6);
        });
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        ApplyTimestamps();
        return base.SaveChangesAsync(cancellationToken);
    }

    public override int SaveChanges()
    {
        ApplyTimestamps();
        return base.SaveChanges();
    }

    private void ApplyTimestamps()
    {
        var now = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries<AnalyzedFile>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.Id = Guid.NewGuid();
                entry.Entity.CreatedAt = now;
            }
            entry.Entity.UpdatedAt = now;
        }
    }
}
