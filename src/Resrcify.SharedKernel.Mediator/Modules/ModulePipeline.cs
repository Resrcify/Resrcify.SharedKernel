using System;
using System.Collections.Generic;
using System.Linq;
using Resrcify.SharedKernel.Mediator.Configuration;

namespace Resrcify.SharedKernel.Mediator.Modules;

/// <summary>
/// What the modules of an app ask of its one mediator's standard set (<see cref="StandardBehavior"/>): the standard
/// behaviors their requests need, and their own behaviors placed by name among them. Logging and Validation always run;
/// a standard behavior no module uses is left out. Each module adds its part in the app's list order
/// (<see cref="IMediatorPipelineModule"/>, <see cref="MediatorConfiguration.AddModuleStandardBehaviors"/>); the order of
/// the standard behaviors is the standard set's, and behaviors placed at the same anchor keep the order they were placed in.
/// </summary>
/// <example>
/// <code>
/// pipeline
///     .Use(StandardBehavior.NonConcurrent)
///     .InsertAfter(StandardBehavior.Validation, typeof(GuestAuthPipelineBehavior&lt;,&gt;));
/// </code>
/// gives Logging → Validation → GuestAuth → NonConcurrent, with the behaviors the other modules ask for.
/// </example>
public sealed class ModulePipeline
{
    private static readonly StandardBehavior[] AlwaysUsed = [StandardBehavior.Logging, StandardBehavior.Validation];

    private readonly HashSet<StandardBehavior> _used = [.. AlwaysUsed];
    private readonly List<Action<StandardBehaviorsOptions>> _insertions = [];

    /// <summary>A standard behavior the module's requests need (asked for once is enough, whichever module asks).</summary>
    public ModulePipeline Use(StandardBehavior behavior)
    {
        StandardBehaviorsOptions.ValidateStandardBehavior(behavior);
        _used.Add(behavior);
        return this;
    }

    /// <summary>
    /// The module's own behaviors (open generic <c>IPipelineBehavior&lt;,&gt;</c>s, transient), right after
    /// <paramref name="anchor"/>, in the order given and after the ones placed there before. They keep their place when
    /// the anchor itself is left out.
    /// </summary>
    /// <exception cref="ArgumentException">A type isn't an open generic <c>IPipelineBehavior&lt;,&gt;</c>.</exception>
    public ModulePipeline InsertAfter(
        StandardBehavior anchor,
        params Type[] behaviorTypes)
    {
        Validate(anchor, behaviorTypes);
        _insertions.Add(standard => standard.InsertAfter(anchor, behaviorTypes));
        return this;
    }

    /// <summary>
    /// The module's own behaviors (open generic <c>IPipelineBehavior&lt;,&gt;</c>s, transient), right before
    /// <paramref name="anchor"/>, in the order given and after the ones placed there before. They keep their place when
    /// the anchor itself is left out.
    /// </summary>
    /// <exception cref="ArgumentException">A type isn't an open generic <c>IPipelineBehavior&lt;,&gt;</c>.</exception>
    public ModulePipeline InsertBefore(
        StandardBehavior anchor,
        params Type[] behaviorTypes)
    {
        Validate(anchor, behaviorTypes);
        _insertions.Add(standard => standard.InsertBefore(anchor, behaviorTypes));
        return this;
    }

    /// <summary>
    /// Shapes the standard set: the behaviors no module uses left out, every module's own in place. Pass it to
    /// <see cref="MediatorConfiguration.AddStandardBehaviors"/> (<c>cfg.AddStandardBehaviors(pipeline.Apply)</c>) in a
    /// composition without a <c>ModuleScope</c>; with one, <see cref="MediatorConfiguration.AddModuleStandardBehaviors"/>
    /// does it.
    /// </summary>
    public void Apply(StandardBehaviorsOptions standard)
    {
        ArgumentNullException.ThrowIfNull(standard);
        foreach (var unused in Enum.GetValues<StandardBehavior>().Where(behavior => !_used.Contains(behavior)))
            standard.Without(unused);

        foreach (var insertion in _insertions)
            insertion(standard);
    }

    private static void Validate(
        StandardBehavior anchor,
        Type[] behaviorTypes)
    {
        StandardBehaviorsOptions.ValidateStandardBehavior(anchor);
        ArgumentNullException.ThrowIfNull(behaviorTypes);
        foreach (var behaviorType in behaviorTypes)
        {
            MediatorConfigurationValidation.ValidateOpenBehaviorType(behaviorType);
            StandardBehaviorsOptions.EnsureRunsAmongTheStandardBehaviors(behaviorType);
        }
    }
}
