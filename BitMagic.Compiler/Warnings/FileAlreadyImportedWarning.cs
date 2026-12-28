using BitMagic.Common;

namespace BitMagic.Compiler.Warnings
{
    public class FileAlreadyImportedWarning : CompilerWarning
    {
        public SourceFilePosition Source { get; }
        public string ImportName { get; }
        public FileAlreadyImportedWarning(SourceFilePosition source, string importName)
        {
            Source = source;
            ImportName = importName;
        }
        public override string ToString() => $"Already imported '{ImportName}' import is ignored, on {Source.Where()}.";
    }
}
