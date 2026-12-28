using System;
using System.Collections.Generic;
using System.Threading;

namespace Resrcify.SharedKernel.Web.Authorization;

/// <summary>
/// Keeps a metric's tag small: the first <paramref name="limit"/> different names are used as they are, any later one,
/// or one longer than <paramref name="maxLength"/>, is <see cref="Other"/>.
/// </summary>
internal sealed class BoundedNames(
    int limit,
    int maxLength)
{
    public const string Other = "other";

    private readonly HashSet<string> _names = [with(StringComparer.Ordinal)];

    private readonly Lock _gate = new();

    public string Keep(string name)
    {
        if (name.Length > maxLength)
            return Other;

        lock (_gate)
        {
            if (_names.Contains(name))
                return name;
            if (_names.Count >= limit)
                return Other;

            _names.Add(name);
            return name;
        }
    }
}
