using BitMagic.Common;
using BitMagic.Compiler.Warnings;
using BitMagic.Machines;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.Linq;

namespace BitMagic.Compiler;

public class CompileState
{
    [JsonProperty]
    public Dictionary<string, Segment> Segments { get; set; } = new Dictionary<string, Segment>();

    [JsonProperty]
    internal Segment Segment { get; set; }
    [JsonProperty]
    internal Scope Scope { get; set; }
    [JsonProperty]
    public Procedure Procedure { get; internal set; }
    [JsonProperty]
    public Variables Globals { get; internal set; }
    [JsonProperty]
    internal int AnonCounter { get; set; }
    [JsonProperty]
    public List<string> Files { get; set; } = new List<string>();

    [JsonProperty]
    public ScopeFactory ScopeFactory { get; set; }

    public IExpressionEvaluator Evaluator { get; internal set; }

    /// <summary>
    /// A separate evaluator over this state's names, for evaluating outside the compile (eg the hover) without
    /// disturbing <see cref="Evaluator"/>, which remembers what it last evaluated and isn't thread safe.
    /// </summary>
    public IExpressionEvaluator CreateEvaluator() => new ExpressionEvaluator(this);

    public List<CompilerWarning> Warnings { get; } = new List<CompilerWarning>();

    // the scope and procedure a .scope was opened from when it was inside a procedure, so .endscope can go back to it
    [JsonIgnore]
    internal Stack<(Scope Scope, Procedure Procedure)> ScopeStack { get; } = new Stack<(Scope Scope, Procedure Procedure)>();

    // the procedure in force after each line of the code, by line number; index 0 is before the first line
    [JsonIgnore]
    internal List<Procedure> LineProcedures { get; } = new List<Procedure>();

    /// <summary>
    /// The procedure a line of the compiled code is in, for every line: directives, labels, blank lines and
    /// comments as well as code. A line that opens a procedure or scope is in the new one, a line that closes
    /// one is in the outer one. Null if the line number is past the end of the code.
    /// </summary>
    public Procedure ProcedureAt(int lineNumber) =>
        lineNumber >= 0 && lineNumber < LineProcedures.Count ? LineProcedures[lineNumber] : null;

    /// <summary>The .proc a name is for, or null if it's something else. An export is another name for one.</summary>
    public Procedure FindProcedure(IAsmVariable definition)
    {
        if (definition is AsmVariable { AliasOf: { } name } && Globals.TryGetValueIgnoringVisibility(name, new SourceFilePosition(), out var original))
            definition = original;

        return Find(Segments.Values.SelectMany(i => i.DefaultProcedure.Values));

        Procedure Find(IEnumerable<Procedure> procedures)
        {
            foreach (var procedure in procedures)
            {
                if (procedure.Name == definition.Name && procedure.Routine != null && procedure.Parent != null &&
                    procedure.Parent.Variables.Values.TryGetValue(procedure.Name, out var own) && ReferenceEquals(own, definition))
                    return procedure;

                if (Find(procedure.Procedures) is { } nested)
                    return nested;
            }

            return null;
        }
    }

    public bool ZpParse { get; set; }

    /// <summary>The machine and CPU the code is for. Null if it isn't from this compiler.</summary>
    [JsonIgnore]
    public Target Target { get; internal set; }

    [JsonIgnore]
    public ICpu Cpu => Target?.Cpu;

    // the struct being defined, between .struct and .endstruct
    [JsonIgnore]
    internal Compiler.StructInProgress Struct { get; set; }

    // Structs defined outside zero page, seen in the ZP pass. That pass skips everything outside zero page, so
    // can't put them in their scope, but a zero page variable may use one as its type.
    [JsonIgnore]
    internal Dictionary<string, StructDefinition> ZpPassStructs { get; } = new Dictionary<string, StructDefinition>();

    public bool NoStop { get; set; }
    public bool StopNext { get; set; }
    public bool Breakpoint { get; set; }
    public uint? DebugActionId { get; set; }

    // returns collected state that is emitted on a line of code or data
    public uint GetDebugData()
    {
        var toReturn = (Breakpoint ? DebugConstants.Breakpoint : 0u) +
                       (StopNext ? 0u : (NoStop ? DebugConstants.NoStop : 0u)) +
                       (DebugActionId != null ? DebugConstants.DebugAction : 0u);

        Breakpoint = false;
        StopNext = false;

        // the action's own id, so the debugger finds it in the DebugActionManager. That's shared by every compile in a
        // session, so a counter of this compile's actions would point at another file's after the first.
        if (DebugActionId != null)
        {
            toReturn |= (DebugActionId.Value << DebugConstants.DebugActionShift);
            DebugActionId = null;
        }

        return toReturn;
    }

    public CompileState(Variables globals, string defaultFileName)
    {
        Globals = globals;
        ScopeFactory = new ScopeFactory(Globals);
        Evaluator = new ExpressionEvaluator(this);

        Segment = new Segment(Globals, true, 0x801, "Main", defaultFileName);
        Segments.Add(Segment.Name, Segment);
        Scope = ScopeFactory.GetScope($"Main");
        Procedure = Segment.GetDefaultProcedure(this);
    }
}
