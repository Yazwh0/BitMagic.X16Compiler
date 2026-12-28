using BitMagic.Common;

namespace BitMagic.Compiler.Warnings;

// The CPU isn't set how the code needs, eg the sizes of the 65816's registers. See CpuSettingChecks
public class CpuSettingWarning : CompilerWarning
{
    public SourceFilePosition Source { get; }
    public string Message { get; }

    public CpuSettingWarning(SourceFilePosition source, string message)
    {
        Source = source;
        Message = message;
    }

    public override string ToString() => $"{Message} On line {Source.LineNumber} in file '{Source.Name}'.";
}
