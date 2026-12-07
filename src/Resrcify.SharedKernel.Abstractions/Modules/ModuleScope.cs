using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace Resrcify.SharedKernel.Abstractions.Modules;

/// <summary>
/// The modules an app hosts, in its order, and which of them owns a type. Registered once in the app's service
/// collection (<see cref="ModuleScopeServiceCollectionExtensions.AddModuleScope"/>, which the Web package's
/// <c>AddModules</c> calls), it is what every SharedKernel package reads when it is present: the mediator's scan, the
/// endpoint scan, the message bus' consumers, the unit of work of a module's database, the module tag on telemetry.
/// Without one, every package behaves as it does without modules.
/// </summary>
/// <remarks>
/// A type is owned when its namespace is one of a listed module's <see cref="IAppModule.Namespaces"/> or below one; with
/// nested prefixes, the module with the longest matching prefix owns it. A type no listed module owns (a module that
/// isn't listed, or code of no module) is not the app's.
/// </remarks>
public sealed class ModuleScope
{
    private readonly ConcurrentDictionary<Type, IAppModule?> _owners = new();
    private readonly (string Prefix, IAppModule Module)[] _prefixes;

    /// <summary>The scope of <paramref name="modules"/>, in their order.</summary>
    /// <exception cref="ArgumentException">
    /// A module without a name, two modules with the same name, an empty namespace prefix, or a prefix listed twice.
    /// </exception>
    public ModuleScope(IEnumerable<IAppModule> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);

        Modules = [.. modules];
        EnsureNamesAreUnique(Modules);
        _prefixes = [.. Prefixes(Modules).OrderByDescending(entry => entry.Prefix.Length)];
    }

    /// <summary>The modules, in the app's order.</summary>
    public IReadOnlyList<IAppModule> Modules { get; }

    /// <summary>Whether one of the modules owns <paramref name="type"/> (see <see cref="ModuleOf"/>).</summary>
    public bool Owns(Type type)
        => ModuleOf(type) is not null;

    /// <summary>
    /// The module that owns <paramref name="type"/>: the one with the longest namespace prefix that is the type's
    /// namespace or the start of it up to a dot; <see langword="null"/> when none does.
    /// </summary>
    public IAppModule? ModuleOf(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return _owners.GetOrAdd(type, FindOwner);
    }

    /// <summary>The module named <paramref name="name"/>; <see langword="null"/> when none is.</summary>
    public IAppModule? Find(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Modules.FirstOrDefault(module => string.Equals(module.Name, name, StringComparison.Ordinal));
    }

    /// <summary>
    /// Whether <paramref name="type"/>'s namespace is one of <paramref name="namespaces"/>, or below one (the start of it
    /// up to a dot): the rule a scope owns a type by (<see cref="ModuleOf"/>), for a composition that has no scope, e.g.
    /// a tool's or a test's container holding some modules' features
    /// (<c>cfg.RegisterServicesFromAssemblies(type =&gt; ModuleScope.IsWithin(type, features), assembly)</c>).
    /// </summary>
    /// <remarks>
    /// Unlike a scope, it doesn't check the prefixes (an empty one is within no namespace) and doesn't tell nested
    /// prefixes apart: a type below any of them is within.
    /// </remarks>
    public static bool IsWithin(
        Type type,
        IEnumerable<string> namespaces)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(namespaces);

        var name = type.Namespace;
        return name is not null
            && namespaces.Any(prefix => !string.IsNullOrEmpty(prefix) && IsWithinPrefix(name, prefix));
    }

    private IAppModule? FindOwner(Type type)
    {
        var name = type.Namespace;
        if (name is null)
            return null;

        foreach (var (prefix, module) in _prefixes)
        {
            if (IsWithinPrefix(name, prefix))
                return module;
        }

        return null;
    }

    private static bool IsWithinPrefix(
        string name,
        string prefix)
        => name.Length == prefix.Length
            ? string.Equals(name, prefix, StringComparison.Ordinal)
            : name.Length > prefix.Length
                && name[prefix.Length] == '.'
                && name.StartsWith(prefix, StringComparison.Ordinal);

    private static void EnsureNamesAreUnique(IReadOnlyList<IAppModule> modules)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var module in modules)
        {
            if (module is null)
                throw new ArgumentException("The list of modules holds a null.", nameof(modules));
            if (string.IsNullOrWhiteSpace(module.Name))
                throw new ArgumentException(
                    $"{module.GetType().Name} has no name: every module needs one, unique in the app.",
                    nameof(modules));
            if (!names.Add(module.Name))
                throw new ArgumentException(
                    $"Two modules are named '{module.Name}': a module's name keys its services, so it must be unique.",
                    nameof(modules));
        }
    }

    private static List<(string Prefix, IAppModule Module)> Prefixes(IReadOnlyList<IAppModule> modules)
    {
        var owners = new Dictionary<string, IAppModule>(StringComparer.Ordinal);
        foreach (var module in modules)
        {
            foreach (var prefix in module.Namespaces ?? [])
            {
                if (string.IsNullOrWhiteSpace(prefix) || prefix.EndsWith('.', StringComparison.Ordinal))
                    throw new ArgumentException(
                        $"Module '{module.Name}' lists an empty namespace prefix or one ending in a dot ('{prefix}').",
                        nameof(modules));
                if (owners.TryGetValue(prefix, out var owner))
                    throw new ArgumentException(
                        $"The namespace '{prefix}' is listed by '{owner.Name}' and '{module.Name}': a type has one owner.",
                        nameof(modules));
                owners[prefix] = module;
            }
        }

        return [.. owners.Select(entry => (entry.Key, entry.Value))];
    }
}
