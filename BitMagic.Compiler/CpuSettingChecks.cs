using BitMagic.Common;
using BitMagic.Compiler.Warnings;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BitMagic.Compiler;

/// <summary>
/// Warns where the CPU's settings aren't what a routine needs or returns with, eg the sizes of the 65816's registers. Run once
/// everything is compiled, as a .proc can be after the code that calls it. A setting that isn't known isn't checked.
/// </summary>
internal class CpuSettingChecks
{
    private static readonly Regex _name = new(@"^:?[A-Za-z_]\w*(?::{1,2}[A-Za-z_]\w*)*$", RegexOptions.Compiled);

    private readonly CompileState _state;
    private readonly IMachine _machine;
    private readonly List<Procedure> _procedures;

    // a .proc by its name's definition, which is what looking the name up gives
    private readonly Dictionary<IAsmVariable, Procedure> _byDefinition = new(ReferenceEqualityComparer.Instance);

    public CpuSettingChecks(CompileState state, IMachine machine)
    {
        _state = state;
        _machine = machine;
        _procedures = WithNested(state.Segments.Values.SelectMany(i => i.DefaultProcedure.Values)).ToList();

        foreach (var procedure in _procedures.Where(i => i.Routine != null && i.Parent != null))
        {
            if (procedure.Parent.Variables.Values.TryGetValue(procedure.Name, out var definition))
                _byDefinition[definition] = procedure;
        }
    }

    private static IEnumerable<Procedure> WithNested(IEnumerable<Procedure> procedures) =>
        procedures.SelectMany(i => WithNested(i.Procedures).Prepend(i));

    /// <summary>A parameter whose size depends on a setting, where that isn't known.</summary>
    public static void CheckImmediate(Line line, CompileState state)
    {
        if (line.HasSize || line.AccessMode.Parameters.Count == 0 || line.AccessMode.Parameters[0] is not { SizedBy: { } setting } parameter ||
            line.KnownSettings[setting] != null)
            return;

        var values = setting.Values;
        state.Warnings.Add(new CpuSettingWarning(line.Source,
            $"'{Text(line)}' is {string.Join(" or ", parameter.Sizes)} bytes depending on whether {setting.Name} is {string.Join(" or ", values.Select(i => i.Text))}, which isn't known here. It's compiled for {values[line.Settings[setting] ?? 0].Text}. " +
            $"Say what it is before it with {string.Join(" or ", values.Select(i => "." + i.Word))}, or set it with '{string.Join("' or '", values.Select(i => i.Code))}'."));
    }

    public void Check()
    {
        foreach (var procedure in _procedures)
        {
            for (var i = 0; i < procedure.Data.Count; i++)
            {
                if (procedure.Data[i] is not Line line)
                    continue;

                CheckBank(line);

                if (line.OpCode.Flow == InstructionFlow.Return)
                    CheckReturn(line);
                else if (Target(line) is { } target)
                {
                    CheckEntry(line, target);

                    if (line.OpCode.Flow == InstructionFlow.Call && target.Exit is { } exit)
                        CheckAfter(line, exit, procedure.Data, i + 1);
                }
            }
        }
    }

    // what the routine that's called or jumped to needs, if it's a .proc or one of the machine's
    private RoutineSettings Target(Line line)
    {
        // straight there, not through a pointer
        if (line.OpCode.Flow is not (InstructionFlow.Call or InstructionFlow.Jump or InstructionFlow.Branch) ||
            line.AccessMode is not { Parameters.Count: 1, IsPointer: false, Index: null } mode)
            return null;

        if (_name.IsMatch(line.Params) && line.Procedure.Variables.TryGetValue(line.Params, line.Source, out var definition))
        {
            // an export is another name for it
            if (definition is AsmVariable { AliasOf: { } name } && _state.Globals.TryGetValueIgnoringVisibility(name, line.Source, out var original))
                definition = original;

            if (_byDefinition.TryGetValue(definition, out var procedure))
                return procedure.Routine;
        }

        return mode.Parameters[0].Kind == ParameterKind.Address && line.Operand is { } address ?
            _machine.GetRoutineSettings(_state.Cpu, _machine.IgnoresAddressBank ? address & 0xffff : address) : null;
    }

    private void CheckEntry(Line line, RoutineSettings target)
    {
        foreach (var (setting, needed, actual) in target.Entry.Differences(line.KnownSettings))
            Warn(line, $"'{line.Params}' needs {setting.Name} to be {needed.Text}, but it's {actual.Text} at '{Text(line)}'.");
    }

    private void CheckReturn(Line line)
    {
        if (line.Procedure.Routine?.Exit is not { } exit)
            return;

        foreach (var (setting, needed, actual) in exit.Differences(line.KnownSettings))
            Warn(line, $"'{line.Procedure.Name}' should return with {setting.Name} at {needed.Text}, but it's {actual.Text} at this '{Text(line)}'. " +
                $"If that's right, put 'returns {actual.Word}' on its .proc.");
    }

    // the code after a call should be compiled for what the routine returns with
    private void CheckAfter(Line call, CpuSettings exit, List<IOutputData> data, int next)
    {
        var returned = new CpuSettingsState(exit.Or(call.KnownSettings));
        var address = call.Address + call.Data.Length;

        for (; next < data.Count && data[next] is Line line && line.Address == address; next++)
        {
            var differences = returned.Known.Differences(line.KnownSettings).ToList();
            if (differences.Count == 0)
                return;

            // it might be setting them itself
            var before = returned.Known;
            _state.Cpu.FollowSettings(line.OpCode, line.Operand, returned);
            var after = new CpuSettingsState(line.KnownSettings);
            _state.Cpu.FollowSettings(line.OpCode, line.Operand, after);

            if (!returned.Known.Differences(after.Known).Any())
                return;

            if (returned.Known.Equals(before) && after.Known.Equals(line.KnownSettings))
            {
                foreach (var (setting, actual, assumed) in differences)
                    Warn(call, $"'{Text(call)}' returns with {setting.Name} at {actual.Text}, but the code after it is compiled for {assumed.Text}. " +
                        $"Put '.{actual.Word}' after it.");
                return;
            }

            address += line.Data.Length;
        }
    }

    private void CheckBank(Line line)
    {
        if (!_machine.IgnoresAddressBank || line.Operand is not { } operand)
            return;

        var parameters = line.AccessMode.Parameters;

        if (parameters.Count == 1 && parameters[0] is { Kind: ParameterKind.Address, Bytes: 3 } && operand >> 16 != 0)
            _state.Warnings.Add(new AddressBankWarning(line.Source,
                $"The {_machine.Name} ignores the bank in '{Text(line)}': ${operand:X6} is the same as ${operand & 0xffff:X4}."));
        else if (parameters.Count != 0 && parameters.All(i => i.Kind == ParameterKind.Bank) && operand != 0)
            _state.Warnings.Add(new AddressBankWarning(line.Source,
                $"The {_machine.Name} ignores the banks in '{Text(line)}', it only has the first 64K. Use 0 for {(parameters.Count == 1 ? "it" : "both")}."));
    }

    private void Warn(Line line, string message) => _state.Warnings.Add(new CpuSettingWarning(line.Source, message));

    private static string Text(Line line) => $"{line.OpCode.Code.ToLower()} {line.Params}".Trim();
}
