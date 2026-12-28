using BitMagic.Common;
using System.Collections.Generic;
using System.Linq;
using static BitMagic.Common.AccessMode;

namespace BitMagic.Cpu;

/// <summary>
/// The 65816. It has every 65C02 instruction but the ones on single bits (bbr, bbs, rmb and smb), and uses every opcode.
/// </summary>
public sealed class WDC65c816 : CpuDefinition
{
    // the M and X flags: the size of the accumulator and memory, and of the index registers
    private static readonly CpuSetting _accumulator = new("A", new("a8", "8 bit", "sep #$20"), new("a16", "16 bit", "rep #$20"));
    private static readonly CpuSetting _index = new("X/Y", new("i8", "8 bit", "sep #$10"), new("i16", "16 bit", "rep #$10"));

    private static readonly AccessMode _immediateA = new("immediate", "#{0}", AccessParameter.Sized(ParameterKind.Value, _accumulator, 1, 2));
    private static readonly AccessMode _immediateXY = new("immediate", "#{0}", AccessParameter.Sized(ParameterKind.Value, _index, 1, 2));
    private static readonly AccessMode _long = new("absolute long", "{0}", new AccessParameter(ParameterKind.Address, 3));
    private static readonly AccessMode _longX = new("absolute long,X", "{0}, x", new AccessParameter(ParameterKind.Address, 3));
    private static readonly AccessMode _stack = new("stack relative", "{0}, s", new AccessParameter(ParameterKind.Offset, 1));
    private static readonly AccessMode _stackIndirectY = new("(stack relative),Y", "({0}, s), y", new AccessParameter(ParameterKind.Offset, 1));
    private static readonly AccessMode _indirectLong = new("[zero page]", "[{0}]", new AccessParameter(ParameterKind.Address, 1));
    private static readonly AccessMode _indirectLongY = new("[zero page],Y", "[{0}], y", new AccessParameter(ParameterKind.Address, 1));
    private static readonly AccessMode _absoluteIndirectLong = new("[absolute]", "[{0}]", new AccessParameter(ParameterKind.Address, 2));
    private static readonly AccessMode _relativeLong = new("relative long", "{0}", new AccessParameter(ParameterKind.Relative, 2));

    // the banks to copy from and to, which are the other way around in memory
    private static readonly AccessMode _blockMove = new("block move", "{0}, {1}", new AccessParameter(ParameterKind.Bank, 1), new AccessParameter(ParameterKind.Bank, 1)) { Reversed = true };

    public WDC65c816() : base("WDC65c816",
    [
        .. Mos6502.Instructions.Concat(Cmos65c02.Additions).Select(i => i.Mode == Immediate ? i with { Mode = ImmediateSize(i.Code) } : i),

        .. LongModes("ORA", 0x00), .. LongModes("AND", 0x20), .. LongModes("EOR", 0x40), .. LongModes("ADC", 0x60),
        .. LongModes("STA", 0x80), .. LongModes("LDA", 0xa0), .. LongModes("CMP", 0xc0), .. LongModes("SBC", 0xe0),

        .. Op("BRL", InstructionFlow.Branch, (0x82, _relativeLong)),
        .. Op("JML", InstructionFlow.Jump, (0x5c, _long), (0xdc, _absoluteIndirectLong)),
        .. Op("JMP", InstructionFlow.Jump, (0xdc, _absoluteIndirectLong)), // another way to write jml [$1234]
        .. Op("JSR", InstructionFlow.Call, (0xfc, IndAbsoluteX)),
        .. Op("JSL", InstructionFlow.Call, (0x22, _long)),
        .. Op("RTL", InstructionFlow.Return, (0x6b, Implied)),
        .. Op("BRK", InstructionFlow.SoftwareInterrupt, (0x00, Immediate)), // the byte after it is for the interrupt handler, and can be left out
        .. Op("COP", InstructionFlow.SoftwareInterrupt, (0x02, Immediate)),
        .. Op("WAI", InstructionFlow.Wait, (0xcb, Implied)),
        .. Op("STP", InstructionFlow.Stop, (0xdb, Implied)),

        .. Op("PEA", (0xf4, Absolute)), .. Op("PEI", (0xd4, ZeroPageIndirect)), .. Op("PER", (0x62, _relativeLong)),
        .. Op("PHB", 0x8b), .. Op("PHD", 0x0b), .. Op("PHK", 0x4b), .. Op("PLB", 0xab), .. Op("PLD", 0x2b),
        .. Op("TXY", 0x9b), .. Op("TYX", 0xbb), .. Op("TCD", 0x5b), .. Op("TDC", 0x7b), .. Op("TCS", 0x1b), .. Op("TSC", 0x3b),
        .. Op("REP", (0xc2, Immediate)), .. Op("SEP", (0xe2, Immediate)), .. Op("XBA", 0xeb), .. Op("XCE", 0xfb),
        .. Op("WDM", (0x42, Immediate)),
        .. Op("MVP", (0x44, _blockMove)), .. Op("MVN", (0x54, _blockMove))
    ])
    {
    }

    private static AccessMode ImmediateSize(string code) => code is "LDX" or "LDY" or "CPX" or "CPY" ? _immediateXY : _immediateA;

    // the modes it added to the instructions that have them all
    private static IEnumerable<CpuInstruction> LongModes(string code, int first) => Op(code,
        ((byte)(first + 0x0f), _long),
        ((byte)(first + 0x1f), _longX),
        ((byte)(first + 0x07), _indirectLong),
        ((byte)(first + 0x17), _indirectLongY),
        ((byte)(first + 0x03), _stack),
        ((byte)(first + 0x13), _stackIndirectY));

    public override IReadOnlyList<CpuSetting> Settings { get; } = [_accumulator, _index];

    // M and X, which are both set in emulation mode
    public override CpuSettings SettingsFromFlags(byte flags) => CpuSettings.Default(Settings)
        .With(_accumulator, (flags & 0x20) == 0 ? 1 : 0)
        .With(_index, (flags & 0x10) == 0 ? 1 : 0);

    public override bool FollowSettings(ICpuOpCode opCode, int? operand, CpuSettingsState state)
    {
        switch (opCode.Code)
        {
            // rep clears the bits of the status register that are set in its parameter, and sep sets them. A clear bit is 16 bit
            case "REP" or "SEP":
                if (operand == null)
                    return false;

                var value = opCode.Code == "REP" ? 1 : 0;
                if ((operand & 0x20) != 0)
                    state.Set(_accumulator, value);
                if ((operand & 0x10) != 0)
                    state.Set(_index, value);
                break;

            case "PHP":
                state.Save();
                break;

            case "PLP":
                state.Restore();
                break;

            // going to emulation mode makes them 8 bit, and going to native mode leaves them as they are (8 bit)
            case "XCE":
                foreach (var setting in Settings)
                    if (state.Known[setting] != 0)
                        state.Forget(setting);
                break;
        }

        return true;
    }
}
