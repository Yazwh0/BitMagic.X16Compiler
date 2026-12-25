using BitMagic.Common;
using BitMagic.Compiler.Exceptions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BitMagic.Compiler;

// Types for .var, .padvar, .constvar and .debugalias, and structs: .struct / .endstruct, and the
// names a struct instance gives its fields.
public partial class Compiler
{
    private static readonly Regex _typeName = new(@"^(?<typename>[_A-Za-z]\w*)(\[(?<size>\d+)\])?(?:\s+(?<modifier>ptr))?$", RegexOptions.Compiled);

    private static readonly HashSet<string> _builtInTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong", "string", "proc", "ptr"
    };

    /// <summary>
    /// A variable's type, as `.var`, `.padvar`, `.constvar` and `.debugalias` take it: `byte`, `ushort[4]`, `byte ptr`,
    /// `Sprite`, `Sprite[8]`, `Sprite ptr`. Length is the element count, or the length of a fixed string.
    /// </summary>
    internal record TypeInfo(VariableDataType Type, int Length, bool IsArray, StructDefinition? Struct)
    {
        public int ElementSize => VariableDataTypes.Size(Type, Struct);

        // bytes the variable takes up
        public int Size => Type == VariableDataType.FixedStrings ? Length : ElementSize * Length;
    }

    /// <param name="nullTerminatedString">`string` with no length is a null terminated string (`.constvar`,
    /// `.debugalias`) rather than a one character fixed string (`.var`, `.padvar`).</param>
    private TypeInfo ParseType(IDictionary<string, string> dict, CompileState state, SourceFilePosition source, bool nullTerminatedString)
    {
        if (!dict.TryGetValue("type", out var typeText))
            throw new UnknownDataTypeCompilerException(source, "Missing type");

        var match = _typeName.Match(typeText.Trim());
        if (!match.Success)
            throw new GeneralCompilerException(source, $"Cannot parse '{typeText}' into a typename");

        var typename = match.Groups["typename"].Value;
        var sizeString = match.Groups["size"].Value;
        var isPtr = match.Groups["modifier"].Success;

        var length = 1;
        var isArray = !string.IsNullOrWhiteSpace(sizeString);
        if (isArray && !int.TryParse(sizeString, out length))
            throw new GeneralCompilerException(source, $"Cannot parse {sizeString} into a int");

        if (!_builtInTypes.Contains(typename))
        {
            var definition = FindStruct(typename, state, source, isPtr);
            return new TypeInfo(isPtr ? VariableDataType.StructPtr : VariableDataType.Struct, length, isArray, definition);
        }

        var lower = typename.ToLower();
        var type = (lower + (isPtr ? "ptr" : "")) switch
        {
            "byte" => VariableDataType.Byte,
            "sbyte" => VariableDataType.Sbyte,
            "short" => VariableDataType.Short,
            "ushort" => VariableDataType.Ushort,
            "int" => VariableDataType.Int,
            "uint" => VariableDataType.Uint,
            "long" => VariableDataType.Long,
            "ulong" => VariableDataType.Ulong,
            "string" => nullTerminatedString && !isArray ? VariableDataType.String : VariableDataType.FixedStrings,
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

        if (type == VariableDataType.FixedStrings)
            isArray = false;

        return new TypeInfo(type, length, isArray, null);
    }

    // A struct used as a type. Inside a struct, a pointer to the struct being defined is allowed (a list's
    // 'next'); the struct itself isn't, it would contain itself.
    private static StructDefinition FindStruct(string name, CompileState state, SourceFilePosition source, bool isPtr)
    {
        if (state.Struct != null && state.Struct.Definition.Name == name)
        {
            if (isPtr)
                return state.Struct.Definition;

            throw new GeneralCompilerException(source, $"Struct '{name}' can't contain itself. A pointer to it, '{name} ptr', is fine.");
        }

        if (state.Procedure.Variables.TryGetValue(name, source, out var found))
        {
            if (found is AsmVariable { StructType: true, Struct: not null } structType)
                return structType.Struct;

            throw new UnknownDataTypeCompilerException(source, $"'{name}' isn't a struct, so can't be used as a type.");
        }

        // the ZP pass skips code outside zero page, so a struct defined there is kept to one side
        if (state.ZpParse && state.ZpPassStructs.TryGetValue(name, out var zpPass))
            return zpPass;

        var hidden = state.Procedure.Variables.HiddenReason(name);
        if (hidden != null)
            throw new UnknownDataTypeCompilerException(source, $"{hidden}, so can't be used as a type here.");

        throw new UnknownDataTypeCompilerException(source, $"Unhandled type {name}");
    }

    // For 'current:frame' where current is a pointer to a struct: its fields have no address when building, so say
    // how to reach them.
    internal static string StructPointerHint(IEnumerable<string> names, Variables variables)
    {
        foreach (var name in names)
        {
            var idx = name.LastIndexOf(':');
            if (idx <= 0)
                continue;

            if (variables.TryGetValueIgnoringVisibility(name[..idx], null, out var found) &&
                found is AsmVariable { VariableDataType: VariableDataType.StructPtr, Struct: not null } pointer)
            {
                var field = name[(idx + 1)..];
                return $". '{name[..idx]}' is a pointer to a {pointer.Struct.Name}, so its fields only have an address when running: use the offset, eg 'ldy #{pointer.Struct.Name}:{field}' then 'lda ({name[..idx]}),y'.";
            }
        }

        return "";
    }

    // the lines a struct can hold: fields, and its end
    private static bool StructLine(string line) =>
        Regex.IsMatch(line, @"^\.(padvar|endstruct|union|endunion)(\s|$)", RegexOptions.IgnoreCase);

    // true when the ZP pass is skipping this line, as every directive does outside zero page
    private static bool SkippedByZpPass(CompileState state) => state.Segment.StartAddress >= 0x100 && state.ZpParse;

    // The second pass runs lines in zero page again, so a name defined by the same line before isn't a clash.
    private static bool SameLine(IAsmVariable existing, SourceFilePosition source) =>
        existing is AsmVariable { SourceFilePosition: not null } variable &&
        variable.SourceFilePosition.LineNumber == source.LineNumber &&
        variable.SourceFilePosition.Name == source.Name;

    // A struct instance's name is also the start of its fields' names (`player:frame`), so it can't share a
    // name with a procedure, a scope or another instance or struct.
    private static void CheckStructNameFree(string name, Variables variables, SourceFilePosition? source, string what)
    {
        // the machine's own structs: set up again by each .machine, and the code's names are allowed to hide them
        if (source == null)
            return;

        if (variables.Values.TryGetValue(name, out var existing) && !SameLine(existing, source))
            throw new VariableException(source, name, $"{what} '{name}' is already defined.");

        if (variables.Children.Any(c => c.Namespace == name))
            throw new VariableException(source, name, $"{what} '{name}' has the same name as a procedure or scope, so '{name}:...' would be ambiguous.");
    }

    // .proc can't take the name of a struct or a struct instance, for the same reason.
    private static void CheckProcNameFree(string name, Variables variables, SourceFilePosition source)
    {
        if (variables.Values.TryGetValue(name, out var existing) && existing is AsmVariable { Struct: not null } && !SameLine(existing, source))
            throw new VariableException(source, name, $"Procedure '{name}' has the same name as a struct or a struct instance, so '{name}:...' would be ambiguous.");
    }

    internal class StructInProgress
    {
        public required StructDefinition Definition { get; init; }
        public required Visibility Visibility { get; init; }
        public required SourceFilePosition Source { get; init; }
        // false in the ZP pass outside zero page: the struct goes to CompileState.ZpPassStructs instead
        public required bool Register { get; init; }

        // between .union and .endunion: where its fields start, and its number
        public int? UnionStart { get; set; }
        public int? UnionId { get; set; }
        public int UnionFields { get; set; }
        public SourceFilePosition? UnionSource { get; set; }
        public int UnionCount { get; set; }
    }

    private static void StartUnion(CompileState state, SourceFilePosition source)
    {
        if (state.Struct == null)
            throw new GeneralCompilerException(source, "'.union' can only go inside a '.struct'.");

        var inProgress = state.Struct;
        if (inProgress.UnionId != null)
            throw new GeneralCompilerException(source, "A union can't go inside another union.");

        inProgress.UnionStart = inProgress.Definition.Size;
        inProgress.UnionId = inProgress.UnionCount++;
        inProgress.UnionFields = 0;
        inProgress.UnionSource = source;
    }

    private static void EndUnion(CompileState state, SourceFilePosition source)
    {
        var inProgress = state.Struct;
        if (inProgress?.UnionId == null)
            throw new GeneralCompilerException(source, "'.endunion' without a '.union'.");

        if (inProgress.UnionFields == 0)
            throw new GeneralCompilerException(inProgress.UnionSource!, "The union has no fields.");

        // the struct carries on after the union's largest field, which Size already is
        inProgress.UnionStart = null;
        inProgress.UnionId = null;
    }

    private void StartStruct(IDictionary<string, string> dict, CompileState state, SourceFilePosition source)
    {
        if (state.Struct != null)
            throw new GeneralCompilerException(source, $"'.struct' inside struct '{state.Struct.Definition.Name}'. Structs can't be defined inside each other; define it first and use it as a field's type.");

        var explicitVisibility = dict.ContainsKey("visibility");
        var visibility = TakeVisibility(dict, state);

        if (!dict.TryGetValue("name", out var name) || string.IsNullOrWhiteSpace(name))
            throw new GeneralCompilerException(source, explicitVisibility ? "A struct needs a name, eg '.struct private Sprite'." : "A struct needs a name, eg '.struct Sprite'.");

        if (Variables.ReservedNames.Contains(name))
            throw new GeneralCompilerException(source, $"'{name}' can't be used as a name.");

        if (_builtInTypes.Contains(name))
            throw new GeneralCompilerException(source, $"'{name}' is a built in type, so can't be a struct's name.");

        var register = !SkippedByZpPass(state);
        if (register)
            CheckStructNameFree(name, state.Procedure.Variables, source, "Struct");

        state.Struct = new StructInProgress
        {
            Definition = new StructDefinition(name) { SourceFilePosition = source },
            Visibility = visibility,
            Source = source,
            Register = register
        };
    }

    // A `.padvar` inside a struct: the next field.
    private void AddStructField(IDictionary<string, string> dict, CompileState state, SourceFilePosition source)
    {
        var definition = state.Struct!.Definition;

        if (dict.ContainsKey("visibility"))
            throw new GeneralCompilerException(source, "A struct's fields are always public. Make the struct private instead, '.struct private Name'.");

        if (!dict.TryGetValue("name", out var name) || string.IsNullOrWhiteSpace(name))
            throw new GeneralCompilerException(source, "A field needs a name, eg '.padvar byte frame'.");

        if (name == "structsize")
            throw new GeneralCompilerException(source, $"A field can't be called 'structsize', '{definition.Name}:structsize' is the struct's size.");

        if (Variables.ReservedNames.Contains(name))
            throw new GeneralCompilerException(source, $"'{name}' can't be used as a name.");

        if (name.Contains(':'))
            throw new GeneralCompilerException(source, $"A field's name can't contain ':', '{name}'.");

        if (definition.GetField(name) != null)
            throw new GeneralCompilerException(source, $"Struct '{definition.Name}' already has a field '{name}'.");

        var type = ParseType(dict, state, source, false);

        if (type.Type == VariableDataType.ProcStart)
            throw new GeneralCompilerException(source, "A field can't be a 'proc'.");

        // a union's fields all start where the union does
        var inProgress = state.Struct;
        if (inProgress.UnionId != null)
            inProgress.UnionFields++;

        definition.Fields.Add(new StructField
        {
            Name = name,
            Offset = inProgress.UnionStart ?? definition.Size,
            Union = inProgress.UnionId,
            VariableDataType = type.Type,
            Length = type.Length,
            Array = type.IsArray,
            Struct = type.Struct
        });
    }

    private void EndStruct(CompileState state, SourceFilePosition source)
    {
        if (state.Struct == null)
            throw new GeneralCompilerException(source, "'.endstruct' without a '.struct'.");

        var inProgress = state.Struct;
        var definition = inProgress.Definition;
        state.Struct = null;

        if (inProgress.UnionId != null)
            throw new GeneralCompilerException(inProgress.UnionSource!, $"Union in struct '{definition.Name}' has no '.endunion'.");

        if (definition.Fields.Count == 0)
            throw new GeneralCompilerException(inProgress.Source, $"Struct '{definition.Name}' has no fields.");

        if (!inProgress.Register)
        {
            state.ZpPassStructs[definition.Name] = definition;
            return;
        }

        AddStructType(state.Procedure.Variables, definition, inProgress.Visibility, inProgress.Source);
    }

    // The names a struct type defines: its own (its size, and the definition), Name:structsize and each field's offset.
    private static void AddStructType(Variables variables, StructDefinition definition, Visibility visibility, SourceFilePosition? position)
    {
        AsmVariable Offset(string name, int value, bool type = false) => new()
        {
            Name = name,
            Value = value,
            VariableDataType = VariableDataType.Constant,
            Struct = type ? definition : null,
            StructType = type,
            StructOffset = true,
            SourceFilePosition = position,
            Visibility = visibility
        };

        // the struct's name is its size, and marks it as a type
        variables.Add(Offset(definition.Name, definition.Size, true));

        variables.Add(Offset($"{definition.Name}:structsize", definition.Size));

        // each field's offset, nested structs' fields too: Sprite:pos:x
        foreach (var (path, offset) in FieldOffsets(definition, definition.Name, 0))
            variables.Add(Offset(path, offset));
    }

    private static IEnumerable<(string Path, int Offset)> FieldOffsets(StructDefinition definition, string prefix, int baseOffset)
    {
        foreach (var field in definition.Fields)
        {
            var path = $"{prefix}:{field.Name}";
            yield return (path, baseOffset + field.Offset);

            if (field.VariableDataType == VariableDataType.Struct && field.Struct != null)
            {
                foreach (var inner in FieldOffsets(field.Struct, path, baseOffset + field.Offset))
                    yield return inner;
            }
        }
    }

    // An instance: its own name, then a name for each field, at element 0 for an array. Fields that are
    // structs get names for their fields in turn, `player:pos:x`.
    private static void AddStructInstance(Variables variables, string name, TypeInfo type, int address,
        Func<bool, (int Value, bool RequiresReval)>? evaluate, bool requiresReval, SourceFilePosition source, Visibility visibility, bool hideInVariables)
    {
        CheckStructNameFree(name, variables, source, "Struct instance");

        variables.Add(new AsmVariable
        {
            Name = name,
            Value = address,
            VariableDataType = VariableDataType.Struct,
            Length = type.Length,
            Array = type.IsArray,
            Struct = type.Struct,
            RequiresReval = requiresReval,
            Evaluate = evaluate ?? ((_) => (address, false)),
            SourceFilePosition = source,
            Visibility = visibility,
            HideInVariables = hideInVariables
        });

        AddFields(variables, name, type.Struct!, address, 0, evaluate, requiresReval, source, visibility);
    }

    private static void AddFields(Variables variables, string prefix, StructDefinition definition, int address, int baseOffset,
        Func<bool, (int Value, bool RequiresReval)>? evaluate, bool requiresReval, SourceFilePosition source, Visibility visibility)
    {
        foreach (var field in definition.Fields)
        {
            var path = $"{prefix}:{field.Name}";
            var offset = baseOffset + field.Offset;

            Func<bool, (int Value, bool RequiresReval)>? fieldEvaluate = evaluate == null ? null : final =>
            {
                var (value, reval) = evaluate(final);
                return (value + offset, reval);
            };

            variables.Add(new AsmVariable
            {
                Name = path,
                Value = address + offset,
                VariableDataType = field.VariableDataType,
                Length = field.Length,
                Array = field.Array,
                Struct = field.Struct,
                RequiresReval = requiresReval,
                Evaluate = fieldEvaluate ?? ((_) => (address + offset, false)),
                SourceFilePosition = source,
                Visibility = visibility,
                HideInVariables = true,
                StructField = true
            });

            if (field.VariableDataType == VariableDataType.Struct && field.Struct != null)
                AddFields(variables, path, field.Struct, address, offset, evaluate, requiresReval, source, visibility);
        }
    }
}
