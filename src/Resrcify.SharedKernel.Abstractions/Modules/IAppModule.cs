using System.Collections.Generic;

namespace Resrcify.SharedKernel.Abstractions.Modules;

/// <summary>
/// A module of an app: a named set of features, owning every type in its namespaces (its handlers, validators, feature
/// steps, endpoints, consumers, jobs, its DbContext). An app hosting modules is a list of them (a
/// <see cref="ModuleScope"/>) plus its own wiring; the list's order is the only order, and a module that isn't listed is
/// not there at all: its handlers, endpoints and consumers are not registered.
/// </summary>
/// <remarks>
/// The hooks a module has (its registration, its endpoints, its mediator behaviors) come with the package that runs them,
/// e.g. the Web package's <c>IWebAppModule</c> and the Mediator package's <c>IMediatorModule</c>. Modules reach each
/// other through integration events (the outbox) or another module's public contract, never a shared transaction.
/// </remarks>
public interface IAppModule
{
    /// <summary>
    /// The module's name: unique in the app, it keys the module's own services (its unit of work) and tags its logs,
    /// metrics, traces and health checks.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// The namespace prefixes of the types it owns: a type belongs to the module whose prefix is its namespace, or the
    /// start of it up to a dot (the longest such prefix of any module, when prefixes nest). A module owning no types (one
    /// that only registers infrastructure) has none.
    /// </summary>
    IReadOnlyList<string> Namespaces { get; }
}
