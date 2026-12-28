using BitMagic.Common;
using System.Collections.Generic;
using System.Linq;

namespace BitMagic.Cpu;

/// <summary>
/// What some CPUs all have, for code that has to run on any of them, eg a loader that finds out which one it's on. It isn't
/// one that can be emulated. There are no settings, as they'd be at their defaults on the CPUs that have them.
/// </summary>
public sealed class CommonCpu : CpuDefinition
{
    public IReadOnlyList<ICpu> Cpus { get; }

    public CommonCpu(IReadOnlyList<ICpu> cpus) : base(string.Join("/", cpus.Select(i => i.Name)), Common(cpus),
        cpus[0].OpCodes.Values.ToDictionary(i => i.Code, i => (i.Description, i.Flags)))
    {
        Cpus = cpus;
    }

    // the same bytes have to be the same instruction on all of them
    private static IEnumerable<CpuInstruction> Common(IReadOnlyList<ICpu> cpus) => cpus[0].Instructions
        .Where(i => i.Documented && cpus.Skip(1).All(cpu => cpu.GetInstruction(i.OpCode.ToArray()) is { Documented: true } other &&
            other.OpCode.Count == i.OpCode.Count && other.Code == i.Code && other.Mode.Format == i.Mode.Format && other.Length == i.Length))
        .Select(i => new CpuInstruction(i.OpCode, i.Code, FixedSize(i.Mode), i.Flow));

    private static AccessMode FixedSize(AccessMode mode) => mode.Parameters.All(i => i.SizedBy == null) ? mode :
        new AccessMode(mode.Name, mode.Format, mode.Parameters.Select(i => i with { SizedBy = null, Sizes = [i.Bytes] }).ToArray());
}
