using Microsoft.EntityFrameworkCore;

namespace Resrcify.SharedKernel.Sagas.Storage;

/// <summary>
/// The saga tables: <c>SagaInstances</c>, and <c>SagaCorrelations</c>, <c>SagaTimeouts</c>, <c>SagaTransitions</c> and
/// <c>SagaRequests</c>, each deleted with its saga. Each saga's data is a table of the service's
/// (<c>SagaDataConfiguration&lt;TData&gt;</c>).
/// </summary>
internal static class SagaModelConfiguration
{
    public static void Apply(ModelBuilder modelBuilder, string? schema)
    {
        modelBuilder.Entity<SagaInstance>(instance =>
        {
            instance.ToTable("SagaInstances", schema);
            instance.HasKey(saga => saga.Id);
            instance.Property(saga => saga.Id).ValueGeneratedNever();
            instance.Property(saga => saga.SagaType).HasMaxLength(200).IsRequired();
            instance.Property(saga => saga.State).HasMaxLength(100).IsRequired();
            instance.Property(saga => saga.Revision).IsConcurrencyToken();
            // The monitor's counts and stuck sagas: the unfinished ones by type and last save.
            instance.HasIndex(saga => new { saga.SagaType, saga.IsFinished, saga.UpdatedOnUtc });
            // The retention's sweep.
            instance.HasIndex(saga => saga.FinishedOnUtc);
        });

        modelBuilder.Entity<SagaCorrelation>(correlation =>
        {
            correlation.ToTable("SagaCorrelations", schema);
            correlation.HasKey(entry => new { entry.SagaType, entry.Property, entry.Value });
            correlation.Property(entry => entry.SagaType).HasMaxLength(200);
            correlation.Property(entry => entry.Property).HasMaxLength(100);
            correlation.Property(entry => entry.Value).HasMaxLength(400);
            correlation.HasIndex(entry => entry.SagaId);
            correlation.HasOne<SagaInstance>()
                .WithMany()
                .HasForeignKey(entry => entry.SagaId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SagaTimeout>(timeout =>
        {
            timeout.ToTable("SagaTimeouts", schema);
            timeout.HasKey(entry => new { entry.SagaId, entry.Name });
            timeout.Property(entry => entry.Name).HasMaxLength(200);
            // The monitor's lost timeouts: those due long ago.
            timeout.HasIndex(entry => entry.DueOnUtc);
            timeout.HasOne<SagaInstance>()
                .WithMany()
                .HasForeignKey(entry => entry.SagaId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<SagaTransition>(transition =>
        {
            transition.ToTable("SagaTransitions", schema);
            transition.HasKey(entry => entry.Id);
            transition.Property(entry => entry.Id).ValueGeneratedOnAdd();
            transition.Property(entry => entry.SagaType).HasMaxLength(200).IsRequired();
            transition.Property(entry => entry.FromState).HasMaxLength(100);
            transition.Property(entry => entry.ToState).HasMaxLength(100).IsRequired();
            transition.Property(entry => entry.Message).HasMaxLength(200).IsRequired();
            transition.HasIndex(entry => new { entry.SagaId, entry.OccurredOnUtc });
            transition.HasOne<SagaInstance>()
                .WithMany()
                .HasForeignKey(entry => entry.SagaId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SagaRequest>(request =>
        {
            request.ToTable("SagaRequests", schema);
            request.HasKey(entry => new { entry.SagaId, entry.Kind, entry.ItemKey });
            request.Property(entry => entry.Kind).HasMaxLength(200);
            request.Property(entry => entry.ItemKey).HasMaxLength(400);
            // In flight and expired: a saga's requests of a kind by deadline.
            request.HasIndex(entry => new { entry.SagaId, entry.Kind, entry.DeadlineOnUtc });
            request.HasOne<SagaInstance>()
                .WithMany()
                .HasForeignKey(entry => entry.SagaId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
