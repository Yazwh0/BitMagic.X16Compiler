using BitMagic.Common;

namespace BitMagic.Compiler.Warnings;

// A label (or operand label) used from outside its procedure. Labels are private, but for now
// that's a warning so existing code keeps building.
public class LabelAccessWarning : CompilerWarning
{
    public SourceFilePosition? Source { get; }
    public string Message { get; }

    public LabelAccessWarning(SourceFilePosition? source, string message)
    {
        Source = source;
        Message = message;
    }

    public override string ToString() => $"{Message} On {(Source ?? new SourceFilePosition()).Where()}.";
}
