using BitMagic.Common;
using System.Collections.Generic;
using System.Linq;

namespace BitMagic.Compiler.Warnings;

// An instruction that changes the CPU's settings, but its parameter isn't known until later so nor is what it does to what
// follows. eg 'rep #flags' on the 65816
public class UnknownCpuSettingWarning : CompilerWarning
{
    public SourceFilePosition Source { get; }
    public string OpCode { get; }
    public string Operand { get; }
    private readonly IReadOnlyList<CpuSetting> _settings;

    public UnknownCpuSettingWarning(SourceFilePosition source, string opCode, string operand, IReadOnlyList<CpuSetting> settings)
    {
        Source = source;
        OpCode = opCode;
        Operand = operand;
        _settings = settings;
    }

    public override string ToString() =>
        $"'{OpCode} {Operand}' changes {string.Join(" or ", _settings.Select(i => i.Name))}, but its value isn't known yet, so what follows is compiled as if it didn't. " +
        $"Say what they are after it with {string.Join(", ", _settings.SelectMany(i => i.Values).Select(i => "." + i.Word))}. On line {Source.LineNumber} in file '{Source.Name}'.";
}
