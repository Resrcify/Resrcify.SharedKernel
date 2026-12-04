using System;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Resrcify.SharedKernel.Abstractions.Health;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Abstractions.UnitOfWork;
using Resrcify.SharedKernel.UnitOfWork.Extensions;
using Resrcify.SharedKernel.UnitOfWork.Outbox;
using Resrcify.SharedKernel.UnitOfWork.Postgres.Configuration;
using Resrcify.SharedKernel.UnitOfWork.Primitives;

namespace Resrcify.SharedKernel.UnitOfWork.Postgres.Extensions;

/// <summary>A module's own database, in an app hosting modules.</summary>
public static class ModuleDatabaseExtensions
{
    /// <summary>
    /// Gives the module that owns <typeparamref name="TContext"/> (the listed module whose namespaces it is in) its own
    /// database, called from that module's registration:
    /// <list type="bullet">
    /// <item>the context on PostgreSQL (<c>AddPostgresDbContext</c>: the <c>Database</c> section unless
    /// <paramref name="configureDb"/> says <c>FromSection</c>), with <paramref name="schema"/> as its default schema and
    /// its migrations history table's (<see cref="PostgresDbContextBuilder.WithDefaultSchema"/>);</item>
    /// <item>its own outbox (<c>WithOutbox()</c>; map its table with <c>ApplyOutboxMessageConfiguration</c>, in the
    /// schema) and the outbox's processing (<c>AddOutboxProcessing</c>, tuned by <paramref name="configureOutbox"/>);</item>
    /// <item>its migrations applied when the host starts (<c>AddMigrationsOnStartup</c>, <c>Migrations:Run</c>);</item>
    /// <item>its health checks, <c>postgres-&lt;module&gt;</c> and the outbox's, tagged <see cref="HealthTags.Ready"/>
    /// and <see cref="HealthTags.Module"/>;</item>
    /// <item>its unit of work, an <see cref="IUnitOfWork"/> keyed by the module's name: the mediator's unit of work and
    /// transaction behaviors save the module's commands through it. The app's single <see cref="IUnitOfWork"/> (not
    /// keyed) is left as it is: a module's database never becomes the app's.</item>
    /// </list>
    /// </summary>
    /// <example>
    /// <code>
    /// public void Register(IHostApplicationBuilder builder)
    /// {
    ///     builder.AddModuleDatabase&lt;OrdersDbContext&gt;("orders");
    ///     builder.Services.AddOrders();
    /// }
    /// </code>
    /// </example>
    /// <exception cref="InvalidOperationException">
    /// The app hosts no modules (<c>AddModules</c>), no listed module owns <typeparamref name="TContext"/>, or its module
    /// has a database already.
    /// </exception>
    public static IHostApplicationBuilder AddModuleDatabase<TContext>(
        this IHostApplicationBuilder builder,
        string schema,
        Action<PostgresDbContextBuilder>? configureDb = null,
        Action<OutboxOptions>? configureOutbox = null)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        var services = builder.Services;
        var module = OwnerOf<TContext>(services);
        var unitOfWorks = services
            .Where(descriptor => descriptor.ServiceType == typeof(IUnitOfWork) && !descriptor.IsKeyedService)
            .ToHashSet();

        services.AddPostgresDbContext<TContext>(builder.Configuration, db =>
        {
            db.WithDefaultSchema(schema).WithOutbox();
            configureDb?.Invoke(db);
        });
        services.AddOutboxProcessing<TContext>(configureOutbox ?? (_ => { }));
        services.AddMigrationsOnStartup<TContext>(builder.Configuration);
        services.AddHealthChecks()
            .AddPostgres<TContext>(
                name: $"postgres-{module.Name}",
                tags: [HealthTags.Ready, HealthTags.Module(module.Name)])
            .AddOutbox<TContext>(
                name: $"outbox-{module.Name}",
                tags: [HealthTags.Ready, HealthTags.Module(module.Name)]);

        // The registrations above make UnitOfWork<TContext> the app's IUnitOfWork when it has none yet: the module's is
        // keyed by its name instead.
        var added = services
            .Where(descriptor => descriptor.ServiceType == typeof(IUnitOfWork)
                && !descriptor.IsKeyedService
                && !unitOfWorks.Contains(descriptor))
            .ToList();
        foreach (var descriptor in added)
            services.Remove(descriptor);
        services.AddKeyedScoped<IUnitOfWork, UnitOfWork<TContext>>(module.Name);

        return builder;
    }

    private static IAppModule OwnerOf<TContext>(IServiceCollection services)
        where TContext : DbContext
    {
        var context = typeof(TContext).Name;
        var modules = services.FindModuleScope()
            ?? throw new InvalidOperationException(
                $"AddModuleDatabase<{context}> gives a module its database, and the app hosts no modules: call it from a "
                + "module's registration (builder.AddModules(...)), or register the app's database with AddPostgresDbContext.");
        var module = modules.ModuleOf(typeof(TContext))
            ?? throw new InvalidOperationException(
                $"No listed module owns {typeof(TContext).FullName}: a module's DbContext is in one of its namespaces.");
        if (services.Any(descriptor => descriptor.ServiceType == typeof(IUnitOfWork)
                && descriptor.IsKeyedService
                && Equals(descriptor.ServiceKey, module.Name)))
            throw new InvalidOperationException(
                $"Module '{module.Name}' has a database already: a module has one ({context} is a second).");

        return module;
    }
}
