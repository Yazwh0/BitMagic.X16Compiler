using BitMagic.Common;
using BitMagic.Cpu;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace BitMagic.Machines;

public enum Machine
{
    NoMachine,
    CommanderX16R38,
    CommanderX16R39,
    CommanderX16R40,
    CommanderX16R41,
    CommanderX16R42,
    CommanderX16R43,
    CommanderX16R44,
    CommanderX16R45,
    CommanderX16R46,
    CommanderX16R47,
    CommanderX16R48,
    CommanderX16
}

public static class MachineFactory
{
    public static bool TryParse(string name, out Machine machine) =>
        Enum.TryParse(name, out machine) && Enum.IsDefined(machine);

    public static IMachine? GetMachine(string name)
    {
        var machine = Enum.Parse<Machine>(name);
        return GetMachine(machine);
    }

    public static IMachine? GetMachine(Machine machine) => machine switch
    {
        Machine.NoMachine => new NoMachine(),
        Machine.CommanderX16R38 => new CommanderX16R38(),
        Machine.CommanderX16R39 => new CommanderX16R39(),
        Machine.CommanderX16R40 => new CommanderX16R39(),
        Machine.CommanderX16R41 => new CommanderX16R39(),
        Machine.CommanderX16R42 => new CommanderX16R39(),
        Machine.CommanderX16R43 => new CommanderX16R39(),
        Machine.CommanderX16R44 => new CommanderX16R39(),
        Machine.CommanderX16R45 => new CommanderX16R39(),
        Machine.CommanderX16R46 => new CommanderX16R39(),
        Machine.CommanderX16R47 => new CommanderX16R39(),
        Machine.CommanderX16R48 => new CommanderX16R39(),
        Machine.CommanderX16 => new CommanderX16R39(),
        _ => null
    };
}

/// <summary>
/// Just a CPU, so there are no names for any hardware.
/// </summary>
public class NoMachine : IMachine
{
    public string Name => "NoMachine";

    public int Version => 0;

    public ICpu Cpu => CpuFactory.GetCpu("WDC65c02");

    private IVariables _variables = new NoVariables();
    IVariables IMachine.Variables => _variables;
}

internal class NoVariables : IVariables
{
    public IReadOnlyDictionary<string, IAsmVariable> Values => new Dictionary<string, IAsmVariable>();
    public IList<IAsmVariable> AmbiguousVariables => Array.Empty<IAsmVariable>();

    public bool TryGetValue(string name, SourceFilePosition source, out IAsmVariable? result)
    {
        result = default;
        return false;
    }

    public bool TryGetValue(int value, SourceFilePosition source, out IAsmVariable? result)
    {
        result = default;
        return false;
    }
}
