using BitMagic.Common;

namespace BitMagic.Compiler.Warnings;

// A 24 bit address with a bank, on a machine that only has 64K
public class AddressBankWarning : CompilerWarning
{
    public SourceFilePosition Source { get; }
    public string Message { get; }

    public AddressBankWarning(SourceFilePosition source, string message)
    {
        Source = source;
        Message = message;
    }

    public override string ToString() => $"{Message} On line {Source.LineNumber} in file '{Source.Name}'.";
}
