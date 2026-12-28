using BitMagic.Common;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace BitMagic.Cpu;

public static class CpuFactory
{
    /// <summary>
    /// Every CPU. To add one, describe it in its own file and put it here.
    /// </summary>
    public static IReadOnlyList<ICpu> All { get; } =
    [
        new WDC65c02(),
        new WDC65c816(),
        new CSG65ce02()
    ];

    public static string[] Names => All.Select(i => i.Name).ToArray();

    /// <summary>
    /// A CPU by its name, or by the number without who made it, eg 65c02. In any case.
    /// </summary>
    public static bool TryGetCpu(string? name, [NotNullWhen(true)] out ICpu? cpu)
    {
        name = name?.Trim();
        cpu = string.IsNullOrEmpty(name) ? null :
            All.FirstOrDefault(i => Same(i.Name, name)) ?? All.FirstOrDefault(i => Same(i.Name[i.Name.IndexOfAny("0123456789".ToCharArray())..], name));

        return cpu != null;

        static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// See TryGetCpu. Throws if there isn't one.
    /// </summary>
    public static ICpu GetCpu(string name) => TryGetCpu(name, out var cpu) ? cpu :
        throw new ArgumentException($"Unknown CPU '{name}'. It can be {string.Join(", ", Names)}.");
}
