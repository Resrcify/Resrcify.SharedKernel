using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;

namespace Resrcify.SharedKernel.UnitOfWork.Postgres.Configuration;

/// <summary>Adds the convention that sets the context's default schema (<see cref="DefaultSchemaOptionsExtension"/>).</summary>
internal sealed class DefaultSchemaConventionSetPlugin(IDbContextOptions options)
    : IConventionSetPlugin
{
    public ConventionSet ModifyConventions(ConventionSet conventionSet)
    {
        if (options.FindExtension<DefaultSchemaOptionsExtension>() is { } extension)
            conventionSet.Add(new DefaultSchemaConvention(extension.Schema));
        return conventionSet;
    }

    private sealed class DefaultSchemaConvention(string schema)
        : IModelInitializedConvention
    {
        public void ProcessModelInitialized(
            IConventionModelBuilder modelBuilder,
            IConventionContext<IConventionModelBuilder> context)
            => modelBuilder.HasDefaultSchema(schema);
    }
}
