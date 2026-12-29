using BitMagic.Common;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BitMagic.Decompiler;

public class Decompiler
{
    private readonly ICpu _cpu;
    private readonly int _maxInstructionLength;

    public Decompiler(ICpu cpu)
    {
        _cpu = cpu;
        _maxInstructionLength = cpu.Instructions.Max(i => i.OpCode.Count + i.Mode.Parameters.Sum(j => j.Sizes.Max()));
    }

    /// <summary>
    /// Decompile data, using the symbols passed.
    /// </summary>
    /// <param name="data">Data to decompile.</param>
    /// <param name="baseAddress">Base address of the data.</param>
    /// <param name="bank">Bank number for the data.</param>
    /// <param name="symbols">Symbols lookup. Code will never span a symbol.</param>
    /// <param name="knownSettings">What's known of the CPU's settings for the instruction at an offset into the data, for a CPU
    /// that has any. Where it's not known, they're followed from the instructions before it.</param>
    /// <returns></returns>
    public DecompileReturn Decompile(Span<byte> data, int baseAddress, int maxAddress, int bank, IReadOnlyDictionary<int, string>? symbols, IReadOnlyDictionary<int, string>? additionalSymbols = null, Func<int, CpuSettings>? knownSettings = null)
    {
        var settings = new CpuSettingsState(CpuSettings.Default(_cpu.Settings));
        var toReturn = new DecompileReturn();

        var address = baseAddress & 0xffff;
        var bankAddress = (bank & 0xff) << 16;
        var idx = 0;
        var lineNumber = 1;
        symbols ??= new Dictionary<int, string>();

        while (idx < data.Length && address <= maxAddress)
        {
            var item = new DissasemblyItem();
            item.Address = address;
            var debuggerAddress = address + bankAddress;

            string parameterSymbol = symbols.ContainsKey(debuggerAddress) ? symbols[debuggerAddress] : (
                (additionalSymbols?.ContainsKey(debuggerAddress) == true) ? additionalSymbols[debuggerAddress] : ""
                );

            if (!string.IsNullOrWhiteSpace(parameterSymbol))
            {
                item.Symbol = parameterSymbol;
                var symbolLine = new DissasemblyItem()
                {
                    LineNumber = lineNumber,
                    Instruction = $"            .{item.Symbol}:"
                };
                toReturn.Items.Add(lineNumber, symbolLine);
                lineNumber++;
            }

            var maxLen = 1;
            while (maxLen < _maxInstructionLength && !symbols.ContainsKey(debuggerAddress + maxLen))
                maxLen++;

            maxLen = Math.Min(maxLen, maxAddress - address);

            if (_cpu.Settings.Count != 0 && knownSettings?.Invoke(idx) is { } known)
            {
                foreach (var setting in _cpu.Settings)
                    if (known[setting] is { } value)
                        settings.Set(setting, value);
            }

            var instruction = GetValidInstruction(data, idx, maxLen, settings.Compile);

            var (mode, opCodeLength) = (instruction.Definition?.Mode ?? AccessMode.Implied, instruction.Definition?.OpCode.Count ?? 1);
            var values = mode.Values(instruction.Parameter, address, opCodeLength);

            // the parameters as they're written, with the names of any that have one
            var texts = values.Select((value, i) => mode.ValueText(i, value, settings.Compile)).ToArray();
            var includeComment = false;

            for (var i = 0; i < values.Count && mode.HasAddress; i++)
            {
                var symbolAddress = values[i] >= 0xc000 ? values[i] + bankAddress : values[i];

                if (symbols.TryGetValue(symbolAddress, out var name) || additionalSymbols?.TryGetValue(symbolAddress, out name) == true)
                {
                    texts[i] = name!;
                    includeComment = true;
                }
            }

            item.LineNumber = lineNumber;
            if (instruction.Definition != null)
            {
                item.Instruction = $"/* ${address:X4} */ {instruction.Definition.Code.ToLower()} {mode.Text(texts)}";

                // with the names, so what they are is in a comment
                if (includeComment)
                    item.Instruction = item.Instruction.PadRight(55) + " ; " + mode.Text(instruction.Parameter, address, opCodeLength, settings.Compile);
            }
            else
            {
                item.Instruction = "            .byte " + string.Join(", ", instruction.Data.Select(i => $"${i:X2}"));
            }
            item.Data = instruction.Data ?? Array.Empty<byte>();

            toReturn.Items.Add(lineNumber, item);

            idx += instruction.IndexChange;
            address += instruction.IndexChange;
            lineNumber++;

            if (instruction.Definition is { Documented: true } definition && _cpu.Settings.Count != 0)
                _cpu.FollowSettings(_cpu.OpCodes[definition.Code.ToLowerInvariant()], instruction.Parameter, settings);

            // a gap after anything that doesn't carry on to the next instruction
            if (_cpu.GetInstruction(item.Data)?.Flow is InstructionFlow.Jump or InstructionFlow.Return or InstructionFlow.InterruptReturn or InstructionFlow.Stop)
            {
                // nothing says what they are for whatever's next, and most code has them as they start
                settings = new CpuSettingsState(CpuSettings.Default(_cpu.Settings));

                var blankLine = new DissasemblyItem()
                {
                    LineNumber = lineNumber,
                    Instruction = ""
                };
                toReturn.Items.Add(lineNumber, blankLine);
                lineNumber++;
            }
        }

        toReturn.LastAddress = address + bankAddress;
        return toReturn;
    }

    // Definition is null if it's data
    private (CpuInstruction? Definition, int Parameter, byte[] Data, int IndexChange) GetValidInstruction(Span<byte> data, int index, int maxLen, CpuSettings settings)
    {
        var instruction = _cpu.GetInstruction(data[index..]);

        if (instruction == null)
            return (null, 0, new byte[] { data[index] }, 1);

        var available = Math.Min(maxLen, data.Length - index);
        var length = instruction.OpCode.Count + instruction.Mode.BytesFor(settings);

        if (length > available)
        {
            // cut off by a symbol or the end, so it's data
            var partial = data.Slice(index, Math.Max(available, 1)).ToArray();
            return (null, 0, partial, partial.Length);
        }

        var instructionData = data.Slice(index, length).ToArray();

        var parameter = 0;
        for (var i = length - 1; i >= instruction.OpCode.Count; i--)
            parameter = (parameter << 8) + instructionData[i];

        return (instruction, parameter, instructionData, length);
    }
}

public class DecompileReturn : SourceFileBase
{
    public int RamBank { get; set; }
    public int RomBank { get; set; }

    public override bool X16File => false;

    public int LastAddress { get; set; }
    public Dictionary<int, DissasemblyItem> Items { get; set; } = new();
    public Action? Generate { get; protected set; }

    public override IReadOnlyList<ISourceFile> Parents { get; } = Array.Empty<ISourceFile>();
    public override IReadOnlyList<string> Content { get; protected set; } = Array.Empty<string>();
    public override IReadOnlyList<ParentSourceMapReference> ParentMap { get; } = Array.Empty<ParentSourceMapReference>();

    public DecompileReturn()
    {
        ActualFile = false;
        Origin = SourceFileType.Decompiled;
    }

    public void SetName(string name, string path)
    {
        Name = name;
        Path = path;
    }

    public void SetGenerate(Action generate)
    {
        Generate = generate;
    }

    public string GetContent()
    {
        UpdateContent();
        return string.Join(Environment.NewLine, Content);
    }

    public override Task UpdateContent()
    {
        if (Generate != null)
        {
            Generate();

            Content = Items.Select(i => i.Value.Instruction).ToArray();
        }
        else if (!Content.Any() && Items.Any())
        {
            Content = Items.Select(i => i.Value.Instruction).ToArray();
        }

        return Task.CompletedTask;
    }
}

public class DissasemblyItem
{
    public bool HasInstruction => Data.Length != 0;
    public int Address { get; set; }
    public string Symbol { get; set; } = "";
    public string Instruction { get; set; } = "";
    public byte[] Data { get; set; } = Array.Empty<byte>();
    public int LineNumber { get; set; }
}
