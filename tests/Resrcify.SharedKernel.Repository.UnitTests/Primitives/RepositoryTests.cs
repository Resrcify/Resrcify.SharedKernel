using System;
using Resrcify.SharedKernel.Abstractions.Repository;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Resrcify.SharedKernel.Repository.UnitTests.Models;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Repository.UnitTests.Primitives;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public class RepositoryTests
{
    private static TestDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new TestDbContext(options);
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsEntity_WhenEntityExists()
    {
        // Arrange
        var entityId = SocialSecurityNumber.Create(123);
        var entity = new Person(entityId);
        using var dbContext = CreateDbContext();
        dbContext.Add(entity);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new TestRepository(dbContext);
        // Act
        var result = await repository.GetByIdAsync(entityId, TestContext.Current.CancellationToken);

        // Assert
        result
            .ShouldNotBeNull();

        result
            .ShouldBeEquivalentTo(entity);
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsNull_WhenEntityDoesntExists()
    {
        // Arrange
        var entityId = SocialSecurityNumber.Create(123);
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);
        // Act
        var result = await repository.GetByIdAsync(entityId, TestContext.Current.CancellationToken);

        // Assert
        result
            .ShouldBeNull();
    }

    [Fact]
    public async Task FirstOrDefaultAsync_ReturnsCorrectEntity_WhenPredicateMatches()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);
        var entityId = SocialSecurityNumber.Create(123);
        var entity = new Person(entityId);
        dbContext.Persons.Add(entity);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act
        var result = await repository.FirstOrDefaultAsync(x => x.Id == entityId, TestContext.Current.CancellationToken);

        // Assert
        result.ShouldNotBeNull();
        result.ShouldBe(entity);
    }

    [Fact]
    public async Task FirstOrDefaultAsync_ReturnsNull_WhenNoEntityMatchesPredicate()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);
        var entityId = SocialSecurityNumber.Create(123);

        // Act
        var result = await repository.FirstOrDefaultAsync(x => x.Id == entityId, TestContext.Current.CancellationToken);

        // Assert
        result.ShouldBeNull();
    }

    [Fact]
    public async Task FirstOrDefaultAsync_ReturnsFirstEntity_WhenMultipleEntitiesMatch()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);
        var entityId = SocialSecurityNumber.Create(1);
        var entityId2 = SocialSecurityNumber.Create(2);
        var uniqueName = "String";
        var firstEntity = new Person(entityId, uniqueName);
        var secondEntity = new Person(entityId2, uniqueName); // Same ID, for example purposes

        dbContext.Persons.AddRange(firstEntity, secondEntity);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act
        var result = await repository.FirstOrDefaultAsync(x => x.Name == uniqueName, TestContext.Current.CancellationToken);

        // Assert
        result.ShouldNotBeNull();
        result.ShouldBe(firstEntity);
    }

    [Fact]
    public async Task FirstOrDefaultAsync_WithSpecification_ReturnsCorrectEntity_WhenCriteriaMatches()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);
        var entityId = SocialSecurityNumber.Create(123);
        var entity = new Person(entityId, "SpecificName");
        dbContext.Persons.Add(entity);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        var spec = new PersonSpecification(x => x.Name == "SpecificName");

        // Act
        var result = await repository.FirstOrDefaultAsync(spec, TestContext.Current.CancellationToken);

        // Assert
        result.ShouldNotBeNull();
        result.ShouldBe(entity);
    }

    [Fact]
    public async Task FirstOrDefaultAsync_WithSpecification_ReturnsNull_WhenNoEntityMatchesCriteria()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);
        var spec = new PersonSpecification(x => x.Name == "NonExistentName");

        // Act
        var result = await repository.FirstOrDefaultAsync(spec, TestContext.Current.CancellationToken);

        // Assert
        result.ShouldBeNull();
    }

    [Fact]
    public async Task GetAllAsync_ReturnsAllEntitiesAsAsyncEnumerable()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);

        var entities = new List<Person>
        {
            new(SocialSecurityNumber.Create(123), "Alice"),
            new(SocialSecurityNumber.Create(456), "Bob")
        };

        dbContext.Persons.AddRange(entities);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act
        var results = repository.GetAllAsync();

        // Assert
        var resultList = await results.ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        resultList.Count.ShouldBe(entities.Count);
        resultList.ShouldBe(entities);
    }

    [Fact]
    public async Task GetAllAsync_ReturnsNoEntitiesAsAsyncEnumerable_WhenDatabaseIsEmpty()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);

        // Act
        var results = repository.GetAllAsync();

        // Assert
        var resultList = await results.ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        resultList.ShouldBeEmpty();
    }


    [Fact]
    public async Task FindAsync_ReturnsFilteredEntitiesAsAsyncEnumerable_WhenPredicateMatches()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);

        var matchingEntity = new Person(SocialSecurityNumber.Create(123), "Alice");
        var nonMatchingEntity = new Person(SocialSecurityNumber.Create(456), "Bob");

        dbContext.Persons.AddRange(matchingEntity, nonMatchingEntity);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act
        var results = repository.FindAsync(p => p.Name == "Alice");

        // Assert
        var resultList = await results.ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        resultList.ShouldHaveSingleItem();
        resultList.ShouldContain(matchingEntity);
    }
    [Fact]
    public async Task FindAsync_ReturnsNoEntitiesAsAsyncEnumberable_WhenNoDataMatchesPredicate()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);

        var entities = new List<Person>
        {
            new(SocialSecurityNumber.Create(123), "Alice"),
            new(SocialSecurityNumber.Create(456), "Bob")
        };

        dbContext.Persons.AddRange(entities);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act
        var results = repository.FindAsync(p => p.Name == "Charlie");

        // Assert
        var resultList = await results.ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        resultList.ShouldBeEmpty();
    }

    [Fact]
    public async Task FindAsync_WithSpecification_ReturnsFilteredEntitiesAsAsyncEnumerable()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);

        var matchingEntity = new Person(SocialSecurityNumber.Create(123), "Alice");
        var nonMatchingEntity = new Person(SocialSecurityNumber.Create(456), "Bob");

        dbContext.Persons.AddRange(matchingEntity, nonMatchingEntity);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        var spec = new PersonSpecification(x => x.Name == "Alice");

        // Act
        var results = repository.FindAsync(spec);

        // Assert
        var resultList = await results.ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        resultList.ShouldHaveSingleItem();
        resultList.ShouldContain(matchingEntity);
    }

    [Fact]
    public async Task FindAsync_WithSpecification_ReturnsNoEntitiesAsAsyncEnumerable_WhenNoDataMatches()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);

        dbContext.Persons.Add(new Person(SocialSecurityNumber.Create(123), "Alice"));
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        var spec = new PersonSpecification(x => x.Name == "Charlie");

        // Act
        var results = repository.FindAsync(spec);

        // Assert
        var resultList = await results.ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        resultList.ShouldBeEmpty();
    }

    [Fact]
    public async Task AddAsync_AddsEntityToContext()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);
        var entity = new Person(SocialSecurityNumber.Create(123), "Alice");

        // Act
        await repository.AddAsync(entity, TestContext.Current.CancellationToken);
        var changes = await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Assert
        changes.ShouldBe(1);
        dbContext.Persons.ShouldContain(entity);
    }

    [Fact]
    public async Task AddRangeAsync_AddsMultipleEntitiesToContext()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);
        var entities = new List<Person>
        {
            new(SocialSecurityNumber.Create(123), "Alice"),
            new(SocialSecurityNumber.Create(456), "Bob")
        };

        // Act
        await repository.AddRangeAsync(entities, TestContext.Current.CancellationToken);
        var changes = await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Assert
        changes.ShouldBe(2);
        entities.All(e => dbContext.Persons.Contains(e)).ShouldBeTrue();
    }

    [Fact]
    public async Task ExistsAsync_ReturnsTrue_WhenEntityExistsById()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);
        var entityId = SocialSecurityNumber.Create(123);
        var entity = new Person(entityId);

        dbContext.Persons.Add(entity);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act
        var exists = await repository.ExistsAsync(entityId, TestContext.Current.CancellationToken);

        // Assert
        exists.ShouldBeTrue();
    }
    [Fact]
    public async Task ExistsAsync_ReturnsFalse_WhenEntityDoesNotExistById()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);
        var entityId = SocialSecurityNumber.Create(123);

        // Act
        var exists = await repository.ExistsAsync(entityId, TestContext.Current.CancellationToken);

        // Assert
        exists.ShouldBeFalse();
    }
    [Fact]
    public async Task ExistsAsync_ReturnsTrue_WhenEntityExistsByPredicate()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);
        var entity = new Person(SocialSecurityNumber.Create(123), "Alice");

        dbContext.Persons.Add(entity);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act
        var exists = await repository.ExistsAsync(e => e.Name == "Alice", TestContext.Current.CancellationToken);

        // Assert
        exists.ShouldBeTrue();
    }
    [Fact]
    public async Task ExistsAsync_ReturnsFalse_WhenNoEntityMatchesPredicate()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);

        // Act
        var exists = await repository.ExistsAsync(e => e.Name == "Charlie", TestContext.Current.CancellationToken);

        // Assert
        exists.ShouldBeFalse();
    }

    [Fact]
    public async Task Remove_DeletesEntityFromContext()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);
        var entity = new Person(SocialSecurityNumber.Create(123));

        dbContext.Persons.Add(entity);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act
        repository.Remove(entity);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Assert
        var foundEntity = await dbContext.Persons.FindAsync(new object?[] { entity.Id }, TestContext.Current.CancellationToken);
        foundEntity.ShouldBeNull();
    }


    [Fact]
    [SuppressMessage(
        "Major Code Smell",
        "S6966:Awaitable method should be used",
        Justification = "No async overload for remove")]
    public async Task RemoveRange_DeletesMultipleEntitiesFromContext()
    {
        // Arrange
        using var dbContext = CreateDbContext();
        var repository = new TestRepository(dbContext);
        var entities = new List<Person>
        {
            new(SocialSecurityNumber.Create(123)),
            new(SocialSecurityNumber.Create(456))
        };

        dbContext.Persons.AddRange(entities);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act
        repository.RemoveRange(entities);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Assert
        var foundEntities = dbContext.Persons.Where(p => entities.Select(e => e.Id).Contains(p.Id)).ToList();
        foundEntities.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetByIdAsync_ShouldReturnTheEntity_WhenCalledThroughIRepository()
    {
        // Arrange — a service's repository interface derives from IRepository and gets the fetches from it.
        var entityId = SocialSecurityNumber.Create(123);
        var entity = new Person(entityId);
        using var dbContext = CreateDbContext();
        dbContext.Add(entity);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act
        var (found, missing) = await FetchThroughIRepositoryAsync(new TestRepository(dbContext), entityId);

        // Assert
        found.ShouldBeSameAs(entity);
        missing.ShouldBeNull();
    }

    private static async Task<(Person? Found, Person? Missing)> FetchThroughIRepositoryAsync<TRepository>(
        TRepository repository,
        SocialSecurityNumber id)
        where TRepository : IRepository<Person, SocialSecurityNumber>
        => (await repository.GetByIdAsync(id),
            await repository.FirstOrDefaultAsync(person => person.Id == SocialSecurityNumber.Create(999)));
}
