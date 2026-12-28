using BitMagic.Common;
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
    ])
    {
    }
}
