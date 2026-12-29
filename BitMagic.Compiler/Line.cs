using BitMagic.Common;
using BitMagic.Compiler.CodingSeb;
using BitMagic.Compiler.Cpu;
using BitMagic.Compiler.Exceptions;
using BitMagic.Compiler.Warnings;
using BitMagic.Cpu;
using CodingSeb.ExpressionEvaluator;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BitMagic.Compiler;

public class Line : IOutputData
{
    public readonly static Asm6502ExpressionEvaluator _evaluator = new();

    public byte[] Data { get; internal set; } = new byte[] { };
    public uint[] DebugData { get; internal set; } = new uint[] { };
    private readonly uint _debugData;
    private readonly ICpuOpCode _opCode;
    public ICpuOpCode OpCode => _opCode;

    /// <summary>The addressing mode the operand compiled to, once it has.</summary>
    public AccessMode AccessMode => Instruction?.Mode ?? AccessMode.Implied;

    /// <summary>The instruction it compiled to, once it has.</summary>
    public CpuInstruction Instruction { get; private set; }

    /// <summary>The bytes of the parameter as a number, or null if it isn't known yet.</summary>
    public int? Operand
    {
        get
        {
            if (Instruction == null || RequiresReval)
                return null;

            var value = 0;
            for (var i = Data.Length - 1; i >= Instruction.OpCode.Count; i--)
                value = (value << 8) | Data[i];

            return value;
        }
    }

    public bool RequiresReval { get; internal set; }
    public List<string> RequiresRevalNames { get; } = new List<string>();
    public Procedure Procedure { get; }
    private string _toParse { get; set; }
    private string _original { get; set; }
    public SourceFilePosition Source { get; }
    public string Params { get; }
    public int Address { get; set; }
    public bool CanStep => true;
    public IScope Scope => Procedure;

    private readonly ICpu _cpu;
    private readonly IExpressionEvaluator _expressionEvaluator;
    private readonly CompileState _state;

    // the bytes of the parameter, if the code gives it (lda.w)
    private readonly int? _size;

    /// <summary>The CPU's settings this line is compiled for.</summary>
    public CpuSettings Settings { get; }

    /// <summary>The CPU's settings before this line, where they're known.</summary>
    public CpuSettings KnownSettings { get; }

    /// <summary>The line gives the size of its parameter (lda.w).</summary>
    internal bool HasSize => _size != null;

    internal Line(ICpuOpCode opCode, SourceFilePosition source, Procedure proc, ICpu cpu, IExpressionEvaluator expressionEvaluator, int address, string[] parts, CompileState state, int? size = null)
    {
        _cpu = cpu;
        _expressionEvaluator = expressionEvaluator;
        Procedure = proc;
        _opCode = opCode;
        _toParse = string.Join(' ', parts);
        _original = _toParse;
        Params = _toParse;
        Address = address;
        Source = source;
        _debugData = state.GetDebugData();
        _state = state;
        _size = size;

        var settings = proc.SettingsFor(cpu);
        Settings = settings.Compile;
        KnownSettings = settings.Known;
    }

    /// <summary>
    /// Removes spaces from the parameters so the addressing mode templates match, but keeps them inside a
    /// character or string literal, eg `cmp #' '`.
    /// </summary>
    internal static string RemoveSpaces(string parameters)
    {
        if (!parameters.Contains(' '))
            return parameters;

        var sb = new System.Text.StringBuilder(parameters.Length);
        char? quote = null;

        for (var i = 0; i < parameters.Length; i++)
        {
            var c = parameters[i];

            if (quote != null)
            {
                sb.Append(c);

                if (c == '\\' && i + 1 < parameters.Length)
                    sb.Append(parameters[++i]); // escaped character, eg '\''
                else if (c == quote)
                    quote = null;

                continue;
            }

            if (c is '\'' or '"')
                quote = c;

            if (c != ' ')
                sb.Append(c);
        }

        return sb.ToString();
    }

    public void ProcessParts(bool finalParse)
    {
        // check if the params have a label
        var thisParams = Params;
        List<string> labels = null;
        var idx = thisParams.IndexOf(": ");

        if (idx != -1)
            labels = new List<string>();

        while (idx != -1)
        {
            labels.Add(thisParams[..idx]); // removes :
            thisParams = thisParams[(idx + 1)..];
            idx = thisParams.IndexOf(": ");
        }

        thisParams = RemoveSpaces(thisParams);

        // one whose syntax matched, but whose value didn't fit only because a name isn't known yet
        (CpuInstruction Instruction, int[] Sizes)? unresolved = null;

        var possible = _opCode.Instructions
            .Select(i => (Instruction: i, Sizes: ParameterCompiler.Sizes(i.Mode, Settings, _size)))
            .Where(i => i.Sizes != null)
            .ToArray();

        if (possible.Length == 0)
            throw new CannotCompileException(this, $"'{_opCode.Code.ToLower()}' doesn't have a {_size} byte parameter on the {_cpu.Name}.");

        foreach (var (instruction, sizes) in possible)
        {
            try
            {
                var compileResult = ParameterCompiler.Compile(instruction, sizes, thisParams, this, _expressionEvaluator, Procedure.Variables, finalParse);
                if (compileResult.Data != null)
                {
                    RequiresReval = compileResult.RequiresRecalc;

                    if (finalParse && RequiresReval)
                    {
                        // a name that was found but is private says so, rather than "unknown"
                        if (_expressionEvaluator is ExpressionEvaluator { HiddenReasons.Count: > 0 } evaluator)
                            throw new CannotCompileException(this, $"{string.Join("; ", evaluator.HiddenReasons)}.");

                        throw new CannotCompileException(this, $"Unknown label within '{_toParse}'{Compiler.StructPointerHint(Regex.Matches(_toParse, @"[\w:]+").Select(m => m.Value), Procedure.Variables)}");
                    }

                    SetData(instruction, compileResult.Data, labels);

                    if (!RequiresReval)
                        CheckVram(thisParams, instruction.Mode);

                    // once every name is known, which for most lines is the first pass: only lines that aren't get a final one
                    if (!RequiresReval && instruction.Mode.IsImmediate && compileResult.Data.Length == 1)
                        WarnImmediateVariables(thisParams);

                    return;
                }

                if (!finalParse && compileResult.RequiresRecalc)
                    unresolved ??= (instruction, sizes);
            }
            catch (BranchOutOfRangeException ex)
            {
                throw new CompilerBranchToFarException(this, ex.Message);
            }
            catch (ExpressionEvaluatorSyntaxErrorException ex)
            {
                throw new UnknownSymbolException(this, ex.Message);
            }
        }

        // On an early pass a name that isn't known yet is a two byte placeholder, so a mode that only takes a byte
        // (#x, (x),y, ...) rejects it, and with no wider mode for that syntax nothing compiled. The syntax fixes the
        // size, so use that mode with a placeholder and let the final pass work out the value, or say why it can't.
        if (unresolved is { } placeholder)
        {
            RequiresReval = true;
            SetData(placeholder.Instruction, new byte[placeholder.Sizes.Sum()], labels);
            return;
        }

        // a private name gives an unknown value, which may not fit the operand, so say why
        if (_expressionEvaluator is ExpressionEvaluator { HiddenReasons.Count: > 0 } hidden)
            throw new CannotCompileException(this, $"Cannot compile line '{_original}': {string.Join("; ", hidden.HiddenReasons)}.");

        // a variable outside zero page as an immediate: its address doesn't fit in a byte
        var (name, variable) = ImmediateVariables(thisParams).FirstOrDefault();
        if (variable != null)
            throw new CannotCompileException(this, $"'{name}' is a variable at ${variable.Value:X4}, so '{thisParams}' is its address, which doesn't fit in a byte. " +
                $"Use '{_opCode.Code.ToLower()} {name}' for its value, or '#<{name}' for the address's low byte.");

        // too big for how the CPU is set here, but not for how it could be
        foreach (var (instruction, sizes) in possible)
        {
            if (_size != null || !instruction.Mode.IsImmediate || instruction.Mode.Parameters[0] is not { SizedBy: { } setting } parameter ||
                !ParameterCompiler.Matches(instruction.Mode, thisParams))
                continue;

            var bigger = setting.Values.Where((_, i) => parameter.Sizes[i] > sizes[0]).FirstOrDefault();
            if (bigger != null)
                throw new CannotCompileException(this, $"'{thisParams}' doesn't fit in {(sizes[0] == 1 ? "a byte" : $"{sizes[0]} bytes")}, and {setting.Name} is {setting.Values[Settings[setting] ?? 0].Text} here. " +
                    $"Put '{bigger.Code}' or '.{bigger.Word}' before it if it's {bigger.Text}. A .proc starts with it at {setting.Values[0].Text} unless it says otherwise.");
        }

        // written in a way this CPU doesn't have, but another does. eg lda [$12]
        if (!_opCode.Instructions.Any(i => ParameterCompiler.Matches(i.Mode, thisParams)))
        {
            var other = CpuFactory.All.FirstOrDefault(i => i.OpCodes.TryGetValue(_opCode.Code.ToLowerInvariant(), out var opCode) &&
                opCode.Instructions.Any(j => ParameterCompiler.Matches(j.Mode, thisParams)));

            if (other != null)
                throw new CannotCompileException(this, $"The {_cpu.Name} doesn't have '{_opCode.Code.ToLower()} {_original}', but the {other.Name} does. {_state.Target.HowToSet("cpu", other.Name)}");
        }

        // a VRAM address is usually too big for any mode, so say that rather than just that it didn't compile
        if (!thisParams.StartsWith('#'))
            CheckVram(thisParams, AccessMode.Absolute);

        throw new CannotCompileException(this, $"Cannot compile line '{_original}'");
    }

    // The names in an operand, but not one after '<' or '>' (with brackets between, eg '<(name+4)'), which ask for part
    // of an address, or part of a number ($ff, 0x1f) or a character
    private static readonly Regex _operandNames = new(@"(?<![\w$%'""<>:.])(?<![<>]\(+)[A-Za-z_][\w:]*", RegexOptions.Compiled);

    // The variables (.var, .padvar, and .constvar, a typed alias for a fixed address) an immediate operand uses as they
    // are, so it's their address. Not constants (.const), labels or the machine's names, which are often meant as
    // numbers (eg DC_SEL_2).
    private IEnumerable<(string Name, IAsmVariable Variable)> ImmediateVariables(string operand)
    {
        if (!operand.StartsWith('#'))
            yield break;

        foreach (Match match in _operandNames.Matches(operand[1..]))
        {
            if (Procedure.Variables.TryGetValue(match.Value, Source, out var variable) && IsVariable(variable))
                yield return (match.Value, variable);
        }
    }

    // A name in VRAM (.vramvar) used as an address the CPU reads or writes. Its address is fine as a number: after '<'
    // or '>', in an immediate, or in an expression for VERA's address registers.
    private void CheckVram(string operand, AccessMode mode)
    {
        if (mode.IsImmediate)
            return;

        foreach (Match match in _operandNames.Matches(operand))
        {
            if (Procedure.Variables.TryGetValue(match.Value, Source, out var variable) && variable is AsmVariable { Vram: true })
                throw new CannotCompileException(this, $"'{match.Value}' is in VRAM at ${variable.Value:X5}, which the CPU can't read or write directly. " +
                    $"Point VERA at it instead, eg 'lda #<{match.Value}' then 'sta VERA:ADDRx_L'.");
        }
    }

    private static bool IsVariable(IAsmVariable variable) =>
        variable is AsmVariable { OperandLabel: false, SourceFilePosition: not null, Vram: false } v &&
        v.VariableDataType is not (VariableDataType.Constant or VariableDataType.ProcStart or VariableDataType.ProcEnd or
            VariableDataType.SegmentStart or VariableDataType.LabelPointer);

    // a zero page variable as an immediate fits in a byte, so it builds: warn, once for the line and name
    private void WarnImmediateVariables(string operand)
    {
        foreach (var (name, variable) in ImmediateVariables(operand))
        {
            if (_state.Warnings.OfType<ImmediateVariableWarning>().Any(w => w.Source.Name == Source.Name && w.Source.LineNumber == Source.LineNumber && w.Name == name))
                continue;

            _state.Warnings.Add(new ImmediateVariableWarning(Source, _opCode.Code.ToLower(), operand, name, variable.Value));
        }
    }

    // How the CPU has to be set for this to do what was meant, for the debugger. Only for the settings that change what the
    // instruction does, and where they're known. An immediate always is, as if it's the wrong size what follows it is wrong too
    private uint NeededSettings(CpuInstruction instruction, int size)
    {
        var needed = CpuSettings.Unknown(_cpu.Settings);

        foreach (var setting in instruction.UsesSettings)
            needed = needed.With(setting, KnownSettings[setting]);

        if (instruction.Mode.Parameters is [{ SizedBy: { } sizedBy } parameter])
            needed = needed.With(sizedBy, Enumerable.Range(0, parameter.Sizes.Count).First(i => parameter.Sizes[i] == size));

        return CodeSettings.ForNeeds(needed);
    }

    // The opcode plus its operand, and any inline labels on the operand.
    private void SetData(CpuInstruction instruction, byte[] operand, List<string> labels)
    {
        var currentLength = Data.Length;

        Instruction = instruction;
        Data = instruction.OpCode.Concat(operand).ToArray();
        DebugData = new uint[Data.Length];
        DebugData[0] = _debugData | NeededSettings(instruction, operand.Length);
        for (var j = 1; j < Data.Length; j++)
            DebugData[j] = _debugData & 0xfffffffe;

        if (currentLength != 0 && currentLength != Data.Length)
            throw new CannotCompileException(this, $"Fatal error. While parsing '{_toParse}' the opcode data length has changed.");

        if (labels == null)
            return;

        if (operand.Length == 0)
            throw new LabelOutOfBoundsException(this, "Cannot apply inline labels to a opcode that doesn't have parameters.");

        var operandAddress = Address + instruction.OpCode.Count;

        foreach (var l in labels.Select(l => l.Trim()))
        {
            // operand labels are private outside their scope, .export opens them up
            var keyword = l.TrimStart('<', '>').Split(' ', '\t')[0];
            if (l.Contains(' ') && Variables.ReservedNames.Contains(keyword))
                throw new LabelOutOfBoundsException(this, $"Operand labels can't be {keyword}, they're private to their procedure. Use .export to make one visible.");

            if (l.StartsWith('<'))
            {
                _state.Procedure.Variables.SetValue(l[1..], operandAddress, VariableDataType.Byte, false, position: Source, operandLabel: true);
            }
            else if (l.StartsWith('>'))
            {
                if (operand.Length < 2)
                    throw new LabelOutOfBoundsException(this, "Cannot use '>' to define a inline label for a opcode that takes a byte.");

                _state.Procedure.Variables.SetValue(l[1..], operandAddress + 1, VariableDataType.Byte, false, position: Source, operandLabel: true);
            }
            else
            {
                var destType = operand.Length == 1 ? VariableDataType.Byte : VariableDataType.Ushort;
                _state.Procedure.Variables.SetValue(l, operandAddress, destType, false, position: Source, operandLabel: true);
            }
        }
    }

    public void WriteToConsole(IEmulatorLogger logger)
    {
        logger.Log($"${Address:X4}:{(RequiresReval ? "* " : "  ")}{string.Join(", ", Data.Select(a => $"${a:X2}")),-22}");
        logger.LogLine($"{_opCode.Code}\t{Params}");
    }
}

public class LabelOutOfBoundsException(IOutputData line, string message) : CompilerLineException(line, message);