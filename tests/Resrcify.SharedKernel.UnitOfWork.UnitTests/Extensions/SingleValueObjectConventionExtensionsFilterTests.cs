using System;
using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Resrcify.SharedKernel.UnitOfWork.Converters;
using Resrcify.SharedKernel.UnitOfWork.Extensions;
using Resrcify.SharedKernel.UnitOfWork.UnitTests.Models;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.UnitOfWork.UnitTests.Extensions;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class SingleValueObjectConventionExtensionsFilterTests
{
    [Fact]
    public void AddSingleValueObjectConversions_WithAFilter_ConvertsTheTypesItAccepts()
    {
        using var context = new AcceptingContext(Options<AcceptingContext>());

        context.Model
            .FindEntityType(typeof(FilteredVoEntity))!
            .FindProperty(nameof(FilteredVoEntity.Id))!
            .GetValueConverter()
            .ShouldBeOfType<SingleValueObjectConverter<PlayerId, string>>();
    }

    [Fact]
    public void AddSingleValueObjectConversions_WithAFilter_LeavesOutTheTypesItRefuses()
    {
        using var context = new RefusingContext(Options<RefusingContext>());

        // Without its conversion, PlayerId is no key EF can map.
        Should.Throw<InvalidOperationException>(() => context.Model);
    }

    private static DbContextOptions<TContext> Options<TContext>()
        where TContext : DbContext
        => new DbContextOptionsBuilder<TContext>().UseSqlite("DataSource=:memory:").Options;

    private sealed class AcceptingContext(DbContextOptions<AcceptingContext> options)
        : DbContext(options)
    {
        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
            => configurationBuilder.AddSingleValueObjectConversions(type => type == typeof(PlayerId), typeof(PlayerId).Assembly);

        protected override void OnModelCreating(ModelBuilder modelBuilder)
            => modelBuilder.Entity<FilteredVoEntity>(entity => entity.HasKey(x => x.Id));
    }

    private sealed class RefusingContext(DbContextOptions<RefusingContext> options)
        : DbContext(options)
    {
        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
            => configurationBuilder.AddSingleValueObjectConversions(type => type != typeof(PlayerId), typeof(PlayerId).Assembly);

        protected override void OnModelCreating(ModelBuilder modelBuilder)
            => modelBuilder.Entity<FilteredVoEntity>(entity => entity.HasKey(x => x.Id));
    }

    private sealed class FilteredVoEntity
    {
        public PlayerId Id { get; set; } = default!;
    }
}
