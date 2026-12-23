using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Mediator.Configuration;

namespace Resrcify.SharedKernel.Mediator.Modules;

/// <summary>
/// A module whose requests need behaviors of the app's one mediator: standard ones, or its own placed by name AMONG
/// them (<see cref="ModulePipeline"/>). The app asks its modules with
/// <see cref="MediatorConfiguration.AddModuleStandardBehaviors"/> in place of <c>AddStandardBehaviors</c>: Logging and
/// Validation always run, a standard behavior no module uses is left out, and the modules add their parts in the app's
/// list order.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="IMediatorModule"/> appends a module's behaviors after the app's own; this places them between the standard
/// behaviors (e.g. right after Validation, or inside the unit of work). A module can be both.
/// </para>
/// <para>
/// A behavior is an open generic, so it runs for every request its constraints admit, another module's too: constrain
/// its request type to the module's own requests (a marker interface the module's requests implement).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// internal sealed class SupplierCallsModule : IWebAppModule, IMediatorPipelineModule
/// {
///     public void ConfigurePipeline(ModulePipeline pipeline)
///         =&gt; pipeline
///             .Use(StandardBehavior.NonConcurrent)
///             .InsertAfter(StandardBehavior.Validation, typeof(GuestAuthPipelineBehavior&lt;,&gt;));
///     ...
/// }
///
/// var modules = builder.AddModules(new SupplierCallsModule(), ...);
/// builder.Services.AddMediator(cfg =&gt; cfg
///     .RegisterServicesFromAssemblies(modules.Owns, typeof(SupplierCallsModule).Assembly)
///     .AddModuleStandardBehaviors(modules));
/// </code>
/// </example>
public interface IMediatorPipelineModule
    : IAppModule
{
    /// <summary>Asks for the standard behaviors the module's requests need and places its own among them.</summary>
    void ConfigurePipeline(ModulePipeline pipeline);
}
