using BitMagic.Common;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BitMagic.Cpu;

/// <summary>
/// A CPU from a list of its instructions, which is all that most of them need.
/// </summary>
public abstract class CpuDefinition : ICpu
{
    public string Name { get; }
    public IReadOnlyList<CpuInstruction> Instructions { get; }
    public IReadOnlyDictionary<string, ICpuOpCode> OpCodes { get; }

    // by the first byte. Nearly always just the one, there's more where it's a prefix. Longest first
    private readonly CpuInstruction[]?[] _byFirstByte = new CpuInstruction[]?[256];

    /// <param name="text">What the instructions do. Where more than one has an instruction, it's the last.</param>
    protected CpuDefinition(string name, IEnumerable<CpuInstruction> instructions, params IReadOnlyDictionary<string, (string Text, string Flags)>[] text)
    {
        Name = name;
        Instructions = instructions.ToArray();

        OpCodes = Instructions
            .Where(i => i.Documented)
            .GroupBy(i => i.Code)
            .ToDictionary(i => i.Key.ToLowerInvariant(), i => (ICpuOpCode)new CpuOpCode(i.Key, i.OrderBy(j => j.Mode.Bytes).ToArray(), Text(i.Key)));

        (string, string) Text(string code) => text.LastOrDefault(i => i.ContainsKey(code))?[code] ?? ("", "");

        foreach (var group in Instructions.GroupBy(i => i.OpCode[0]))
            _byFirstByte[group.Key] = group.OrderByDescending(i => i.OpCode.Count).ToArray();
    }

    public CpuInstruction? GetInstruction(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0 || _byFirstByte[data[0]] is not { } candidates)
            return null;

        foreach (var instruction in candidates)
        {
            if (StartsWith(data, instruction.OpCode))
                return instruction;
        }

        return null;
    }

    private static bool StartsWith(ReadOnlySpan<byte> data, IReadOnlyList<byte> opCode)
    {
        if (data.Length < opCode.Count)
            return false;

        for (var i = 0; i < opCode.Count; i++)
            if (data[i] != opCode[i])
                return false;

        return true;
    }

    public virtual IReadOnlyList<CpuSetting> Settings => [];
    public virtual bool FollowSettings(ICpuOpCode opCode, int? operand, CpuSettingsState state) => true;

    /// <summary>For the tables: the opcodes of one mnemonic.</summary>
    protected internal static IEnumerable<CpuInstruction> Op(string code, params (byte OpCode, AccessMode Mode)[] modes) =>
        modes.Select(i => new CpuInstruction([i.OpCode], code, i.Mode));

    /// <summary>One without a parameter.</summary>
    protected internal static IEnumerable<CpuInstruction> Op(string code, byte opCode) => Op(code, (opCode, AccessMode.Implied));

    protected internal static IEnumerable<CpuInstruction> Op(string code, InstructionFlow flow, params (byte OpCode, AccessMode Mode)[] modes) =>
        modes.Select(i => new CpuInstruction([i.OpCode], code, i.Mode, flow));

    private sealed record CpuOpCode(string Code, IReadOnlyList<CpuInstruction> Instructions, (string Text, string Flags) Text) : ICpuOpCode
    {
        public string Description => Text.Text;
        public string Flags => Text.Flags;
        public InstructionFlow Flow => Instructions[0].Flow;
    }
}
