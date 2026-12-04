using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Resrcify.SharedKernel.UnitOfWork.Postgres.Configuration;

/// <summary>
/// The context's default schema (<see cref="PostgresDbContextBuilder.WithDefaultSchema"/>), set on its model by a
/// convention when the model is built, before <c>OnModelCreating</c>: the context's own <c>HasDefaultSchema</c> still wins.
/// </summary>
internal sealed class DefaultSchemaOptionsExtension(string schema)
    : IDbContextOptionsExtension
{
    public string Schema { get; } = schema;

    public DbContextOptionsExtensionInfo Info
        => field ??= new ExtensionInfo(this);

    public void ApplyServices(IServiceCollection services)
        => services.AddScoped<IConventionSetPlugin, DefaultSchemaConventionSetPlugin>();

    public void Validate(IDbContextOptions options)
    {
        // Nothing to validate: the schema was checked when it was given.
    }

    private sealed class ExtensionInfo(DefaultSchemaOptionsExtension extension)
        : DbContextOptionsExtensionInfo(extension)
    {
        private new DefaultSchemaOptionsExtension Extension
            => (DefaultSchemaOptionsExtension)base.Extension;

        public override bool IsDatabaseProvider
            => false;

        public override string LogFragment
            => $"DefaultSchema={Extension.Schema} ";

        // Contexts with another schema build their models apart (each model is cached per internal service provider).
        public override int GetServiceProviderHashCode()
            => StringComparer.Ordinal.GetHashCode(Extension.Schema);

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other)
            => other is ExtensionInfo info
                && string.Equals(info.Extension.Schema, Extension.Schema, StringComparison.Ordinal);

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo)
            => debugInfo["Resrcify:DefaultSchema"] = Extension.Schema;
    }
}
