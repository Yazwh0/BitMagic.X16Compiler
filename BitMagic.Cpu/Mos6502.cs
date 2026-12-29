using BitMagic.Common;
using System.Collections.Generic;
using static BitMagic.Common.AccessMode;
using static BitMagic.Cpu.CpuDefinition;

namespace BitMagic.Cpu;

/// <summary>
/// The instructions that the rest of the family started from, for the CPUs that have them all.
/// </summary>
internal static class Mos6502
{
    public static readonly IReadOnlyList<CpuInstruction> Instructions =
    [
        .. Op("ORA", (0x09, Immediate), (0x05, ZeroPage), (0x15, ZeroPageX), (0x0d, Absolute), (0x1d, AbsoluteX), (0x19, AbsoluteY), (0x01, IndirectX), (0x11, IndirectY)),
        .. Op("AND", (0x29, Immediate), (0x25, ZeroPage), (0x35, ZeroPageX), (0x2d, Absolute), (0x3d, AbsoluteX), (0x39, AbsoluteY), (0x21, IndirectX), (0x31, IndirectY)),
        .. Op("EOR", (0x49, Immediate), (0x45, ZeroPage), (0x55, ZeroPageX), (0x4d, Absolute), (0x5d, AbsoluteX), (0x59, AbsoluteY), (0x41, IndirectX), (0x51, IndirectY)),
        .. Op("ADC", (0x69, Immediate), (0x65, ZeroPage), (0x75, ZeroPageX), (0x6d, Absolute), (0x7d, AbsoluteX), (0x79, AbsoluteY), (0x61, IndirectX), (0x71, IndirectY)),
        .. Op("STA", (0x85, ZeroPage), (0x95, ZeroPageX), (0x8d, Absolute), (0x9d, AbsoluteX), (0x99, AbsoluteY), (0x81, IndirectX), (0x91, IndirectY)),
        .. Op("LDA", (0xa9, Immediate), (0xa5, ZeroPage), (0xb5, ZeroPageX), (0xad, Absolute), (0xbd, AbsoluteX), (0xb9, AbsoluteY), (0xa1, IndirectX), (0xb1, IndirectY)),
        .. Op("CMP", (0xc9, Immediate), (0xc5, ZeroPage), (0xd5, ZeroPageX), (0xcd, Absolute), (0xdd, AbsoluteX), (0xd9, AbsoluteY), (0xc1, IndirectX), (0xd1, IndirectY)),
        .. Op("SBC", (0xe9, Immediate), (0xe5, ZeroPage), (0xf5, ZeroPageX), (0xed, Absolute), (0xfd, AbsoluteX), (0xf9, AbsoluteY), (0xe1, IndirectX), (0xf1, IndirectY)),

        .. Op("ASL", (0x0a, Accumulator), (0x06, ZeroPage), (0x16, ZeroPageX), (0x0e, Absolute), (0x1e, AbsoluteX)),
        .. Op("ROL", (0x2a, Accumulator), (0x26, ZeroPage), (0x36, ZeroPageX), (0x2e, Absolute), (0x3e, AbsoluteX)),
        .. Op("LSR", (0x4a, Accumulator), (0x46, ZeroPage), (0x56, ZeroPageX), (0x4e, Absolute), (0x5e, AbsoluteX)),
        .. Op("ROR", (0x6a, Accumulator), (0x66, ZeroPage), (0x76, ZeroPageX), (0x6e, Absolute), (0x7e, AbsoluteX)),
        .. Op("DEC", (0xc6, ZeroPage), (0xd6, ZeroPageX), (0xce, Absolute), (0xde, AbsoluteX)),
        .. Op("INC", (0xe6, ZeroPage), (0xf6, ZeroPageX), (0xee, Absolute), (0xfe, AbsoluteX)),

        .. Op("BIT", (0x24, ZeroPage), (0x2c, Absolute)),
        .. Op("CPX", (0xe0, Immediate), (0xe4, ZeroPage), (0xec, Absolute)),
        .. Op("CPY", (0xc0, Immediate), (0xc4, ZeroPage), (0xcc, Absolute)),
        .. Op("LDX", (0xa2, Immediate), (0xa6, ZeroPage), (0xb6, ZeroPageY), (0xae, Absolute), (0xbe, AbsoluteY)),
        .. Op("LDY", (0xa0, Immediate), (0xa4, ZeroPage), (0xb4, ZeroPageX), (0xac, Absolute), (0xbc, AbsoluteX)),
        .. Op("STX", (0x86, ZeroPage), (0x96, ZeroPageY), (0x8e, Absolute)),
        .. Op("STY", (0x84, ZeroPage), (0x94, ZeroPageX), (0x8c, Absolute)),

        .. Op("BPL", InstructionFlow.Branch, (0x10, Relative)),
        .. Op("BMI", InstructionFlow.Branch, (0x30, Relative)),
        .. Op("BVC", InstructionFlow.Branch, (0x50, Relative)),
        .. Op("BVS", InstructionFlow.Branch, (0x70, Relative)),
        .. Op("BCC", InstructionFlow.Branch, (0x90, Relative)),
        .. Op("BCS", InstructionFlow.Branch, (0xb0, Relative)),
        .. Op("BNE", InstructionFlow.Branch, (0xd0, Relative)),
        .. Op("BEQ", InstructionFlow.Branch, (0xf0, Relative)),

        .. Op("JMP", InstructionFlow.Jump, (0x4c, Absolute), (0x6c, Indirect)),
        .. Op("JSR", InstructionFlow.Call, (0x20, Absolute)),
        .. Op("RTS", InstructionFlow.Return, (0x60, Implied)),
        .. Op("BRK", InstructionFlow.SoftwareInterrupt, (0x00, Implied)),
        .. Op("RTI", InstructionFlow.InterruptReturn, (0x40, Implied)),

        .. Op("PHA", 0x48), .. Op("PHP", 0x08), .. Op("PLA", 0x68), .. Op("PLP", 0x28),
        .. Op("TAX", 0xaa), .. Op("TAY", 0xa8), .. Op("TXA", 0x8a), .. Op("TYA", 0x98), .. Op("TSX", 0xba), .. Op("TXS", 0x9a),
        .. Op("CLC", 0x18), .. Op("SEC", 0x38), .. Op("CLI", 0x58), .. Op("SEI", 0x78), .. Op("CLV", 0xb8), .. Op("CLD", 0xd8), .. Op("SED", 0xf8),
        .. Op("INX", 0xe8), .. Op("INY", 0xc8), .. Op("DEX", 0xca), .. Op("DEY", 0x88), .. Op("NOP", 0xea)
    ];
}

/// <summary>
/// What every 65C02 added to them. The instructions on single bits, wai and stp aren't here, as not all have those.
/// </summary>
internal static class Cmos65c02
{
    public static readonly IReadOnlyList<CpuInstruction> Additions =
    [
        .. Op("ORA", (0x12, ZeroPageIndirect)),
        .. Op("AND", (0x32, ZeroPageIndirect)),
        .. Op("EOR", (0x52, ZeroPageIndirect)),
        .. Op("ADC", (0x72, ZeroPageIndirect)),
        .. Op("STA", (0x92, ZeroPageIndirect)),
        .. Op("LDA", (0xb2, ZeroPageIndirect)),
        .. Op("CMP", (0xd2, ZeroPageIndirect)),
        .. Op("SBC", (0xf2, ZeroPageIndirect)),

        .. Op("BIT", (0x89, Immediate), (0x34, ZeroPageX), (0x3c, AbsoluteX)),
        .. Op("DEC", (0x3a, Accumulator)),
        .. Op("INC", (0x1a, Accumulator)),
        .. Op("STZ", (0x64, ZeroPage), (0x74, ZeroPageX), (0x9c, Absolute), (0x9e, AbsoluteX)),
        .. Op("TRB", (0x14, ZeroPage), (0x1c, Absolute)),
        .. Op("TSB", (0x04, ZeroPage), (0x0c, Absolute)),

        .. Op("BRA", InstructionFlow.Branch, (0x80, Relative)),
        .. Op("JMP", InstructionFlow.Jump, (0x7c, IndAbsoluteX)),

        .. Op("PHX", 0xda), .. Op("PHY", 0x5a), .. Op("PLX", 0xfa), .. Op("PLY", 0x7a)
    ];

    /// <summary>rmb, smb, bbr and bbs, which Rockwell added.</summary>
    public static readonly IReadOnlyList<CpuInstruction> Bits = [.. BitInstructions()];

    private static IEnumerable<CpuInstruction> BitInstructions()
    {
        for (var bit = 0; bit < 8; bit++)
        {
            var row = bit << 4;
            yield return new([(byte)(row + 0x07)], $"RMB{bit}", ZeroPage);
            yield return new([(byte)(row + 0x87)], $"SMB{bit}", ZeroPage);
            yield return new([(byte)(row + 0x0f)], $"BBR{bit}", ZerpPageRel, InstructionFlow.Branch);
            yield return new([(byte)(row + 0x8f)], $"BBS{bit}", ZerpPageRel, InstructionFlow.Branch);
        }
    }
}
