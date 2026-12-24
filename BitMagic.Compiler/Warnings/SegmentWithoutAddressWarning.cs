namespace BitMagic.Compiler.Warnings;

// A segment written to a file of its own with no address is compiled for wherever the segment before it ended, so
// its labels are only right if the file is loaded there (BitMagic #132)
public class SegmentWithoutAddressWarning : CompilerWarning
{
    public Segment Segment { get; }

    public SegmentWithoutAddressWarning(Segment segment)
    {
        Segment = segment;
    }

    public override string ToString()
    {
        var from = string.IsNullOrWhiteSpace(Segment.ContinuedFrom) ? "" : $", where '{Segment.ContinuedFrom}' ended";
        var where = Segment.Defined == null ? "" : $" Line {Segment.Defined.LineNumber} in file '{Segment.Defined.Name}'.";

        return $"Segment '{Segment.Name}' has no address, so '{Segment.Filename}' is compiled for ${Segment.StartAddress:X4}{from}. " +
            $"It only works loaded there: give the segment an address.{where}";
    }
}
