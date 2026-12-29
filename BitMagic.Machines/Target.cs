using BitMagic.Common;
using BitMagic.Cpu;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BitMagic.Machines;

/// <summary>
/// What some code is for: the machine, and the CPU in it. The template engine, compiler, emulator and debugger are all told
/// this, normally from the project file's "machine" and "cpu".
/// </summary>
public sealed record Target(IMachine Machine, ICpu Cpu)
{
    private const Machines.Machine DefaultMachine = Machines.Machine.CommanderX16;

    private static readonly Regex _directive = new(@"^\s*\.(?<verb>cpu|machine)\s+(?:name\s*[=:]\s*)?""?(?<name>\w+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static Target Default => Get(null, null);

    /// <summary>It's from the source, as there wasn't a project to say.</summary>
    public bool FromSource { get; private init; }

    /// <summary>How to change it, to end an error message. What is "cpu" or "machine".</summary>
    public string HowToSet(string what, string name) => FromSource ? $"Put '.{what} {name}' at the top." : $"Put \"{what}\": \"{name}\" in the project file.";

    /// <summary>
    /// What's wrong if this CPU doesn't have an opcode but another does, or null if none do. In lower case, as OpCodes has it.
    /// </summary>
    public string? OpCodeElsewhere(string code)
    {
        var others = Names(CpuFactory.All, code);
        if (others.Length == 0 || Cpu.OpCodes.ContainsKey(code))
            return null;

        if (Cpu is CommonCpu common && Names(common.Cpus, code) is { Length: > 0 } some)
            return $"This is for the {string.Join(" and ", common.Cpus.Select(i => i.Name))}, and only the {string.Join(" and ", some)} {(some.Length == 1 ? "has" : "have")} '{code}'.";

        return $"The {Cpu.Name} doesn't have '{code}', but the {string.Join(" and ", others)} {(others.Length == 1 ? "does" : "do")}. {HowToSet("cpu", others[0])}";

        static string[] Names(IEnumerable<ICpu> cpus, string code) => cpus.Where(i => i.OpCodes.ContainsKey(code)).Select(i => i.Name).ToArray();
    }

    /// <summary>
    /// What's wrong if the source says it's for another CPU, or null if it doesn't. The compiler finds it too, but the template
    /// engine goes first, and to that it's just C# that doesn't make sense.
    /// </summary>
    public string? Disagreement(IEnumerable<string> source) =>
        Find(source, Cpu).Cpu is { } cpu && cpu.Name != Cpu.Name ? Disagreement(cpu) : null;

    public string Disagreement(ICpu cpu) => FromSource ?
        $"The CPU is already set to {Cpu.Name}, it can't be changed to {cpu.Name}." :
        $"This is for the {cpu.Name}, but it's being built for the {Cpu.Name}. {HowToSet("cpu", cpu.Name)}";

    /// <summary>
    /// From their names. The default machine if there isn't one, and the machine's own CPU.
    /// </summary>
    /// <exception cref="ArgumentException">There isn't one with that name.</exception>
    public static Target Get(string? machine, string? cpu)
    {
        var which = DefaultMachine;
        if (!string.IsNullOrWhiteSpace(machine) && !MachineFactory.TryParse(machine, out which))
            throw new ArgumentException($"Unknown machine '{machine}'. It can be {string.Join(", ", Enum.GetNames<Machines.Machine>())}.");

        var definition = MachineFactory.GetMachine(which)!;
        return new Target(definition, string.IsNullOrWhiteSpace(cpu) ? definition.Cpu : CpuFactory.GetCpu(cpu));
    }

    /// <summary>
    /// For code that has to run on more than one CPU, so it can only have what they all do.
    /// </summary>
    /// <exception cref="ArgumentException">There isn't one with that name.</exception>
    public static Target GetCommon(string? machine, IReadOnlyList<string> cpus)
    {
        var found = cpus.Select(CpuFactory.GetCpu).Distinct().ToArray();

        return found.Length < 2 ? Get(machine, found.FirstOrDefault()?.Name) : Get(machine, null) with { Cpu = new CommonCpu(found) };
    }

    /// <summary>
    /// From the first .machine and .cpu in the source, for a file on its own without a project. A name that isn't known is
    /// left for the compiler to report.
    /// </summary>
    /// <param name="cpuIfNone">The CPU if the source has no .cpu, rather than the machine's own.</param>
    public static Target Find(IEnumerable<string> source, ICpu? cpuIfNone = null)
    {
        Machines.Machine? machine = null;
        ICpu? cpu = null;

        foreach (var line in source)
        {
            var match = _directive.Match(line);
            if (!match.Success)
                continue;

            var name = match.Groups["name"].Value;

            if (match.Groups["verb"].Value.Equals("machine", StringComparison.OrdinalIgnoreCase))
            {
                if (machine == null && MachineFactory.TryParse(name, out var found))
                    machine = found;
            }
            else if (cpu == null)
                CpuFactory.TryGetCpu(name, out cpu);
        }

        // only a .cpu is code for that CPU, not for the X16
        var definition = MachineFactory.GetMachine(machine ?? (cpu == null ? DefaultMachine : Machines.Machine.NoMachine))!;
        return new Target(definition, cpu ?? cpuIfNone ?? definition.Cpu) { FromSource = true };
    }
}
