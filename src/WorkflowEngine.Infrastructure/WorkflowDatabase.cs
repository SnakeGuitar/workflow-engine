using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace WorkflowEngine.Infrastructure;

public sealed class Account : IdentityUser
{
    public required string Role { get; set; }
}

public sealed class WorkflowDatabase(DbContextOptions<WorkflowDatabase> options)
    : IdentityUserContext<Account>(options)
{
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<StoredWorkflow>().ToTable("Workflows").Property(w => w.Diagram).HasColumnType("jsonb");
        builder.Entity<StoredWorkflow>().HasOne<Account>().WithMany().HasForeignKey(w => w.OwnerId);
        builder.Entity<StoredVersion>().ToTable("WorkflowVersions").HasKey(v => new { v.WorkflowId, v.Number });
        builder.Entity<StoredVersion>().Property(v => v.Document).HasColumnType("jsonb");
        builder.Entity<StoredVersion>().HasOne<StoredWorkflow>().WithMany().HasForeignKey(v => v.WorkflowId);
        builder.Entity<Account>().Property(a => a.Role).HasMaxLength(6);
        builder.Entity<StoredEvent>().ToTable("Events").HasKey(e => new { e.Source, e.Id });
        builder.Entity<StoredExecution>(execution =>
        {
            execution.ToTable("Executions");
            execution.HasOne<StoredVersion>().WithMany().HasForeignKey(e => new { e.WorkflowId, e.Version });
            execution.HasOne<StoredEvent>().WithMany().HasForeignKey(e => new { e.EventSource, e.EventId });
            execution.HasIndex(e => new { e.State, e.DueAt });
            execution.HasIndex(e => e.CreatedAt);
        });
        builder.Entity<StoredConnection>().ToTable("Connections").HasOne<Account>().WithMany().HasForeignKey(c => c.OwnerId);
        builder.Entity<StoredOperation>().ToTable("Operations").HasKey(o => new { o.OwnerId, o.Name, o.Number });
        builder.Entity<StoredOperation>().HasOne<Account>().WithMany().HasForeignKey(o => o.OwnerId);
        builder.Entity<StoredArtifact>().ToTable("Artifacts").HasIndex(a => new { a.ExecutionId, a.Node, a.FileName }).IsUnique();
        builder.Entity<StoredArtifact>().HasOne<StoredExecution>().WithMany().HasForeignKey(a => a.ExecutionId);
        builder.Entity<StoredStep>().ToTable("ExecutionSteps").HasOne<StoredExecution>().WithMany().HasForeignKey(s => s.ExecutionId);
        builder.Entity<StoredChange>().ToTable("ExecutionChanges").HasOne<StoredExecution>().WithMany().HasForeignKey(c => c.ExecutionId);
    }
}

public sealed class DesignFactory : IDesignTimeDbContextFactory<WorkflowDatabase>
{
    public WorkflowDatabase CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<WorkflowDatabase>()
        .UseNpgsql().Options);
}
