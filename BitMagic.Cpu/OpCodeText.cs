using System.Collections.Generic;
using System.Linq;

namespace BitMagic.Cpu;

/// <summary>
/// What each instruction does, for the editor to show, and the flags it changes. By mnemonic, in the same groups as the
/// instructions, so a CPU uses the ones it's built from and adds its own.
/// </summary>
internal static class OpCodeText
{
    public static readonly IReadOnlyDictionary<string, (string Text, string Flags)> Mos6502 = new Dictionary<string, (string, string)>
    {
        ["LDA"] = ("Load A.", "N Z"),
        ["LDX"] = ("Load X.", "N Z"),
        ["LDY"] = ("Load Y.", "N Z"),
        ["STA"] = ("Store A in memory.", ""),
        ["STX"] = ("Store X in memory.", ""),
        ["STY"] = ("Store Y in memory.", ""),
        ["ADC"] = ("Add to A, with the carry. Use clc first for a plain add.", "N V Z C"),
        ["SBC"] = ("Subtract from A, and one more if the carry is clear. Use sec first for a plain subtract.", "N V Z C"),
        ["AND"] = ("And with A.", "N Z"),
        ["ORA"] = ("Or with A.", "N Z"),
        ["EOR"] = ("Exclusive or with A.", "N Z"),
        ["CMP"] = ("Compare with A. C is set if A is the same or higher, and Z if they're the same.", "N Z C"),
        ["CPX"] = ("Compare with X. C is set if X is the same or higher, and Z if they're the same.", "N Z C"),
        ["CPY"] = ("Compare with Y. C is set if Y is the same or higher, and Z if they're the same.", "N Z C"),
        ["BIT"] = ("Test bits. Z is set if none are set in both A and memory. N and V are memory's top two bits, but aren't changed by an immediate.", "N V Z"),
        ["ASL"] = ("Shift left. The top bit goes to the carry.", "N Z C"),
        ["LSR"] = ("Shift right. The bottom bit goes to the carry.", "N Z C"),
        ["ROL"] = ("Rotate left, through the carry.", "N Z C"),
        ["ROR"] = ("Rotate right, through the carry.", "N Z C"),
        ["INC"] = ("Add one.", "N Z"),
        ["INX"] = ("Add one to X.", "N Z"),
        ["INY"] = ("Add one to Y.", "N Z"),
        ["DEC"] = ("Subtract one.", "N Z"),
        ["DEX"] = ("Subtract one from X.", "N Z"),
        ["DEY"] = ("Subtract one from Y.", "N Z"),

        ["BPL"] = ("Branch if positive, N is clear.", ""),
        ["BMI"] = ("Branch if negative, N is set.", ""),
        ["BVC"] = ("Branch if V is clear.", ""),
        ["BVS"] = ("Branch if V is set.", ""),
        ["BCC"] = ("Branch if C is clear. After a compare, that's if it was lower.", ""),
        ["BCS"] = ("Branch if C is set. After a compare, that's if it was the same or higher.", ""),
        ["BNE"] = ("Branch if not equal, Z is clear.", ""),
        ["BEQ"] = ("Branch if equal, Z is set.", ""),
        ["JMP"] = ("Jump to an address.", ""),
        ["JSR"] = ("Call a routine, which comes back with rts.", ""),
        ["RTS"] = ("Return from a jsr.", ""),
        ["BRK"] = ("Software interrupt.", "D I"),
        ["RTI"] = ("Return from an interrupt.", "all"),

        ["PHA"] = ("Push A to the stack.", ""),
        ["PLA"] = ("Pull A from the stack.", "N Z"),
        ["PHP"] = ("Push the flags to the stack.", ""),
        ["PLP"] = ("Pull the flags from the stack.", "all"),
        ["TAX"] = ("Copy A to X.", "N Z"),
        ["TAY"] = ("Copy A to Y.", "N Z"),
        ["TXA"] = ("Copy X to A.", "N Z"),
        ["TYA"] = ("Copy Y to A.", "N Z"),
        ["TSX"] = ("Copy the stack pointer to X.", "N Z"),
        ["TXS"] = ("Copy X to the stack pointer.", ""),
        ["CLC"] = ("Clear the carry.", "C"),
        ["SEC"] = ("Set the carry.", "C"),
        ["CLI"] = ("Allow interrupts.", "I"),
        ["SEI"] = ("Stop interrupts, other than an NMI.", "I"),
        ["CLV"] = ("Clear the overflow flag.", "V"),
        ["CLD"] = ("Turn decimal mode off.", "D"),
        ["SED"] = ("Turn decimal mode on, for adc and sbc.", "D"),
        ["NOP"] = ("Does nothing.", "")
    };

    public static readonly IReadOnlyDictionary<string, (string Text, string Flags)> Cmos65c02 = new Dictionary<string, (string, string)>
    {
        ["STZ"] = ("Store zero in memory.", ""),
        ["TRB"] = ("Clear the bits in memory that are set in A. Z is set if they were all clear already.", "Z"),
        ["TSB"] = ("Set the bits in memory that are set in A. Z is set if they were all clear before.", "Z"),
        ["BRA"] = ("Branch always.", ""),
        ["PHX"] = ("Push X to the stack.", ""),
        ["PHY"] = ("Push Y to the stack.", ""),
        ["PLX"] = ("Pull X from the stack.", "N Z"),
        ["PLY"] = ("Pull Y from the stack.", "N Z")
    };

    /// <summary>rmb, smb, bbr and bbs.</summary>
    public static readonly IReadOnlyDictionary<string, (string Text, string Flags)> Bits = Enumerable.Range(0, 8).SelectMany(bit => new[]
    {
        ($"RMB{bit}", $"Clear bit {bit} of memory."),
        ($"SMB{bit}", $"Set bit {bit} of memory."),
        ($"BBR{bit}", $"Branch if bit {bit} of memory is clear."),
        ($"BBS{bit}", $"Branch if bit {bit} of memory is set.")
    }).ToDictionary(i => i.Item1, i => (i.Item2, ""));

    /// <summary>wai and stp.</summary>
    public static readonly IReadOnlyDictionary<string, (string Text, string Flags)> Wdc = new Dictionary<string, (string, string)>
    {
        ["WAI"] = ("Wait for an interrupt.", ""),
        ["STP"] = ("Stop, until the machine is reset.", "")
    };
}
