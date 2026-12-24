using BitMagic.Common;

namespace BitMagic.Compiler.Warnings;

// A variable used as an immediate, eg 'lda #count', is its address, not its value. In zero page that fits in a byte,
// so it builds without complaint (BitMagic #134)
public class ImmediateVariableWarning : CompilerWarning
{
    public SourceFilePosition Source { get; }
    public string OpCode { get; }
    public string Operand { get; }
    public string Name { get; }
    public int Address { get; }

    public ImmediateVariableWarning(SourceFilePosition source, string opCode, string operand, string name, int address)
    {
        Source = source;
        OpCode = opCode;
        Operand = operand;
        Name = name;
        Address = address;
    }

    public override string ToString() =>
        $"'{Name}' is a variable at ${Address:X2}, so '{Operand}' is its address, not its value. Use '{OpCode} {Name}' for the value, " +
        $"or '#<{Name}' if you want the address. On line {Source.LineNumber} in file '{Source.Name}'.";
}
