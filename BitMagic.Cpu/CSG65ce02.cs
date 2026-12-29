using BitMagic.Common;
using System.Collections.Generic;
using System.Linq;
using static BitMagic.Common.AccessMode;

namespace BitMagic.Cpu;

/// <summary>
/// Commodore's 65CE02: a 65C02 with a Z register, 16 bit branches and a stack that can be used directly. There's no emulation
/// of it, just what's needed to compile and disassemble. The opcodes are as ca65 has them for the 4510, which is built around one.
/// </summary>
public sealed class CSG65ce02 : CpuDefinition
{
    // where the 65C02 has (zero page)
    private static readonly AccessMode _indirectZ = new("(zero page),Z", "({0}), z", new AccessParameter(ParameterKind.Address, 1));
    private static readonly AccessMode _stackIndirectY = new("(stack relative),Y", "({0}, sp), y", new AccessParameter(ParameterKind.Offset, 1));
    private static readonly AccessMode _immediateWord = new("immediate", "#{0}", new AccessParameter(ParameterKind.Value, 2));
    private static readonly AccessMode _immediateLong = new("immediate", "#{0}", new AccessParameter(ParameterKind.Value, 3));

    // from the second byte of the offset, rather than the end of the instruction
    private static readonly AccessMode _relativeWord = new("relative long", "{0}", new AccessParameter(ParameterKind.Relative, 2) { RelativeTo = 2 });

    public CSG65ce02() : base("CSG65ce02",
    [
        .. Mos6502.Instructions,
        .. Cmos65c02.Additions.Select(i => i.Mode == ZeroPageIndirect ? i with { Mode = _indirectZ } : i),
        .. Cmos65c02.Bits,

        .. Op("LBPL", InstructionFlow.Branch, (0x13, _relativeWord)), .. Op("LBMI", InstructionFlow.Branch, (0x33, _relativeWord)),
        .. Op("LBVC", InstructionFlow.Branch, (0x53, _relativeWord)), .. Op("LBVS", InstructionFlow.Branch, (0x73, _relativeWord)),
        .. Op("LBCC", InstructionFlow.Branch, (0x93, _relativeWord)), .. Op("LBCS", InstructionFlow.Branch, (0xb3, _relativeWord)),
        .. Op("LBNE", InstructionFlow.Branch, (0xd3, _relativeWord)), .. Op("LBEQ", InstructionFlow.Branch, (0xf3, _relativeWord)),
        .. Op("LBRA", InstructionFlow.Branch, (0x83, _relativeWord)),
        .. Op("BSR", InstructionFlow.Call, (0x63, _relativeWord)),
        .. Op("JSR", InstructionFlow.Call, (0x22, Indirect), (0x23, IndAbsoluteX)),
        .. Op("RTN", InstructionFlow.Return, (0x62, Immediate)),

        .. Op("LDZ", (0xa3, Immediate), (0xab, Absolute), (0xbb, AbsoluteX)),
        .. Op("CPZ", (0xc2, Immediate), (0xd4, ZeroPage), (0xdc, Absolute)),
        .. Op("LDA", (0xe2, _stackIndirectY)), .. Op("STA", (0x82, _stackIndirectY)),
        .. Op("STX", (0x9b, AbsoluteY)), .. Op("STY", (0x8b, AbsoluteX)),
        .. Op("PHW", (0xf4, _immediateWord), (0xfc, Absolute)),
        .. Op("INW", (0xe3, ZeroPage)), .. Op("DEW", (0xc3, ZeroPage)),
        .. Op("ASW", (0xcb, Absolute)), .. Op("ROW", (0xeb, Absolute)),
        .. Op("ASR", (0x43, Accumulator), (0x44, ZeroPage), (0x54, ZeroPageX)),
        .. Op("NEG", (0x42, Accumulator)),
        .. Op("INZ", 0x1b), .. Op("DEZ", 0x3b), .. Op("PHZ", 0xdb), .. Op("PLZ", 0xfb), .. Op("TAZ", 0x4b), .. Op("TZA", 0x6b),
        .. Op("TAB", 0x5b), .. Op("TBA", 0x7b), .. Op("TSY", 0x0b), .. Op("TYS", 0x2b), .. Op("CLE", 0x02), .. Op("SEE", 0x03),

        // does nothing, but has three bytes after it for a coprocessor to use
        .. Op("AUG", (0x5c, _immediateLong))
    ], OpCodeText.Mos6502, OpCodeText.Cmos65c02, OpCodeText.Bits, _text)
    {
    }

    private static readonly Dictionary<string, (string, string)> _text = new()
    {
        ["LBPL"] = ("Branch if positive, N is clear, to any address.", ""),
        ["LBMI"] = ("Branch if negative, N is set, to any address.", ""),
        ["LBVC"] = ("Branch if V is clear, to any address.", ""),
        ["LBVS"] = ("Branch if V is set, to any address.", ""),
        ["LBCC"] = ("Branch if C is clear, to any address.", ""),
        ["LBCS"] = ("Branch if C is set, to any address.", ""),
        ["LBNE"] = ("Branch if not equal, Z is clear, to any address.", ""),
        ["LBEQ"] = ("Branch if equal, Z is set, to any address.", ""),
        ["LBRA"] = ("Branch always, to any address.", ""),
        ["BSR"] = ("Call a routine by how far away it is, which comes back with rts.", ""),
        ["RTN"] = ("Return from a jsr, and take that many bytes off the stack.", ""),
        ["STZ"] = ("Store Z in memory. Z is zero unless it's been changed.", ""),
        ["LDZ"] = ("Load Z.", "N Z"),
        ["CPZ"] = ("Compare with Z. C is set if Z is the same or higher.", "N Z C"),
        ["INZ"] = ("Add one to Z.", "N Z"),
        ["DEZ"] = ("Subtract one from Z.", "N Z"),
        ["PHZ"] = ("Push Z to the stack.", ""),
        ["PLZ"] = ("Pull Z from the stack.", "N Z"),
        ["TAZ"] = ("Copy A to Z.", "N Z"),
        ["TZA"] = ("Copy Z to A.", "N Z"),
        ["PHW"] = ("Push a 16 bit value to the stack.", ""),
        ["INW"] = ("Add one to a 16 bit value.", "N Z"),
        ["DEW"] = ("Subtract one from a 16 bit value.", "N Z"),
        ["ASW"] = ("Shift a 16 bit value left. The top bit goes to the carry.", "N Z C"),
        ["ROW"] = ("Rotate a 16 bit value left, through the carry.", "N Z C"),
        ["ASR"] = ("Shift right, and keep the top bit as it was. The bottom bit goes to the carry.", "N Z C"),
        ["NEG"] = ("Negate A.", "N Z"),
        ["TAB"] = ("Copy A to the base page register, which moves the zero page.", ""),
        ["TBA"] = ("Copy the base page register to A.", "N Z"),
        ["TSY"] = ("Copy the high half of the stack pointer to Y.", "N Z"),
        ["TYS"] = ("Copy Y to the high half of the stack pointer.", ""),
        ["CLE"] = ("Let the stack be more than a page.", "E"),
        ["SEE"] = ("Keep the stack to one page.", "E"),
        ["AUG"] = ("Does nothing. It's kept for a later CPU, and has three bytes after it.", "")
    };
}
