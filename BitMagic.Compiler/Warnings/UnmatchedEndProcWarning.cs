using BitMagic.Common;

namespace BitMagic.Compiler.Warnings
{
    public class UnmatchedEndProcWarning : CompilerWarning
    {
        public SourceFilePosition Source { get; }
        public UnmatchedEndProcWarning(SourceFilePosition source)
        {
            Source = source;
        }
        public override string ToString() => $"Unmatched endproc on {Source.Where()}.";
    }

    public class EndProcOnAnonymousWarning : CompilerWarning
    {
        public SourceFilePosition Source { get; }
        public EndProcOnAnonymousWarning(SourceFilePosition source)
        {
            Source = source;
        }
        public override string ToString() => $"Endproc trying to end system scope block. Too many endprocs? on {Source.Where()}.";
    }
}
