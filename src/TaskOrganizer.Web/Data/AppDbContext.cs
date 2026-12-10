using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using TaskOrganizer.Web.Domain;

namespace TaskOrganizer.Web.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public const int HoldReasonMaxLength = 200;
    public const int ExternalUrlMaxLength = 2000;

    public DbSet<Project> Projects => Set<Project>();
    public DbSet<WorkTask> Tasks => Set<WorkTask>();
    public DbSet<TaskStatusChange> TaskStatusChanges => Set<TaskStatusChange>();
    public DbSet<TaskFieldChange> TaskFieldChanges => Set<TaskFieldChange>();
    public DbSet<HoldReasonSuggestion> HoldReasonSuggestions => Set<HoldReasonSuggestion>();
    public DbSet<JiraProjectMapping> JiraProjectMappings => Set<JiraProjectMapping>();
    public DbSet<DayPlan> DayPlans => Set<DayPlan>();
    public DbSet<DayPlanFocusProject> DayPlanFocusProjects => Set<DayPlanFocusProject>();
    public DbSet<TimeEntry> TimeEntries => Set<TimeEntry>();
    public DbSet<AppSettings> Settings => Set<AppSettings>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Project>(entity =>
        {
            entity.Property(p => p.Name).HasMaxLength(100).UseCollation("NOCASE");
            entity.HasIndex(p => p.Name).IsUnique();
        });

        modelBuilder.Entity<WorkTask>(entity =>
        {
            entity.ToTable("Tasks");
            entity.Property(t => t.Title).HasMaxLength(1000);
            entity.Property(t => t.HoldReason).HasMaxLength(HoldReasonMaxLength);
            entity.Property(t => t.ExternalUrl).HasMaxLength(ExternalUrlMaxLength);
            // Enums are stored as text so the table can be read and queried by hand.
            entity.Property(t => t.Priority).HasConversion<string>().HasMaxLength(20);
            entity.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(t => t.Source).HasConversion<string>().HasMaxLength(20);
            entity.Property(t => t.Lane).HasConversion<string>().HasMaxLength(20);
            entity.HasOne(t => t.Project).WithMany().HasForeignKey(t => t.ProjectId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(t => t.ImportKey).IsUnique();
            entity.HasIndex(t => t.Status);
        });

        modelBuilder.Entity<TaskStatusChange>(entity =>
        {
            entity.Property(c => c.FromStatus).HasConversion<string>().HasMaxLength(20);
            entity.Property(c => c.ToStatus).HasConversion<string>().HasMaxLength(20);
            entity.Property(c => c.Note).HasMaxLength(HoldReasonMaxLength);
            entity.HasOne(c => c.WorkTask).WithMany().HasForeignKey(c => c.WorkTaskId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TaskFieldChange>(entity =>
        {
            entity.Property(c => c.Field).HasConversion<string>().HasMaxLength(20);
            entity.Property(c => c.OldValue).HasMaxLength(50);
            entity.Property(c => c.NewValue).HasMaxLength(50);
            entity.HasOne(c => c.WorkTask).WithMany().HasForeignKey(c => c.WorkTaskId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<HoldReasonSuggestion>(entity =>
        {
            entity.Property(r => r.Text).HasMaxLength(HoldReasonMaxLength).UseCollation("NOCASE");
            entity.HasIndex(r => r.Text).IsUnique();
            entity.HasData(
                new HoldReasonSuggestion { Id = 1, Text = "NEEDS TESTING" },
                new HoldReasonSuggestion { Id = 2, Text = "COMMENTS POSTED" },
                new HoldReasonSuggestion { Id = 3, Text = "AWAITING FEEDBACK" });
        });

        modelBuilder.Entity<JiraProjectMapping>(entity =>
        {
            entity.Property(m => m.Prefix).HasMaxLength(20).UseCollation("NOCASE");
            entity.HasIndex(m => m.Prefix).IsUnique();
            entity.HasOne(m => m.Project).WithMany().HasForeignKey(m => m.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DayPlan>(entity =>
        {
            entity.HasIndex(p => p.Date);
            entity.HasMany(p => p.FocusProjects).WithOne(f => f.DayPlan).HasForeignKey(f => f.DayPlanId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DayPlanFocusProject>(entity =>
        {
            entity.HasOne(f => f.Project).WithMany().HasForeignKey(f => f.ProjectId).OnDelete(DeleteBehavior.Restrict);
        });

        // The "only one open entry" rule is a unique index added by raw SQL in the
        // TaskFieldHistoryAndSingleOpenEntry migration; EF cannot describe an index on a constant expression.
        modelBuilder.Entity<TimeEntry>(entity =>
        {
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
            entity.HasIndex(e => e.Date);
        });

        modelBuilder.Entity<AppSettings>(entity =>
        {
            entity.Property(x => x.JiraSiteUrl).HasMaxLength(ExternalUrlMaxLength);
            entity.Property(x => x.JiraEmail).HasMaxLength(320);
            entity.Property(x => x.AzureDevOpsOrganizationUrl).HasMaxLength(ExternalUrlMaxLength);
            entity.Property(x => x.AzureDevOpsProject).HasMaxLength(200);
            entity.Property(x => x.PullRequestDefaultPriority).HasConversion<string>().HasMaxLength(20);
            entity.Property(s => s.Id).ValueGeneratedNever();
            entity.HasData(new AppSettings());
        });

        MarkDateTimesAsUtc(modelBuilder);
    }

    /// <summary>SQLite returns DateTime values with an unspecified kind; every DateTime in this model is UTC.</summary>
    private static void MarkDateTimesAsUtc(ModelBuilder modelBuilder)
    {
        ValueConverter<DateTime, DateTime> utcConverter = new(
            value => value,
            value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        ValueConverter<DateTime?, DateTime?> nullableUtcConverter = new(
            value => value,
            value => value.HasValue ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : value);

        foreach (IMutableEntityType entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (IMutableProperty property in entityType.GetProperties())
            {
                if (property.ClrType == typeof(DateTime))
                {
                    property.SetValueConverter(utcConverter);
                }
                else if (property.ClrType == typeof(DateTime?))
                {
                    property.SetValueConverter(nullableUtcConverter);
                }
            }
        }
    }
}
