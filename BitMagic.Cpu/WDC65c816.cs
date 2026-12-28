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
    private static readonly CpuSetting _accumulator = new("A", new("a8", "8 bit", "sep #$20"), new("a16", "16 bit", "rep #$20")) { Flag = 0x20 };
    private static readonly CpuSetting _index = new("X/Y", new("i8", "8 bit", "sep #$10"), new("i16", "16 bit", "rep #$10")) { Flag = 0x10 };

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

    public WDC65c816() : base("WDC65c816", ((IEnumerable<CpuInstruction>)
    [
        .. Mos6502.Instructions.Concat(Cmos65c02.Additions).Select(i => i.Mode == Immediate ? i with { Mode = ImmediateSize(i.Code) } : i),

        .. LongModes("ORA", 0x00), .. LongModes("AND", 0x20), .. LongModes("EOR", 0x40), .. LongModes("ADC", 0x60),
        .. LongModes("STA", 0x80), .. LongModes("LDA", 0xa0), .. LongModes("CMP", 0xc0), .. LongModes("SBC", 0xe0),

        .. Op("BRL", InstructionFlow.Branch, (0x82, _relativeLong)),
        .. Op("JML", InstructionFlow.Jump, (0x5c, _long), (0xdc, _absoluteIndirectLong)),
        .. Op("JMP", InstructionFlow.Jump, (0xdc, _absoluteIndirectLong)), // another way to write jml [$1234]
        .. Op("JSR", InstructionFlow.Call, (0xfc, IndAbsoluteX)),
        .. Op("JSL", InstructionFlow.Call, (0x22, _long)).Select(i => i with { ReturnSize = 3 }),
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
    ]).Select(i => i with { UsesSettings = Uses(i.Code) }), OpCodeText.Mos6502, OpCodeText.Cmos65c02, OpCodeText.Wdc, _text)
    {
    }

    private static readonly Dictionary<string, (string, string)> _text = new()
    {
        ["BRL"] = ("Branch always, to anywhere in the bank.", ""),
        ["JML"] = ("Jump to a 24 bit address.", ""),
        ["JSL"] = ("Call a routine at a 24 bit address, which comes back with rtl.", ""),
        ["RTL"] = ("Return from a jsl.", ""),
        ["COP"] = ("Software interrupt, meant for a coprocessor. It has its own vector.", "D I"),
        ["PEA"] = ("Push a 16 bit value to the stack.", ""),
        ["PEI"] = ("Push the 16 bit value at a zero page address to the stack.", ""),
        ["PER"] = ("Push an address to the stack, worked out from where the code is running.", ""),
        ["PHB"] = ("Push the data bank to the stack.", ""),
        ["PLB"] = ("Pull the data bank from the stack.", "N Z"),
        ["PHD"] = ("Push the direct page register to the stack, which is where the zero page is.", ""),
        ["PLD"] = ("Pull the direct page register from the stack, which moves the zero page.", "N Z"),
        ["PHK"] = ("Push the program bank to the stack.", ""),
        ["TXY"] = ("Copy X to Y.", "N Z"),
        ["TYX"] = ("Copy Y to X.", "N Z"),
        ["TCD"] = ("Copy all 16 bits of A to the direct page register, which moves the zero page.", "N Z"),
        ["TDC"] = ("Copy the direct page register to all 16 bits of A.", "N Z"),
        ["TCS"] = ("Copy all 16 bits of A to the stack pointer.", ""),
        ["TSC"] = ("Copy the stack pointer to all 16 bits of A.", "N Z"),
        ["REP"] = ("Clear the flags that are set in the value. $20 makes A 16 bit and $10 makes X and Y 16 bit, in native mode.", "the ones in the value"),
        ["SEP"] = ("Set the flags that are set in the value. $20 makes A 8 bit and $10 makes X and Y 8 bit.", "the ones in the value"),
        ["XBA"] = ("Swap the two halves of A. The flags are from the new low half.", "N Z"),
        ["XCE"] = ("Swap the carry with the emulation flag. clc then xce is native mode, and sec then xce is emulation mode.", "C, and M X in emulation mode"),
        ["WDM"] = ("Does nothing. It's kept for a later CPU, and has a byte after it.", ""),
        ["MVN"] = ("Copy a block of A + 1 bytes from X to Y, working up. For when it's moving down, or doesn't overlap.", ""),
        ["MVP"] = ("Copy a block of A + 1 bytes from X to Y, working down, so they're the ends of it. For when it's moving up.", "")
    };

    // what works on A or memory is sized by A, and what works on X or Y by them. The transfers are by where it goes to
    private static IReadOnlyList<CpuSetting> Uses(string code) => code switch
    {
        "LDA" or "STA" or "STZ" or "ADC" or "SBC" or "AND" or "ORA" or "EOR" or "CMP" or "BIT" or "TRB" or "TSB" or "INC" or "DEC" or
            "ASL" or "LSR" or "ROL" or "ROR" or "PHA" or "PLA" or "TXA" or "TYA" => [_accumulator],
        "LDX" or "LDY" or "STX" or "STY" or "CPX" or "CPY" or "INX" or "INY" or "DEX" or "DEY" or "PHX" or "PHY" or "PLX" or "PLY" or
            "TAX" or "TAY" or "TXY" or "TYX" or "TSX" => [_index],
        _ => []
    };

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
