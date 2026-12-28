namespace BitMagic.Compiler.Cpu;

public class BranchOutOfRangeException(string target, long offset, long outBy, long min, long max)
    : System.Exception($"Branch target '{target}' is out of range by {outBy} byte{(outBy == 1 ? "" : "s")} (offset {offset}, allowed {min} to {max}).")
{
    public string Target { get; } = target;
    public long Offset { get; } = offset;
    public long OutBy { get; } = outBy;
}
