using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Resrcify.SharedKernel.UnitOfWork.Converters;
using Resrcify.SharedKernel.UnitOfWork.Extensions;
using Resrcify.SharedKernel.UnitOfWork.UnitTests.Models;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.UnitOfWork.UnitTests.Extensions;

/// <summary>
/// A single-value value object written as a <c>readonly record struct</c> gets the convention's conversion like a
/// class does: on a key, a required property, a nullable property (<c>TSelf?</c>) and a foreign key, with the model,
/// the rows and the change tracking of the hand-written conversions.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class SingleValueObjectConventionExtensionsStructTests
    : IAsyncLifetime,
    IDisposable
{
    private static readonly StructTicketId FirstId = StructTicketId.Create(new Guid("6f1c2a52-6a3e-4c1e-9d0e-1a2b3c4d5e6f")).Value;
    private static readonly StructTicketId SecondId = StructTicketId.Create(new Guid("0b9a8c7d-1e2f-4a3b-8c5d-6e7f8a9b0c1d")).Value;

    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public async ValueTask InitializeAsync()
    {
        await _connection.OpenAsync();
        await using var context = new StructConventionDbContext(Sqlite<StructConventionDbContext>());
        await context.Database.EnsureCreatedAsync();
        context.Tickets.Add(new StructVoTicket(FirstId, StructCode.Create("C1").Value, StructLevel.Create(85).Value));
        context.Tickets.Add(new StructVoTicket(SecondId, StructCode.Create("C2").Value, StructLevel.Create(40).Value)
        {
            FormerLevel = StructLevel.Create(39).Value,
            Alias = StructCode.Create("CALIAS").Value,
            ParentId = FirstId,
        });
        await context.SaveChangesAsync();
    }

    public ValueTask DisposeAsync()
        => ValueTask.CompletedTask;

    public void Dispose()
        => _connection.Dispose();

    [Theory]
    [InlineData(nameof(StructVoTicket.Id), typeof(SingleValueObjectConverter<StructTicketId, Guid>))]
    [InlineData(nameof(StructVoTicket.Code), typeof(SingleValueObjectConverter<StructCode, string>))]
    [InlineData(nameof(StructVoTicket.Level), typeof(SingleValueObjectConverter<StructLevel, int>))]
    [InlineData(nameof(StructVoTicket.FormerLevel), typeof(SingleValueObjectConverter<StructLevel, int>))]
    [InlineData(nameof(StructVoTicket.Alias), typeof(SingleValueObjectConverter<StructCode, string>))]
    [InlineData(nameof(StructVoTicket.ParentId), typeof(SingleValueObjectConverter<StructTicketId, Guid>))]
    public void AddSingleValueObjectConversions_ShouldConvertAStructProperty_NullableOrNot(
        string property,
        Type converter)
    {
        using var context = new StructConventionDbContext(Sqlite<StructConventionDbContext>());

        context.Model
            .FindEntityType(typeof(StructVoTicket))!
            .FindProperty(property)!
            .GetValueConverter()
            .ShouldBeOfType(converter);
    }

    [Theory]
    [InlineData(nameof(StructVoTicket.FormerLevel))]
    [InlineData(nameof(StructVoTicket.Alias))]
    [InlineData(nameof(StructVoTicket.ParentId))]
    public void AddSingleValueObjectConversions_ShouldKeepANullableStructPropertyNullable(string property)
    {
        using var context = new StructConventionDbContext(Sqlite<StructConventionDbContext>());

        context.Model
            .FindEntityType(typeof(StructVoTicket))!
            .FindProperty(property)!
            .IsNullable
            .ShouldBeTrue();
    }

    [Theory]
    [InlineData("Npgsql")]
    [InlineData("Sqlite")]
    public void AddSingleValueObjectConversions_ShouldNeedNoMigration_FromHandWrittenStructConversions(string provider)
    {
        using var explicitContext = new StructExplicitConversionDbContext(ModelOnly<StructExplicitConversionDbContext>(provider));
        using var conventionContext = new StructConventionDbContext(ModelOnly<StructConventionDbContext>(provider));
        var differ = conventionContext.GetService<IMigrationsModelDiffer>();

        differ.GetDifferences(RelationalModel(explicitContext), RelationalModel(conventionContext)).ShouldBeEmpty();
        differ.GetDifferences(RelationalModel(conventionContext), RelationalModel(explicitContext)).ShouldBeEmpty();
    }

    [Fact]
    public async Task AddSingleValueObjectConversions_ShouldReadStructsBack_NullsIncluded()
    {
        await using var context = new StructConventionDbContext(Sqlite<StructConventionDbContext>());

        var first = await context.Tickets.SingleAsync(
            ticket => ticket.Id == FirstId,
            cancellationToken: TestContext.Current.CancellationToken);
        var second = await context.Tickets.SingleAsync(
            ticket => ticket.Id == SecondId,
            cancellationToken: TestContext.Current.CancellationToken);

        first.Code.ShouldBe(StructCode.Create("C1").Value);
        first.Level.ShouldBe(StructLevel.Create(85).Value);
        first.FormerLevel.ShouldBeNull();
        first.Alias.ShouldBeNull();
        first.ParentId.ShouldBeNull();
        second.FormerLevel.ShouldBe(StructLevel.Create(39).Value);
        second.Alias.ShouldBe(StructCode.Create("CALIAS").Value);
        second.ParentId.ShouldBe(FirstId);
    }

    [Fact]
    public async Task AddSingleValueObjectConversions_ShouldReadWhatHandWrittenStructConversionsRead()
    {
        await using var explicitContext = new StructExplicitConversionDbContext(Sqlite<StructExplicitConversionDbContext>());
        await using var conventionContext = new StructConventionDbContext(Sqlite<StructConventionDbContext>());

        var expected = Describe(
            await explicitContext.Tickets.OrderBy(ticket => ticket.Code).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        var actual = Describe(
            await conventionContext.Tickets.OrderBy(ticket => ticket.Code).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));

        actual.ShouldBe(expected);
        actual.Length.ShouldBe(2);
    }

    [Fact]
    public async Task AddSingleValueObjectConversions_ShouldFilterOnANullableStruct()
    {
        var level = StructLevel.Create(39).Value;
        await using var context = new StructConventionDbContext(Sqlite<StructConventionDbContext>());

        var withLevel = await context.Tickets.Where(ticket => ticket.FormerLevel == level).Select(ticket => ticket.Id).ToListAsync(
            cancellationToken: TestContext.Current.CancellationToken);
        var withoutLevel = await context.Tickets.Where(ticket => ticket.FormerLevel == null).Select(ticket => ticket.Id).ToListAsync(
            cancellationToken: TestContext.Current.CancellationToken);

        withLevel.ShouldBe([SecondId]);
        withoutLevel.ShouldBe([FirstId]);
    }

    [Fact]
    public async Task AddSingleValueObjectConversions_ShouldFindAStructKey()
    {
        await using var context = new StructConventionDbContext(Sqlite<StructConventionDbContext>());

        var ticket = await context.Tickets.FindAsync(new object?[] { SecondId }, TestContext.Current.CancellationToken);

        ticket.ShouldNotBeNull();
        ticket.Code.ShouldBe(StructCode.Create("C2").Value);
    }

    [Fact]
    public async Task AddSingleValueObjectConversions_ShouldTrackAChangedStruct_AndANulledOne()
    {
        await using (var context = new StructConventionDbContext(Sqlite<StructConventionDbContext>()))
        {
            var ticket = await context.Tickets.SingleAsync(
                ticket => ticket.Id == SecondId,
                cancellationToken: TestContext.Current.CancellationToken);
            ticket.Level = StructLevel.Create(41).Value;
            ticket.Alias = null;

            context.ChangeTracker.DetectChanges();
            context.Entry(ticket).Property(x => x.Level).IsModified.ShouldBeTrue();
            context.Entry(ticket).Property(x => x.Alias).IsModified.ShouldBeTrue();
            context.Entry(ticket).Property(x => x.Code).IsModified.ShouldBeFalse();
            (await context.SaveChangesAsync(TestContext.Current.CancellationToken)).ShouldBe(1);
        }

        await using var reader = new StructConventionDbContext(Sqlite<StructConventionDbContext>());
        var saved = await reader.Tickets.SingleAsync(
            ticket => ticket.Id == SecondId,
            cancellationToken: TestContext.Current.CancellationToken);
        saved.Level.ShouldBe(StructLevel.Create(41).Value);
        saved.Alias.ShouldBeNull();
    }

    [Fact]
    public async Task AddSingleValueObjectConversions_ShouldThrowOnAStoredStructThatNoLongerValidates()
    {
        await using (var writer = new StructConventionDbContext(Sqlite<StructConventionDbContext>()))
            await writer.Database.ExecuteSqlRawAsync(
                "UPDATE \"Tickets\" SET \"Level\" = 0 WHERE \"Code\" = 'C1'",
                cancellationToken: TestContext.Current.CancellationToken);

        await using var context = new StructConventionDbContext(Sqlite<StructConventionDbContext>());

        await Should.ThrowAsync<InvalidOperationException>(() => context.Tickets.ToListAsync());
    }

    private DbContextOptions<TContext> Sqlite<TContext>()
        where TContext : DbContext
        => new DbContextOptionsBuilder<TContext>().UseSqlite(_connection).Options;

    private static DbContextOptions<TContext> ModelOnly<TContext>(string provider)
        where TContext : DbContext
    {
        var options = new DbContextOptionsBuilder<TContext>();
        if (provider == "Npgsql")
            options.UseNpgsql("Host=localhost;Database=model_only");
        else
            options.UseSqlite("DataSource=:memory:");
        return options.Options;
    }

    private static IRelationalModel RelationalModel(DbContext context)
        => context.GetService<IDesignTimeModel>().Model.GetRelationalModel();

    private static string[] Describe(System.Collections.Generic.IEnumerable<StructVoTicket> tickets)
        => [.. tickets.Select(ticket => string.Join(
            "|",
            ticket.Id.Value,
            ticket.Code.Value,
            ticket.Level.Value,
            ticket.FormerLevel?.Value,
            ticket.Alias?.Value,
            ticket.ParentId?.Value))];

    private sealed class StructConventionDbContext(DbContextOptions options)
        : DbContext(options)
    {
        internal DbSet<StructVoTicket> Tickets { get; set; } = default!;

        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
            => configurationBuilder.AddSingleValueObjectConversions(
                type => type.Namespace == typeof(StructCode).Namespace && type.Name.StartsWith("Struct", StringComparison.Ordinal),
                typeof(StructCode).Assembly);

        protected override void OnModelCreating(ModelBuilder modelBuilder)
            => modelBuilder.Entity<StructVoTicket>(ticket =>
            {
                ticket.HasKey(x => x.Id);
                ticket.Property(x => x.Id).ValueGeneratedNever();
                ticket.Property(x => x.Code).HasMaxLength(StructCode.MaxLength);
                ticket.Property(x => x.Alias).HasMaxLength(StructCode.MaxLength);
                ticket.HasOne<StructVoTicket>().WithMany().HasForeignKey(x => x.ParentId);
            });
    }

    /// <summary>The same model with a hand-written converter on every property.</summary>
    private sealed class StructExplicitConversionDbContext(DbContextOptions options)
        : DbContext(options)
    {
        internal DbSet<StructVoTicket> Tickets { get; set; } = default!;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
            => modelBuilder.Entity<StructVoTicket>(ticket =>
            {
                var id = new ValueConverter<StructTicketId, Guid>(x => x.Value, v => StructTicketId.Create(v).Value);
                var code = new ValueConverter<StructCode, string>(x => x.Value, v => StructCode.Create(v).Value);
                var level = new ValueConverter<StructLevel, int>(x => x.Value, v => StructLevel.Create(v).Value);
                ticket.HasKey(x => x.Id);
                ticket.Property(x => x.Id).HasConversion(id).ValueGeneratedNever();
                ticket.Property(x => x.Code).HasConversion(code).HasMaxLength(StructCode.MaxLength);
                ticket.Property(x => x.Level).HasConversion(level);
                ticket.Property(x => x.FormerLevel).HasConversion(level);
                ticket.Property(x => x.Alias).HasConversion(code).HasMaxLength(StructCode.MaxLength);
                ticket.Property(x => x.ParentId).HasConversion(id);
                ticket.HasOne<StructVoTicket>().WithMany().HasForeignKey(x => x.ParentId);
            });
    }
}
