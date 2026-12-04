using Resrcify.SharedKernel.Abstractions.Modules;

namespace Resrcify.SharedKernel.Mediator.Modules;

/// <summary>
/// A module with pipeline behaviors of its own. <c>AddMediator</c>, in an app hosting modules, adds each listed module's
/// behaviors after the app's own (its <c>AddStandardBehaviors</c> and <c>AddOpenBehavior</c> calls), module by module in
/// the app's order: the first module's are the outermost of them.
/// </summary>
/// <remarks>
/// A behavior is an open generic, so it runs for every request its constraints admit, another module's too: constrain
/// its request type to the module's own requests (a marker interface the module's requests implement).
/// </remarks>
public interface IMediatorModule
    : IAppModule
{
    /// <summary>Adds the module's behaviors, outermost first.</summary>
    void ConfigureMediator(ModuleBehaviors behaviors);
}
