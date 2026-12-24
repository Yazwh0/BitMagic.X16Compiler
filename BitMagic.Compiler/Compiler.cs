using BitMagic.Common;
using BitMagic.Compiler.Exceptions;
using BitMagic.Compiler.Files;
using BitMagic.Compiler.Warnings;
using BitMagic.Cpu;
using BitMagic.Machines;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace BitMagic.Compiler;

public class Compiler
{
    private readonly Project _project;
    private readonly Dictionary<string, ICpuOpCode> _opCodes = new Dictionary<string, ICpuOpCode>();
    private readonly CommandParser _commandParser;
    private readonly IEmulatorLogger _logger;
    private readonly DebugActionManager _debugActionManager;
    public static readonly string AnonymousLabel = "_";
    private static Regex _variableType = new Regex("(?<typename>(?i:byte|sbyte|short|ushort|int|uint|long|ulong|string|proc|ptr))(\\[(?<size>\\d+)\\])?(?:\\s+(?<modifier>ptr))?", RegexOptions.Compiled);

    public Compiler(Project project, DebugActionManager debugActionManager, IEmulatorLogger logger)
    {
        _project = project;

        _commandParser = CreateParser();
        _debugActionManager = debugActionManager;
        _logger = logger;
    }

    public Compiler(string code, DebugActionManager debugActionManager, IEmulatorLogger logger)
    {
        _project = new Project();

        _project.Code = new StaticTextFile(code);
        _commandParser = CreateParser();
        _debugActionManager = debugActionManager;
        _logger = logger;
    }

    // The `public` / `private` keyword CommandParser took off the front of the line, or the
    // default if there wasn't one.
    private static Visibility TakeVisibility(IDictionary<string, string> dict, Visibility defaultVisibility)
    {
        if (!dict.TryGetValue("visibility", out var keyword))
            return defaultVisibility;

        dict.Remove("visibility");
        return keyword == "private" ? Visibility.Private : Visibility.Public;
    }

    // A declaration with no keyword takes the scope's default, see `.scope private name`.
    private static Visibility TakeVisibility(IDictionary<string, string> dict, CompileState state) =>
        TakeVisibility(dict, state.Scope.DefaultVisibility);

    private static string Keyword(Visibility visibility) => visibility == Visibility.Private ? "private" : "public";

    private static void CheckNotReserved(IDictionary<string, string> dict, SourceFilePosition source, string what)
    {
        if (dict.TryGetValue("name", out var name) && Variables.ReservedNames.Contains(name))
            throw new GeneralCompilerException(source, $"A {what} can't be public or private, and '{name}' can't be used as a name.");
    }

    // .segment defines a segment and switches to it, .segmentdefine only defines it
    private void ProcessSegment(IDictionary<string, string> dict, CompileState state, SourceFilePosition source, bool switchTo)
    {
        CheckNotReserved(dict, source, "segment");

        var verb = switchTo ? ".segment" : ".segmentdefine";

        // a scope belongs to the code being written, not the segment, so it's given when switching
        dict.TryGetValue("scope", out var scopeName);
        if (!switchTo && !string.IsNullOrWhiteSpace(scopeName))
            throw new GeneralCompilerException(source, $"'.segmentdefine' doesn't take a scope, give it on '.segment' when switching to '{dict["name"]}'.");

        Segment segment;
        bool newSegment;
        if (state.Segments.ContainsKey(dict["name"]))
        {
            segment = state.Segments[dict["name"]];
            newSegment = false;
        }
        else
        {
            segment = new Segment(state.Globals, dict["name"]) { Defined = source };
            newSegment = true;
        }

        if (dict.ContainsKey("address"))
        {
            var address = NumberParameter(verb, dict, "address", source);

            if (address != segment.StartAddress)
            {
                if (segment.ExplicitAddress)
                    throw new GeneralCompilerException(source, $"Cannot modify segment start address when it was already explicitly set. {segment.Name} Current: 0x{segment.StartAddress:X4} Requested: 0x{address:X4}");

                foreach (var proc in segment.DefaultProcedure)
                {
                    if (proc.Value.HasData)
                        throw new GeneralCompilerException(source, $"Cannot modify segment start address when it already has data. {segment.Name} Current: 0x{segment.StartAddress:X4} Requested: 0x{address:X4}");

                    if (proc.Value.Variables.Values.Any())
                        throw new GeneralCompilerException(source, $"Cannot modify segment start address when it already has variables. {segment.Name} Current: 0x{segment.StartAddress:X4} Requested: 0x{address:X4}");
                }
            }

            segment.Address = address;
            segment.StartAddress = segment.Address;
            segment.ExplicitAddress = true;
        }
        else
        {
            if (newSegment)
            {
                segment.Address = state.Segment.Address; // continue from the current segment
                segment.StartAddress = segment.Address;
                segment.ContinuedFrom = state.Segment.Name;
            }
        }

        //if (newSegment)
        //    Console.WriteLine($"{state.ZpParse} Creating Segment : {segment.Name} 0x{segment.StartAddress:X4}");

        if (dict.ContainsKey("maxsize"))
        {
            segment.MaxSize = NumberParameter(verb, dict, "maxsize", source);
        }

        if (dict.ContainsKey("filename"))
        {
            var filename = dict["filename"];

            if (filename.StartsWith('"') && filename.EndsWith('"'))
                filename = filename[1..^1];

            segment.Filename = filename;
        }
        else
        {
            if (newSegment)
                segment.Filename = ":" + segment.Name; // todo: find a better way to inform the writer that this segment isn't to be written.
        }

        if (newSegment)
            state.Segments.Add(dict["name"], segment);

        // .segmentdefine only defines it, the current segment stays as it is
        if (!switchTo)
            return;

        state.Segment = segment;

        // if we're parsing ZP segmentents only, jump out
        if (segment.StartAddress > 0x100 && state.ZpParse)
            return;

        // the scope is only for this switch, the segment doesn't keep it
        state.Scope = state.ScopeFactory.GetScope(string.IsNullOrWhiteSpace(scopeName) ? "Main" : scopeName);
        state.Procedure = state.Segment.GetDefaultProcedure(state);
        state.ScopeStack.Clear();
    }

    private CommandParser CreateParser() => CommandParser.Parser()
            .WithLabel((label, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                var l = label[1..^1].Trim();

                if (l.Contains(' '))
                    throw new GeneralCompilerException(source, "Labels cannot contain a space.");

                if (string.IsNullOrWhiteSpace(l))
                    l = AnonymousLabel;

                state.Procedure.Variables.SetValue(l, state.Segment.Address, VariableDataType.LabelPointer, false, position: source);
            })
            //.WithParameters(".scopedelimiter",  (dict, state, source) =>
            //{

            //}, new[] { "delimiter" })
            .WithParameters(".machine", (dict, state, source) =>
            {
                var newMachine = MachineFactory.GetMachine(dict["name"]);

                if (newMachine == null)
                    throw new MachineNotKnownException(source, dict["name"]);

                if (_project.Machine != null && newMachine.Name != _project.Machine.Name && newMachine.Version != _project.Machine.Version)
                    throw new MachineAlreadySetException(source, _project.Machine.Name, dict["name"]);

                if (_project.Machine == null)
                {
                    _project.Machine = newMachine;
                }

                InitFromMachine(state);

            }, new[] { "name" })
            .WithParameters(".cpu", (dict, state, source) =>
            {
                var machine = new NoMachine();
                var cpu = CpuFactory.GetCpu(dict["name"]);

                if (cpu == null)
                    throw new CpuNotKnownException(source, dict["name"]);

                machine.Cpu = cpu;

                _project.Machine = machine;

                InitFromMachine(state);

            }, new[] { "name" })
            .WithParameters(".segment", (dict, state, source) => ProcessSegment(dict, state, source, true),
                new[] { "name", "address", "maxsize", "filename", "scope" })
            // defines a segment without switching to it, '!segment' in the template engine becomes this
            .WithParameters(".segmentdefine", (dict, state, source) => ProcessSegment(dict, state, source, false),
                new[] { "name", "address", "maxsize", "filename", "scope" })
            .WithParameters(".endsegment", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                state.Segment = state.Segments["Main"];
                state.Scope = state.ScopeFactory.GetScope("Main");
                state.Procedure = state.Segment.GetDefaultProcedure(state);
                state.ScopeStack.Clear();
            })
            .WithParameters(".scope", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                //state.Procedures.Push(state.Procedure);

                // `.scope private name` makes names in the scope private unless marked public
                var hasKeyword = dict.ContainsKey("visibility");
                var visibility = TakeVisibility(dict, Visibility.Public);

                if (dict.TryGetValue("name", out var reserved) && Variables.ReservedNames.Contains(reserved))
                    throw new GeneralCompilerException(source, $"'{reserved}' can't be used as a name.");

                if (!dict.ContainsKey("name") && hasKeyword)
                    throw new GeneralCompilerException(source, $"A {Keyword(visibility)} scope needs a name.");

                string name = dict.ContainsKey("name") ? dict["name"] : $"Scope_{state.AnonCounter}";

                // a scope opened inside a procedure nests, so its .endscope goes back to that procedure
                if (!state.Procedure.Anonymous)
                    state.ScopeStack.Push((state.Scope, state.Procedure));

                state.Scope = state.ScopeFactory.GetScope(name, out var isNew);

                // the first time a scope is opened sets its default, after that a keyword has to agree
                if (hasKeyword)
                {
                    if (isNew)
                        state.Scope.DefaultVisibility = visibility;
                    else if (state.Scope.DefaultVisibility != visibility)
                        throw new GeneralCompilerException(source, $"Scope '{name}' was opened {Keyword(state.Scope.DefaultVisibility)}, so can't be reopened as {Keyword(visibility)}.");
                }

                state.Procedure = state.Segment.GetDefaultProcedure(state); // state.Procedure.GetProcedure($"{name}_Proc", state.Segment.Address, state.Scope);
                state.AnonCounter++;

            }, new[] { "name" }, allowVisibility: true)
            .WithParameters(".endscope", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                if (state.ScopeStack.Count > 0)
                {
                    (state.Scope, state.Procedure) = state.ScopeStack.Pop();
                    return;
                }

                if (!state.Procedure.Anonymous)
                {
                    state.Warnings.Add(new UnmatchedEndProcWarning(source));
                }

                var proc = state.Procedure.Parent;
                if (proc == null)
                {
                    proc = state.Segment.GetDefaultProcedure(state);
                }

                state.Scope = proc.Scope;
                state.Procedure = proc;

            })
            .WithParameters(".proc", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                // only an explicit `private` needs a name; an unnamed proc in a private scope is fine
                var explicitPrivate = dict.TryGetValue("visibility", out var keyword) && keyword == "private";
                var visibility = TakeVisibility(dict, state);

                if (!dict.ContainsKey("name") && explicitPrivate)
                    throw new GeneralCompilerException(source, "A private procedure needs a name.");

                var name = dict.ContainsKey("name") ? dict["name"] : $"UnnamedProc_{state.AnonCounter++}";

                state.Procedure = state.Procedure.GetProcedure(name, state.Segment.Address, visibility, source);

            }, new[] { "name" }, allowVisibility: true)
            .WithParameters(".entry", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                var proc = state.Procedure;
                if (proc.Anonymous || proc.Parent == null)
                    throw new GeneralCompilerException(source, ".entry can only be used inside a .proc.");

                if (proc.HasEntry)
                    throw new GeneralCompilerException(source, $"Procedure '{proc.Name}' already has an .entry.");

                // The proc's name is defined in its parent. Move it here, so calls land on the entry and any code
                // above it can only be fallen into. Updated in place to keep its visibility and source position.
                if (!proc.Parent.Variables.Values.TryGetValue(proc.Name, out var variable) || variable is not AsmVariable entry)
                    throw new GeneralCompilerException(source, $"Cannot find the definition of procedure '{proc.Name}'.");

                entry.Value = state.Segment.Address;
                proc.HasEntry = true;
            })
            .WithParameters(".endproc", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                if (!state.Procedure.Variables.HasValue("endproc"))
                    state.Procedure.Variables.SetValue("endproc", state.Segment.Address, VariableDataType.ProcEnd, false, position: source);

                if (state.Procedure.Anonymous)
                    state.Warnings.Add(new EndProcOnAnonymousWarning(source));

                var proc = state.Procedure.Parent;
                if (proc == null)
                {
                    proc = state.Segment.GetDefaultProcedure(state);
                    state.Warnings.Add(new UnmatchedEndProcWarning(source));
                }

                state.Scope = proc.Scope;
                state.Procedure = proc;
            })
            .WithAssignment(".debugalias", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                if (!dict.ContainsKey("type"))
                    throw new UnknownDataTypeCompilerException(source, "Missing type");

                var typenameResult = _variableType.Matches(dict["type"]);
                if (typenameResult.Count == 0)
                    throw new GeneralCompilerException(source, $"Cannot parse '{dict["type"]}' into a typename");

                var match = typenameResult.First();

                var typename = match.Groups["typename"].Value;
                var sizeString = match.Groups["size"].Value;
                var ptr = match.Groups["modifier"].Value;

                if (string.IsNullOrWhiteSpace(typename))
                    throw new GeneralCompilerException(source, $"Cannot parse '{dict["type"]}' into a typename");

                typename = typename.ToLower();

                int size = 0;
                bool isArray = !string.IsNullOrWhiteSpace(sizeString);
                if (isArray && !int.TryParse(sizeString, out size))
                {
                    throw new GeneralCompilerException(source, $"Cannot parse {sizeString} into a int");
                }

                // add the variable pointing at the data
                var name = dict["name"];
                var variableType = (typename + ptr) switch
                {
                    "byte" => VariableDataType.Byte,
                    "sbyte" => VariableDataType.Sbyte,
                    "short" => VariableDataType.Short,
                    "ushort" => VariableDataType.Ushort,
                    "int" => VariableDataType.Int,
                    "uint" => VariableDataType.Uint,
                    "long" => VariableDataType.Long,
                    "ulong" => VariableDataType.Ulong,
                    "proc" => VariableDataType.ProcStart,
                    "string" => !isArray ? VariableDataType.String : VariableDataType.FixedStrings,

                    "ptr" => VariableDataType.Ptr,

                    "byteptr" => VariableDataType.BytePtr,
                    "sbyteptr" => VariableDataType.SbytePtr,
                    "shortptr" => VariableDataType.ShortPtr,
                    "ushortptr" => VariableDataType.UshortPtr,
                    "intptr" => VariableDataType.IntPtr,
                    "uintptr" => VariableDataType.UintPtr,
                    "longptr" => VariableDataType.LongPtr,
                    "ulongptr" => VariableDataType.UlongPtr,
                    "stringptr" => !isArray ? VariableDataType.StringPtr : VariableDataType.FixedStringsPtr,
                    _ => throw new UnknownDataTypeCompilerException(source, $"Unhandled type {typename}")
                };

                if (variableType == VariableDataType.FixedStrings)
                    isArray = false;

                size = size == 0 ? 1 : size;

                state.Procedure.Variables.SetDebuggerValue(name, dict["value"], variableType, size, isArray);
            }, true)
            .WithAssignment(".const", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                var variables = state.Procedure.Variables;
                var src = source;
                var visibility = TakeVisibility(dict, state);

                if (!dict.TryGetValue("value", out var firstValue) || string.IsNullOrWhiteSpace(firstValue))
                    throw new GeneralCompilerException(source, $"'.const {dict["name"]}' needs a value, eg '.const {dict["name"]} = 1'.");

                // several on one line, eg '.const height=25, cells=width*height'
                foreach (var (name, value) in ConstList(dict["name"], firstValue, source))
                {
                    var eval = (bool final) => state.Evaluator.Evaluate(value, src, variables, -1, final);

                    var (address, requiresReval) = eval(false);

                    state.Procedure.Variables.SetValue(name, address, VariableDataType.Constant, requiresReval, evaluate: eval, position: source, visibility: visibility);
                }
            }, false, allowVisibility: true)
            .WithAssignment(".export", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                var visibility = TakeVisibility(dict, Visibility.Public);

                if (!dict.TryGetValue("name", out var name) || string.IsNullOrWhiteSpace(name) || !dict.TryGetValue("value", out var target) || string.IsNullOrWhiteSpace(target))
                    throw new GeneralCompilerException(source, "Expected '.export [public|private] name value'.");

                var alias = new ExportVariable(name.Trim(), target.Trim(), state.Procedure.Variables, state.Scope.Variables, state.Evaluator, visibility, source);

                // resolve now if we can, so the alias has its final value (and size) from the start
                var (value, requiresReval) = alias.Evaluate(false);
                if (!requiresReval)
                {
                    alias.Value = value;
                    alias.RequiresReval = false;
                }

                state.Procedure.Variables.Add(alias);
            }, false, allowVisibility: true)
            .WithAssignment(".constvar", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                if (!dict.ContainsKey("type"))
                    throw new UnknownDataTypeCompilerException(source, "Missing type");

                var typenameResult = _variableType.Matches(dict["type"]);
                if (typenameResult.Count == 0)
                    throw new GeneralCompilerException(source, $"Cannot parse '{dict["type"]}' into a typename");

                var match = typenameResult.First();

                var typename = match.Groups["typename"].Value;
                var sizeString = match.Groups["size"].Value;
                var ptr = match.Groups["modifier"].Value;

                if (string.IsNullOrWhiteSpace(typename))
                    throw new GeneralCompilerException(source, $"Cannot parse '{dict["type"]}' into a typename");

                typename = typename.ToLower();

                int size = 0;
                bool isArray = !string.IsNullOrWhiteSpace(sizeString);
                if (isArray && !int.TryParse(sizeString, out size))
                {
                    throw new GeneralCompilerException(source, $"Cannot parse {sizeString} into a int");
                }

                // find value
                string value;
                if (dict.ContainsKey("value"))
                {
                    value = dict["value"];
                }
                else
                {
                    value = "0";
                }

                // add the variable pointing at the data
                var name = dict["name"];
                var variableType = (typename + ptr) switch
                {
                    "byte" => VariableDataType.Byte,
                    "sbyte" => VariableDataType.Sbyte,
                    "short" => VariableDataType.Short,
                    "ushort" => VariableDataType.Ushort,
                    "int" => VariableDataType.Int,
                    "uint" => VariableDataType.Uint,
                    "long" => VariableDataType.Long,
                    "ulong" => VariableDataType.Ulong,
                    "proc" => VariableDataType.ProcStart,
                    "string" => !isArray ? VariableDataType.String : VariableDataType.FixedStrings,

                    "ptr" => VariableDataType.Ptr,

                    "byteptr" => VariableDataType.BytePtr,
                    "sbyteptr" => VariableDataType.SbytePtr,
                    "shortptr" => VariableDataType.ShortPtr,
                    "ushortptr" => VariableDataType.UshortPtr,
                    "intptr" => VariableDataType.IntPtr,
                    "uintptr" => VariableDataType.UintPtr,
                    "longptr" => VariableDataType.LongPtr,
                    "ulongptr" => VariableDataType.UlongPtr,
                    "stringptr" => !isArray ? VariableDataType.StringPtr : VariableDataType.FixedStringsPtr,
                    _ => throw new UnknownDataTypeCompilerException(source, $"Unhandled type {typename}")
                };


                if (variableType == VariableDataType.FixedStrings)
                    isArray = false;

                size = size == 0 ? 1 : size;

                var variables = state.Procedure.Variables;
                var src = source;

                var eval = (bool final) => state.Evaluator.Evaluate(value, src, variables, -1, final);

                var (address, requiresReval) = eval(false);

                state.Procedure.Variables.SetValue(name, address, variableType, requiresReval, size, isArray, evaluate: eval, position: source, visibility: TakeVisibility(dict, state), hideInVariables: true);

            }, true, allowVisibility: true)
            .WithAssignment(".var", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                if (!dict.ContainsKey("type"))
                    throw new UnknownDataTypeCompilerException(source, "Missing type");

                var typenameResult = _variableType.Matches(dict["type"]);
                if (typenameResult.Count == 0)
                    throw new GeneralCompilerException(source, $"Cannot parse '{dict["type"]}' into a typename");

                var match = typenameResult.First();

                var typename = match.Groups["typename"].Value;
                var sizeString = match.Groups["size"].Value;
                var ptr = match.Groups["modifier"].Value;

                if (string.IsNullOrWhiteSpace(typename))
                    throw new GeneralCompilerException(source, $"Cannot parse '{dict["type"]}' into a typename");

                typename = typename.ToLower();

                int size = 1;
                bool isArray = !string.IsNullOrWhiteSpace(sizeString);
                if (isArray && !int.TryParse(sizeString, out size))
                {
                    throw new GeneralCompilerException(source, $"Cannot parse {sizeString} into a int");
                }

                // find value
                string value;
                if (dict.ContainsKey("value"))
                {
                    value = dict["value"];
                }
                else
                    value = "0";

                // add the variable pointing at the data
                var name = dict["name"];
                var variableType = (typename + ptr) switch
                {
                    "byte" => VariableDataType.Byte,
                    "sbyte" => VariableDataType.Sbyte,
                    "short" => VariableDataType.Short,
                    "ushort" => VariableDataType.Ushort,
                    "int" => VariableDataType.Int,
                    "uint" => VariableDataType.Uint,
                    "long" => VariableDataType.Long,
                    "ulong" => VariableDataType.Ulong,
                    "string" => VariableDataType.FixedStrings,
                    "proc" => VariableDataType.ProcStart,

                    "ptr" => VariableDataType.Ptr,

                    "byteptr" => VariableDataType.BytePtr,
                    "sbyteptr" => VariableDataType.SbytePtr,
                    "shortptr" => VariableDataType.ShortPtr,
                    "ushortptr" => VariableDataType.UshortPtr,
                    "intptr" => VariableDataType.IntPtr,
                    "uintptr" => VariableDataType.UintPtr,
                    "longptr" => VariableDataType.LongPtr,
                    "ulongptr" => VariableDataType.UlongPtr,
                    "stringptr" => !isArray ? VariableDataType.StringPtr : VariableDataType.FixedStringsPtr,
                    _ => throw new UnknownDataTypeCompilerException(source, $"Unhandled type {typename}")
                };

                if (variableType == VariableDataType.FixedStrings)
                    isArray = false;

                state.Procedure.Variables.SetValue(name, state.Segment.Address, variableType, false, size, isArray, position: source, visibility: TakeVisibility(dict, state));

                // construct the data
                var dataline = new DataBlock(state.Segment.Address, source, size, variableType, value, state.Procedure, state.Evaluator, false);
                dataline.ProcessParts(false);
                state.Segment.Address += dataline.Data.Length;

                state.Procedure.AddData(dataline);
                if (_project.CompileOptions.DisplayData)
                    dataline.WriteToConsole(_logger);

            }, true, allowVisibility: true)
            .WithExpression(".org", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                var padto = ExpressionParameter(".org", dict, "address", state, source);
                if (padto < state.Segment.Address)
                    throw new GeneralCompilerException(source, $"pad with destination of ${padto:X4}, but segment address is already ${state.Segment.Address:X4}");

                state.Segment.Address = padto;
            }, "address")
            .WithExpression(".pad", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                var size = ExpressionParameter(".pad", dict, "size", state, source);
                if (size < 0)
                    throw new GeneralCompilerException(source, $"'.pad' size is {size}, it can't be negative.");

                state.Segment.Address += size;
            }, "size")
            .WithAssignment(".padvar", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                if (!dict.ContainsKey("type"))
                    throw new UnknownDataTypeCompilerException(source, "Missing type");

                var typenameResult = _variableType.Matches(dict["type"]);
                if (typenameResult.Count == 0)
                    throw new GeneralCompilerException(source, $"Cannot parse '{dict["type"]}' into a typename");

                var match = typenameResult.First();

                var typename = match.Groups["typename"].Value;
                var sizeString = match.Groups["size"].Value;
                var ptr = match.Groups["modifier"].Value;

                if (string.IsNullOrWhiteSpace(typename))
                    throw new GeneralCompilerException(source, $"Cannot parse '{dict["type"]}' into a typename");

                typename = typename.ToLower();

                int size = 1;
                var isArray = !string.IsNullOrWhiteSpace(sizeString);
                if (isArray && !int.TryParse(sizeString, out size))
                {
                    throw new GeneralCompilerException(source, $"Cannot parse {sizeString} into a int");
                }

                // add the variable pointing at the data
                var name = dict["name"];
                var variableType = (typename + ptr) switch
                {
                    "byte" => VariableDataType.Byte,
                    "sbyte" => VariableDataType.Sbyte,
                    "short" => VariableDataType.Short,
                    "ushort" => VariableDataType.Ushort,
                    "int" => VariableDataType.Int,
                    "uint" => VariableDataType.Uint,
                    "long" => VariableDataType.Long,
                    "ulong" => VariableDataType.Ulong,
                    "string" => VariableDataType.FixedStrings,
                    "proc" => VariableDataType.ProcStart,

                    "ptr" => VariableDataType.Ptr,

                    "byteptr" => VariableDataType.BytePtr,
                    "sbyteptr" => VariableDataType.SbytePtr,
                    "shortptr" => VariableDataType.ShortPtr,
                    "ushortptr" => VariableDataType.UshortPtr,
                    "intptr" => VariableDataType.IntPtr,
                    "uintptr" => VariableDataType.UintPtr,
                    "longptr" => VariableDataType.LongPtr,
                    "ulongptr" => VariableDataType.UlongPtr,
                    "stringptr" => !isArray ? VariableDataType.StringPtr : VariableDataType.FixedStringsPtr,
                    _ => throw new UnknownDataTypeCompilerException(source, $"Unhandled type {typename}")
                };

                if (variableType == VariableDataType.FixedStrings)
                    isArray = false;

                state.Procedure.Variables.SetValue(name, state.Segment.Address, variableType, false, size, isArray, position: source, visibility: TakeVisibility(dict, state));

                var length = variableType switch
                {
                    VariableDataType.Byte => 1,
                    VariableDataType.Sbyte => 1,
                    VariableDataType.Short => 2,
                    VariableDataType.Ushort => 2,
                    VariableDataType.Int => 4,
                    VariableDataType.Uint => 4,
                    VariableDataType.Long => 8,
                    VariableDataType.Ulong => 8,
                    VariableDataType.FixedStrings => 1,
                    VariableDataType.ProcStart => 2,

                    VariableDataType.Ptr => 2,
                    VariableDataType.BytePtr => 2,
                    VariableDataType.SbytePtr => 2,
                    VariableDataType.ShortPtr => 2,
                    VariableDataType.UshortPtr => 2,
                    VariableDataType.IntPtr => 2,
                    VariableDataType.UintPtr => 2,
                    VariableDataType.LongPtr => 2,
                    VariableDataType.UlongPtr => 2,
                    VariableDataType.StringPtr => 2,
                    VariableDataType.FixedStringsPtr => 2,
                    _ => throw new UnknownDataTypeCompilerException(source, $"Unhandled type {variableType}")
                };

                state.Segment.Address += size * length;
            }, true, allowVisibility: true)
            .WithExpression(".align", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                var boundry = ExpressionParameter(".align", dict, "boundary", state, source);

                if (boundry == 0)
                    return;

                while (state.Segment.Address % boundry != 0)
                {
                    state.Segment.Address++;
                }
            }, "boundary")
            //.WithParameters(".insertfile", (dict, state, source) =>
            //{
            //    var t = CompileFile(dict["filename"], state, null, source);

            //    try
            //    {
            //        t.Wait();
            //    }
            //    catch (Exception e)
            //    {
            //        throw e.InnerException ?? e;
            //    }

            //}, new[] { "filename" })
            .WithLine(".byte", (source, state) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                var dataline = new DataLine(state.Procedure, source, state.Segment.Address, DataLine.LineType.IsByte, false, state);
                dataline.ProcessParts(false);
                state.Segment.Address += dataline.Data.Length;

                state.Procedure.AddData(dataline);
                if (_project.CompileOptions.DisplayData)
                    dataline.WriteToConsole(_logger);
            })
            // .byte data but that is executable.
            .WithLine(".code", (source, state) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                var dataline = new DataLine(state.Procedure, source, state.Segment.Address, DataLine.LineType.IsByte, true, state);
                dataline.ProcessParts(false);
                state.Segment.Address += dataline.Data.Length;

                state.Procedure.AddData(dataline);
                if (_project.CompileOptions.DisplayData)
                    dataline.WriteToConsole(_logger);
            })
            .WithLine(".word", (source, state) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                var dataline = new DataLine(state.Procedure, source, state.Segment.Address, DataLine.LineType.IsWord, false, state);
                dataline.ProcessParts(false);
                state.Segment.Address += dataline.Data.Length;

                state.Procedure.AddData(dataline);
                if (_project.CompileOptions.DisplayData)
                    dataline.WriteToConsole(_logger);
            })
            .WithParameters(".map", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                // change the map in the source for the next line to point to the filename and line

                if (!dict.ContainsKey("filename"))
                    throw new MapFileNotFoundException(source, "No file name set on .map");

                var filename = Path.GetFullPath(dict["filename"]);

                if (!File.Exists(filename))
                    return;
                //throw new MapFileNotFoundException(source, $"Map file '${filename}' doesn't exist");

                int index = 0;
                foreach (var i in source.SourceFile.Parents)
                {
                    if (i.Path == filename)
                        break;
                    index++;
                }
                var parentFile = index < source.SourceFile.Parents.Count ? source.SourceFile.Parents[index] : null;

                if (parentFile == null)
                {
                    var staticFile = new StaticTextFile(File.ReadAllText(filename), filename, true);
                    index = source.SourceFile.AddParent(staticFile);
                    // todo: map parent to child
                }

                if (!int.TryParse(dict["line"], out var lineNumber)) // should be 0 based
                    throw new CannotParseCompilerException(source, $"Cannot parse line number '{lineNumber}' to a int");

                source.SourceFile.SetParentMap(source.LineNumber, lineNumber, index); // not -1

            }, new[] { "filename", "line" })
            .WithParameters(".breakpoint", (_, state, _) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                state.Breakpoint = true;
            })
            .WithExpression(".exception", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                state.DebugActionId = _debugActionManager.CreateExceptionAction(state.DebugActionId, MessageParameter(".exception", dict, state, source));
            }, "message")
            .WithExpression(".log", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                var message = MessageParameter(".log", dict, state, source) ??
                    throw new CompilerCannotParseVerbParameters(source, "'.log' needs a message or an expression, eg '.log \"A is {CPU.A}\"' or '.log CPU.A'.");

                state.DebugActionId = _debugActionManager.CreateLogAction(state.DebugActionId, message);
            }, "message")
            .WithParameters(".nostop", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                if (!dict.ContainsKey("enabled"))
                    throw new NoStopNoArgumentsException(source, "nostop needs to be either set or not.");

                if (bool.TryParse(dict["enabled"], out var enabled))
                {
                    state.NoStop = enabled;
                }
                else
                    throw new NoStopCannotParseEnabledException(source, $"cannot parse {dict["enabled"]} into true or false.");

            }, new[] { "enabled" })
            .WithParameters(".stop", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.Segment.StartAddress >= 0x100 && state.ZpParse)
                    return;

                state.StopNext = true;
            })
            .WithParameters(".debugload", (dict, state, source) =>
            {
                // if we're parsing ZP segmentents only, jump out
                if (state.ZpParse)
                    return;

                if (!dict.ContainsKey("filename"))
                    throw new DebugLoadArgumentsException(source, "filename");

                if (!dict.ContainsKey("address"))
                    throw new DebugLoadArgumentsException(source, "address");

                var address = NumberParameter(".debugload", dict, "address", source);

                state.DebugActionId = _debugActionManager.CreateDebugLoadAction(state.DebugActionId, dict["filename"], address);

            }, new[] { "filename", "address" })
            .WithParameters(".capturevideo", (dict, state, source) =>
            {
                // nothing is emitted: the debugger records the emulator's display and audio when the next line runs
                if (state.ZpParse)
                    return;

                if (!dict.TryGetValue("action", out var action) || !action.All(char.IsLetter) || !Enum.TryParse<CaptureVideoCommand>(action, true, out var command) ||
                    !Enum.IsDefined(command))
                    throw new CompilerCannotParseVerbParameters(source, $".capturevideo needs start, stop or call{(action == null ? "" : $", not '{action}'")}.");

                dict.TryGetValue("filename", out var filename);

                if (command == CaptureVideoCommand.Stop && filename != null)
                    throw new CompilerCannotParseVerbParameters(source, ".capturevideo stop doesn't take a filename, it finishes whichever recording is running.");

                state.DebugActionId = _debugActionManager.CreateCaptureVideoAction(state.DebugActionId, command, filename);

            }, new[] { "action", "filename" })
            ;

    public async Task<CompileResult> Compile()
    {
        var contents = _project.Code.Content;

        var globals = new Variables("App");

        var state = new CompileState(globals, _project.OutputFile.Filename ?? "");

        // lines are evaluated more than once, so only warn once per line and name
        var labelWarnings = new HashSet<string>();
        globals.LabelAccessWarning = (source, message) =>
        {
            if (labelWarnings.Add($"{source?.Name}:{source?.LineNumber}:{message}"))
                state.Warnings.Add(new LabelAccessWarning(source, message));
        };

        await CompileFile(_project.Code.Name, state, contents);

        try
        {
            var revalCount = int.MaxValue;

            while (true)
            {
                var thisReval = Reval(state, false, false);

                if (thisReval == 0)
                    break;

                if (thisReval == revalCount)
                    Reval(state, true, true);

                revalCount = thisReval;
            }
        }
        catch
        {
            DisplayVariables(globals);
            throw;
        }

        if (_project.CompileOptions.DisplaySegments)
        {
            _logger.LogLine(string.Format("{0,-25} {1,-5} {2,-5} {3,-5}", "Segment", "Start", "Size", "End"));
            foreach (var segment in state.Segments.Values)
            {
                _logger.LogLine(string.Format($"{segment.Name,-25} ${segment.StartAddress:X4} ${segment.Address - segment.StartAddress:X4} ${segment.Address:X4}"));
            }
        }

        foreach (var segment in state.Segments.Values)
        {
            if (segment.MaxSize != 0)
            {
                if (segment.Address - segment.StartAddress > segment.MaxSize)
                {
                    throw new CompilerSegmentTooLarge(segment);
                }
            }
        }

        PostCompileWarnings(state);
        DisplayVariables(globals);

        // not sure what this does...
        //if (!string.IsNullOrWhiteSpace(_project.AssemblerObject.Name))
        //{
        //    //_project.AssemblerObject.Contents = JsonConvert.SerializeObject(state.Segments, Formatting.Indented);
        //    await _project.AssemblerObject.Save();
        //}

        var result = await GenerateDataFiles(state);

        return new CompileResult(state.Warnings.Select(w => w.ToString()), result, _project, state);
    }
    private void InitFromMachine(CompileState state)
    {
        if (_project.Machine == null)
            throw new MachineNotSetException();

        _opCodes.Clear();
        foreach (var opCode in _project.Machine.Cpu.OpCodes)
        {
            _opCodes.Add(opCode.Code.ToLower(), opCode);
        }

        foreach (var kv in _project.Machine.Variables.Values)
        {
            state.Globals.SetValue(kv.Key, kv.Value.Value, kv.Value.VariableDataType, false, kv.Value.Length, kv.Value.Array);
        }
    }

    private void DisplayVariables(Variables globals)
    {
        if (_project.CompileOptions.DisplayVariables)
        {
            _logger.LogLine("Variables:");
            foreach (var (Name, Value) in globals.GetChildVariables(globals.Namespace))
            {
                _logger.LogLine($"{Name} = ${Value.Value:X2}");
            }
        }
    }

    private void PostCompileWarnings(CompileState state)
    {
        // a file of its own with no address on any of its segments: it's compiled for wherever the segment before it
        // ended, so it only works loaded there. The main output is left out, it's loaded with its header.
        foreach (var file in state.Segments.Values
            .Where(s => !string.IsNullOrWhiteSpace(s.Filename) && !s.Filename.StartsWith(':') && s.Filename != _project.OutputFile.Filename)
            .GroupBy(s => s.Filename))
        {
            if (file.Any(s => s.ExplicitAddress) || !file.SelectMany(s => s.DefaultProcedure.Values).Any(p => p.HasData))
                continue;

            state.Warnings.Add(new SegmentWithoutAddressWarning(file.OrderBy(s => s.StartAddress).First()));
        }

        if (_project.CompileOptions.WarnOnBranchOverPage)
        {
            foreach (var proc in state.Segments.Values.SelectMany(p => p.DefaultProcedure.Values))
            {
                PostCompileWarningsProc(proc, state);
            }
        }
    }

    private void PostCompileWarningsProc(Procedure proc, CompileState state)
    {
        foreach (var data in proc.Data)
        {
            if (data is Line line)
            {
                if (new[] { "BCC", "BCS", "BEQ", "BMI", "BNE", "BPL", "BVC", "BVS" }.Contains(line.OpCode.Code))
                {
                    var offset = (sbyte)line.Data[0];
                    var destination = line.Address + line.Data.Length + offset;
                    if (((line.Address + line.Data.Length) & 0xFF00) != (destination & 0xFF00))
                    {
                        state.Warnings.Add(new BranchOverPageWarning(line));
                    }
                }
            }
        }

        foreach(var p in proc.Procedures)
        {
            PostCompileWarningsProc(p, state);
        }
    }

    private async Task CompileFile(string fileName, CompileState state, IReadOnlyList<string> lines = null, SourceFilePosition compileSource = null)
    {
        if (lines == null)
        {
            var contents = (await LoadFile(fileName, state, compileSource));

            lines = contents.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.TrimEntries);
        }

        var previousLines = new StringBuilder();
        int lineNumber = 0;

        // Need to parse ZP based segments first.
        // This is so ZP labels are all known when parsing opcodes to ensure the correct one is emitted.
        // eg LDA 2 rather than LDA 2.
        state.ZpParse = true;

        state.LineProcedures.Clear();

        for (var i = 0; i < 2; i++)
        {
            foreach (var line in lines)
            {
                // on the final pass, record the procedure the previous line left us in (for the hover)
                if (!state.ZpParse)
                    state.LineProcedures.Add(state.Procedure);

                lineNumber++;

                if (string.IsNullOrWhiteSpace(line))
                {
                    previousLines.AppendLine();
                    continue;
                }

                if (line.StartsWith(';'))
                {
                    previousLines.AppendLine(line);
                    continue;
                }

                var idx = CommentStart(line);

                var thisLine = (idx == -1 ? line : line[..idx]).Trim();

                if (string.IsNullOrWhiteSpace(thisLine))
                {
                    previousLines.AppendLine(line);
                    continue;
                }

                var process = (state.ZpParse && state.Segment.StartAddress < 0x100) || (!state.ZpParse && state.Segment.StartAddress >= 0x100);

                var addAnonymous = thisLine.StartsWith(".:");   // special case it should do both command asm!;
                var doCommand = !addAnonymous && thisLine.StartsWith('.');
                var doAsm = !doCommand;

                if (doCommand)
                {
                    var addsData = thisLine.StartsWith(".byte", StringComparison.OrdinalIgnoreCase) || thisLine.StartsWith(".word", StringComparison.OrdinalIgnoreCase);
                    if (addsData && process || !addsData)
                    {
                        previousLines.Clear();
                        var source = new SourceFilePosition { LineNumber = lineNumber, Source = thisLine, Name = _project.Code.Name, SourceFile = _project.Code };
                        ParseCommand(source, state);
                    }
                }

                if (doAsm)
                {
                    if (process)
                    {
                        previousLines.AppendLine(line);
                        var source = new SourceFilePosition { LineNumber = lineNumber, Source = previousLines.ToString(), Name = _project.Code.Name, SourceFile = _project.Code };

                        if (addAnonymous)
                        {
                            state.Procedure.Variables.SetValue(AnonymousLabel, state.Segment.Address, VariableDataType.LabelPointer, false, position: source);
                            thisLine = thisLine[2..].Trim();
                        }

                        var parts = thisLine.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length != 0)
                        {
                            ParseAsm(parts, source, state);
                            previousLines.Clear();
                        }
                    }
                }
            }

            if (!state.ZpParse)
                state.LineProcedures.Add(state.Procedure);

            if (state.ZpParse)
            {
                // cleanup non ZP segments after the initial process
                var toRemove = new List<string>();
                foreach (var s in state.Segments)
                {
                    if (s.Value.StartAddress >= 0x100 && s.Value.Name != "Main")
                    {
                        toRemove.Add(s.Key);
                    }
                }
                foreach (var s in toRemove)
                    state.Segments.Remove(s);
            }

            state.ZpParse = false;
            state.Segment = state.Segments["Main"];
            state.Procedure = state.Segment.GetDefaultProcedure(state);
            state.Scope = state.ScopeFactory.GetScope("Main");
            state.ScopeStack.Clear();

            lineNumber = 0;
            previousLines.Clear();
        }
    }

    private Task<string> LoadFile(string filename, CompileState state, SourceFilePosition source = null)
    {
        if (!File.Exists(filename))
            throw new CompilerFileNotFound(filename);

        var path = Path.GetFullPath(filename);

        if (state.Files.Contains(path))
        {
            state.Warnings.Add(new FileAlreadyImportedWarning(source ?? new SourceFilePosition() { LineNumber = 0, Name = "Default" }, filename));

            return Task.FromResult("");
        }

        state.Files.Add(path);

        return File.ReadAllTextAsync(path);
    }

    private async Task<Dictionary<string, NamedStream>> GenerateDataFiles(CompileState state)
    {
        var filenames = state.Segments.Select(i => i.Value.Filename ?? "").Distinct().ToArray();

        var toReturn = new Dictionary<string, NamedStream>();

        foreach (var filename in filenames)
        {
            var segments = state.Segments.Where(i => (i.Value.Filename ?? "") == filename).OrderBy(kv => kv.Value.StartAddress).Select(kv => kv.Value).ToArray();

            var address = segments.First().StartAddress;

            // segments with filenames
            bool header;
            string thisFilename;
            bool isMain;

            // main output
            if (string.IsNullOrWhiteSpace(filename))
            {
                if (!segments.SelectMany(i => i.DefaultProcedure.Values).Any(i => i.HasData))
                {
                    continue;
                }

                header = string.IsNullOrWhiteSpace(_project.OutputFile.Filename) || _project.OutputFile.Filename.EndsWith(".prg", StringComparison.OrdinalIgnoreCase);
                thisFilename = $"{Path.GetFileNameWithoutExtension(_project.Code.Name).Replace(".generated", "")}.prg";
                segments.First().Filename = thisFilename;
                isMain = true;
            }
            else
            {   // segment with filename
                thisFilename = filename;
                isMain = _project.OutputFile.Filename == filename;

                // The main output is a program, so it is loaded with its header whatever it's called (eg 'CAT'),
                // unless it is named as a raw .bin. Other files only get one if they are named as a program.
                header = isMain ?
                    !filename.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) :
                    filename.EndsWith(".prg", StringComparison.OrdinalIgnoreCase) ||
                    filename.EndsWith(".x16", StringComparison.OrdinalIgnoreCase);
            }

            var writer = new FileWriter(segments.First().Name, thisFilename, address, isMain);

            if (header)
            {
                var headerBytes = new byte[] { (byte)(address & 0xff), (byte)((address & 0xff00) >> 8) };

                writer.SetHeader(headerBytes);
            }

            foreach (var proc in segments.SelectMany(p => p.DefaultProcedure.Values).OrderBy(p => p.StartAddress))
            {
                proc.Write(writer);
            }

            if (filename.StartsWith(':') && writer.HasData)
                throw new CompilerSegmentHasDataException(segments.First().Name);

            var result = writer.Write();

            toReturn.Add(result.SegmentName, result);
        }

        return toReturn;
    }

    private void PruneUnusedObjects(CompileState state)
    {
        foreach (var segment in state.Segments.Values)
        {
            foreach (var procName in segment.DefaultProcedure.Where(i => !i.Value.HasData).Select(i => i.Key).ToArray())
            {
                segment.DefaultProcedure.Remove(procName);
            }
        }

        foreach (var segmentName in state.Segments.Values.Where(i => !i.DefaultProcedure.Any()).Select(i => i.Name).ToArray())
        {
            state.Segments.Remove(segmentName);
        }
    }

    private int Reval(CompileState state, bool showRevaluations, bool throwOnReval)
    {
        var toReturn = 0;

        if (showRevaluations)
            _logger.LogLine("Revaluations:");

        state.Globals.MakeExplicit();

        // Settle the variables before the lines: one can depend on another that's later in the
        // tree (an export of an export, a constant using an export), and lines can't wait a pass.
        while (true)
        {
            var resolved = 0;
            var pending = 0;

            foreach (var (_, i) in state.Globals.GetChildVariables(""))
            {
                if (!i.RequiresReval || i is not AsmVariable variable)
                    continue;

                var r = variable.Evaluate(true);

                if (r.RequiresReval)
                {
                    pending++;
                    continue;
                }

                variable.Value = r.Value;
                variable.RequiresReval = false;
                resolved++;
            }

            if (resolved == 0 || pending == 0)
                break;
        }

        foreach (var (_, i) in state.Globals.GetChildVariables(""))
        {
            if (!i.RequiresReval)
                continue;

            var variable = i as AsmVariable;

            var r = variable.Evaluate(true);

            if (r.RequiresReval && throwOnReval)
            {
                if (variable is ExportVariable export)
                    throw new UnknownConstantException(export.SourceFilePosition, export.FailureMessage());

                if (variable.SourceFilePosition != null)
                    throw new UnknownConstantException(variable.SourceFilePosition, $"Cannot evaluate '{variable.SourceFilePosition.Source}'.");

                throw new CompilerGeneralException($"Cannot evaluate '{i.Name}'.");
            }
            else if (r.RequiresReval)
            {
                toReturn++;
            }
            else
            {
                variable.Value = r.Value;
                variable.RequiresReval = false;
            }
        }

        foreach (var segment in state.Segments.Values)
        {
            foreach (var proc in segment.DefaultProcedure.Values)
            {
                toReturn += RevalProc(proc, state, showRevaluations, throwOnReval);
            }
        }

        return toReturn;
    }

    private int RevalProc(Procedure proc, CompileState state, bool showRevaluations, bool throwOnReval)
    {
        var toReturn = 0;

        // Variables have been updated by this point.

        foreach (var line in proc.Data.Where(l => l.RequiresReval))
        {
            try
            {
                line.ProcessParts(true);
            }
            catch (CannotCompileException)
            {
                DisplayVariables(proc.Variables);
                throw;
            }

            if (showRevaluations)
                line.WriteToConsole(_logger);

            if (line.RequiresReval && throwOnReval)
            {
                var hidden = (state.Evaluator as ExpressionEvaluator)?.HiddenReasons;
                if (hidden is { Count: > 0 })
                    throw new UnknownSymbolException(line, $"{string.Join("; ", hidden)}.");

                throw new UnknownSymbolException(line, $"Unknown name {string.Join(", ", line.RequiresRevalNames.Select(i => $"'{i}'"))}");
            }

            if (line.RequiresReval)
                toReturn++;
        }

        foreach (var p in proc.Procedures)
        {
            toReturn += RevalProc(p, state, showRevaluations, throwOnReval);
        }

        return toReturn;
    }

    private void ParseAsm(string[] parts, SourceFilePosition source, CompileState state)
    {
        if (_project.Machine == null)
        {
            _project.Machine = MachineFactory.GetMachine(Machine.CommanderX16);
            InitFromMachine(state);
        }

        var code = parts[0].ToLower();

        if (!_opCodes.ContainsKey(code))
        {
            throw new CompilerUnknownOpcode(source, $"Unknown opcode {parts[0]}");
        }

        var opCode = _opCodes[code];

        var toAdd = new Line(opCode, source, state.Procedure, _project.Machine.Cpu, state.Evaluator, state.Segment.Address, parts[1..], state);

        toAdd.ProcessParts(false);

        if (_project.CompileOptions.DisplayCode)
            toAdd.WriteToConsole(_logger);

        state.Procedure.AddData(toAdd);
        state.Segment.Address += toAdd.Data.Length;
    }

    private void ParseCommand(SourceFilePosition source, CompileState state) => _commandParser.Process(source, state);

    /// <summary>
    /// The constants a '.const' line defines: the first name and value, then any more after a comma, eg
    /// '.const height=25, cells=width*height'. A comma inside brackets or quotes is part of the value.
    /// </summary>
    private static List<(string Name, string Value)> ConstList(string firstName, string value, SourceFilePosition source)
    {
        var parts = new List<string>();
        var depth = 0;
        var inQuotes = false;
        var start = 0;

        for (var i = 0; i < value.Length; i++)
        {
            switch (value[i])
            {
                case '"': inQuotes = !inQuotes; break;
                case '(' or '[' when !inQuotes: depth++; break;
                case ')' or ']' when !inQuotes: depth--; break;
                case ',' when !inQuotes && depth == 0:
                    parts.Add(value[start..i].Trim());
                    start = i + 1;
                    break;
            }
        }
        parts.Add(value[start..].Trim());

        var toReturn = new List<(string Name, string Value)> { (firstName, parts[0]) };

        foreach (var part in parts.Skip(1))
        {
            var idx = part.IndexOfAny([' ', '\t', '=']);
            var rest = idx == -1 ? "" : part[idx..].Trim().TrimStart('=').Trim();

            if (idx <= 0 || rest.Length == 0)
                throw new GeneralCompilerException(source, $"'{part}' in '.const' needs a name and a value, eg '{(idx <= 0 ? part : part[..idx])}=1'.");

            toReturn.Add((part[..idx], rest));
        }

        return toReturn;
    }

    /// <summary>
    /// A directive's parameter that's a number, eg '.segment' maxsize. '$' is hex and '%' binary.
    /// </summary>
    private int NumberParameter(string verb, IDictionary<string, string> dict, string name, SourceFilePosition source)
    {
        if (!dict.TryGetValue(name, out var value))
            throw new CompilerCannotParseVerbParameters(source, $"'{verb}' needs {name}.");

        if (TryParseNumber(value, out var result))
            return result;

        var message = $"'{verb}' {name} must be a number, but is '{value}'.";

        // something that isn't a number at all is probably meant for a later parameter, eg a filename
        var names = _commandParser.ParameterNames(verb);
        var later = names.SkipWhile(i => i != name).Skip(1).ToList();
        if (later.Count != 0 && value.Length != 0 && value[0] != '$' && value[0] != '%' && !char.IsDigit(value[0]))
        {
            var suggest = later.FirstOrDefault(i => !dict.ContainsKey(i)) ?? later[0];
            message += $" Parameters go {string.Join(", ", names)}: use '_' to skip one, or give it by name, eg '{suggest}={value}'.";
        }

        throw new CompilerCannotParseVerbParameters(source, message);
    }

    /// <summary>
    /// Where a line's ';' comment starts, or -1. A ';' in a directive's quotes isn't one, eg '.log "a; b"'.
    /// </summary>
    private static int CommentStart(string line)
    {
        var first = line.IndexOf(';');

        if (first == -1 || !line.TrimStart().StartsWith('.'))
            return first;

        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"')
                inQuotes = !inQuotes;
            else if (line[i] == ';' && !inQuotes)
                return i;
        }

        // a quote with no end, eg '.byte '"' ; quote'
        return inQuotes ? first : -1;
    }

    /// <summary>
    /// The message of a '.log' or '.exception': text in quotes, else an expression. Null if there isn't one.
    /// </summary>
    private static DebugMessage MessageParameter(string verb, IDictionary<string, string> dict, CompileState state, SourceFilePosition source)
    {
        if (!dict.TryGetValue("message", out var value))
            return null;

        // the quotes that aren't escaped
        var quotes = Enumerable.Range(0, value.Length).Where(i => value[i] == '"' && (i == 0 || value[i - 1] != '\\')).ToArray();

        if (quotes.Length % 2 != 0)
            throw new CompilerCannotParseVerbParameters(source, $"'{verb}' message is missing a quote: {value}");

        var isText = quotes.Length == 2 && quotes[0] == 0 && quotes[1] == value.Length - 1;

        return new DebugMessage(isText ? value[1..^1] : value, !isText, state.Procedure.Variables);
    }

    /// <summary>
    /// A directive's parameter that's an expression that moves the segment address, eg '.pad'. It
    /// has to be known where it's used: a number, or constants defined above it.
    /// </summary>
    private static int ExpressionParameter(string verb, IDictionary<string, string> dict, string name, CompileState state, SourceFilePosition source)
    {
        if (!dict.TryGetValue(name, out var value))
            throw new CompilerCannotParseVerbParameters(source, $"'{verb}' needs {name}.");

        if (TryParseNumber(value, out var number))
            return number;

        var message = $"'{verb}' {name} must be a number, or a constant defined above it, but is '{value}'.";

        int result;
        bool requiresRecalc;
        try
        {
            (result, requiresRecalc) = state.Evaluator.Evaluate(value, source, state.Procedure.Variables, state.Segment.Address, false);
        }
        catch (CompilerException)
        {
            throw;
        }
        catch (Exception)
        {
            throw new CompilerCannotParseVerbParameters(source, message);
        }

        // it changes where everything after it goes, so it can't wait for a later pass
        if (requiresRecalc)
            throw new CompilerCannotParseVerbParameters(source, message);

        return result;
    }

    private static bool TryParseNumber(string value, out int result)
    {
        result = 0;

        try
        {
            if (value.StartsWith('$'))
                result = Convert.ToInt32(value[1..], 16);
            else if (value.StartsWith('%'))
                result = Convert.ToInt32(value[1..], 2);
            else
                return int.TryParse(value, out result);

            return true;
        }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException)
        {
            return false;
        }
    }
}
