using BitMagic.Common;
using System.Collections.Generic;
using System.Linq;

namespace BitMagic.Cpu;

/// <summary>
/// The X16's CPU.
/// </summary>
public sealed class WDC65c02 : CpuDefinition
{
    public WDC65c02() : base("WDC65c02",
    [
        .. Mos6502.Instructions,
        .. Cmos65c02.Additions,
        .. Cmos65c02.Bits,
        .. Op("WAI", InstructionFlow.Wait, (0xcb, AccessMode.Implied)),
        .. Op("STP", InstructionFlow.Stop, (0xdb, AccessMode.Implied)),
        .. Op("LDD", (0xdc, AccessMode.Absolute), (0xfc, AccessMode.Absolute)),
        .. Undocumented()
    ], OpCodeText.Mos6502, OpCodeText.Cmos65c02, OpCodeText.Bits, OpCodeText.Wdc, _text)
    {
    }

    private static readonly Dictionary<string, (string, string)> _text = new()
    {
        ["LDD"] = ("Reads from memory, but does nothing with it.", "")
    };

    // Opcodes it runs but doesn't use. They only take time, so they're all NOPs. The one byte ones are shown as "nop i", as
    // they aren't the NOP the compiler makes
    private static IEnumerable<CpuInstruction> Undocumented()
    {
        byte[] implied = [0x03, 0x0b, 0x13, 0x1b, 0x23, 0x2b, 0x33, 0x3b, 0x43, 0x4b, 0x53, 0x5b, 0x63, 0x6b, 0x73, 0x7b,
                          0x83, 0x8b, 0x93, 0x9b, 0xa3, 0xab, 0xb3, 0xbb, 0xc3, 0xd3, 0xe3, 0xeb, 0xf3, 0xfb];
        byte[] immediate = [0x02, 0x22, 0x42, 0x62, 0x82, 0xc2, 0xe2];
        byte[] zeroPageX = [0x54, 0xd4, 0xf4];

        return implied.Select(i => Nop(i, "NOP I", AccessMode.Implied))
            .Concat(immediate.Select(i => Nop(i, "NOP", AccessMode.Immediate)))
            .Concat(zeroPageX.Select(i => Nop(i, "NOP", AccessMode.ZeroPageX)))
            .Append(Nop(0x44, "NOP", AccessMode.ZeroPage))
            .Append(Nop(0x5c, "NOP", AccessMode.Absolute));

        static CpuInstruction Nop(byte opCode, string code, AccessMode mode) => new([opCode], code, mode, Documented: false);
    }
}
