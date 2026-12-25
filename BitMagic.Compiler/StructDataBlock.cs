using BitMagic.Common;
using BitMagic.Compiler.Exceptions;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BitMagic.Compiler;

/// <summary>
/// The data for `.var Sprite name = ...`: values in field order, flat or with a bracket group for an element, a
/// nested struct or an array field. Anything left out is zero.
/// </summary>
internal class StructDataBlock : IOutputData
{
    public byte[] Data { get; private set; } = Array.Empty<byte>();
    public uint[] DebugData { get; private set; } = Array.Empty<uint>();
    public int Address { get; set; }
    public bool RequiresReval { get; private set; }
    public List<string> RequiresRevalNames { get; } = new List<string>();
    public SourceFilePosition Source { get; }
    public bool CanStep => false;
    public IScope Scope => _procedure;

    private readonly int _size;
    private readonly List<(int Offset, VariableDataType Type, int Length, string Expression)> _values = new();
    private readonly IExpressionEvaluator _expressionEvaluator;
    private readonly Procedure _procedure;

    // a value or a bracket group of values
    private record Item(string? Expression, List<Item>? Group);

    internal StructDataBlock(int address, SourceFilePosition source, StructDefinition definition, int count, bool isArray, string values,
        Procedure procedure, IExpressionEvaluator expressionEvaluator)
    {
        Address = address;
        Source = source;
        _size = definition.Size * count;
        _expressionEvaluator = expressionEvaluator;
        _procedure = procedure;

        var queue = new Queue<Item>(Parse(values));

        // one instance takes its fields' values; an array takes a group per element, or the values flat
        if (!isArray)
        {
            FillFields(definition, 0, queue);
        }
        else
        {
            for (var i = 0; i < count && queue.Count != 0; i++)
                FillStruct(definition, i * definition.Size, queue);
        }

        if (queue.Count != 0)
            throw new GeneralCompilerException(source, $"Too many values for {(count == 1 ? $"struct '{definition.Name}'" : $"{count} of struct '{definition.Name}'")}.");
    }

    // One struct from the queue: a bracket group if that's next, otherwise its fields' values in turn.
    private void FillStruct(StructDefinition definition, int offset, Queue<Item> queue)
    {
        if (queue.Count == 0)
            return;

        if (queue.Peek().Group is { } group)
        {
            queue.Dequeue();
            var inner = new Queue<Item>(group);
            FillFields(definition, offset, inner);

            if (inner.Count != 0)
                throw new GeneralCompilerException(Source, $"Too many values in a group for struct '{definition.Name}'.");
            return;
        }

        FillFields(definition, offset, queue);
    }

    private void FillFields(StructDefinition definition, int offset, Queue<Item> queue)
    {
        int? union = null;

        foreach (var field in definition.Fields)
        {
            if (queue.Count == 0)
                return;

            // a union's fields share the bytes, so only its first takes a value
            if (field.Union != null && field.Union == union)
                continue;
            union = field.Union;

            var fieldOffset = offset + field.Offset;

            if (field.VariableDataType == VariableDataType.Struct)
            {
                var count = field.Array ? field.Length : 1;

                // an array of structs can take a group for the whole array, or one per element
                if (field.Array && queue.Peek().Group is { } arrayGroup && arrayGroup.Any(i => i.Group != null))
                {
                    queue.Dequeue();
                    var inner = new Queue<Item>(arrayGroup);
                    for (var i = 0; i < count && inner.Count != 0; i++)
                        FillStruct(field.Struct!, fieldOffset + i * field.Struct!.Size, inner);

                    if (inner.Count != 0)
                        throw new GeneralCompilerException(Source, $"Too many values for field '{field.Name}'.");
                    continue;
                }

                // a group for each struct, or their values flat
                for (var i = 0; i < count && queue.Count != 0; i++)
                    FillStruct(field.Struct!, fieldOffset + i * field.Struct!.Size, queue);
                continue;
            }

            if (field.Array)
            {
                // a group for the array, or its values flat
                var source = queue;
                Queue<Item>? inner = null;
                if (queue.Peek().Group is { } group)
                {
                    queue.Dequeue();
                    inner = new Queue<Item>(group);
                    source = inner;
                }

                for (var i = 0; i < field.Length && source.Count != 0; i++)
                    AddValue(fieldOffset + i * field.ElementSize, field, source.Dequeue());

                if (inner is { Count: > 0 })
                    throw new GeneralCompilerException(Source, $"Too many values for field '{field.Name}', it has {field.Length}.");
                continue;
            }

            AddValue(fieldOffset, field, queue.Dequeue());
        }
    }

    private void AddValue(int offset, StructField field, Item item)
    {
        if (item.Expression == null)
            throw new GeneralCompilerException(Source, $"Field '{field.Name}' takes one value, not a group.");

        if (field.VariableDataType == VariableDataType.FixedStrings)
        {
            var text = item.Expression;
            if (text.Length >= 2 && text.StartsWith('"') && text.EndsWith('"'))
                text = text[1..^1];

            if (text.Length > field.Length)
                throw new GeneralCompilerException(Source, $"'{text}' is longer than field '{field.Name}', which is {field.Length} characters.");

            _values.Add((offset, field.VariableDataType, field.Length, text));
            return;
        }

        _values.Add((offset, field.VariableDataType, field.ElementSize, item.Expression));
    }

    // Splits the values at commas outside brackets and quotes. A bracket around a list with a comma in it is a group;
    // a bracket around one value is an expression, eg '(a + 1) * 2'.
    private List<Item> Parse(string values)
    {
        var toReturn = new List<Item>();
        if (string.IsNullOrWhiteSpace(values))
            return toReturn;

        foreach (var part in Split(values))
        {
            if (part.Length == 0)
                throw new GeneralCompilerException(Source, "A value is missing between commas.");

            if (part.StartsWith('(') && Closes(part) && Split(part[1..^1]).Count > 1)
                toReturn.Add(new Item(null, Parse(part[1..^1])));
            else
                toReturn.Add(new Item(part, null));
        }

        return toReturn;
    }

    // whether the bracket the text starts with is the one it ends with
    private static bool Closes(string text)
    {
        var depth = 0;
        var inQuotes = false;
        for (var i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '"': inQuotes = !inQuotes; break;
                case '(' when !inQuotes: depth++; break;
                case ')' when !inQuotes:
                    depth--;
                    if (depth == 0)
                        return i == text.Length - 1;
                    break;
            }
        }
        return false;
    }

    private static List<string> Split(string value)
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

        return parts;
    }

    public void ProcessParts(bool finalParse)
    {
        Data = new byte[_size];
        DebugData = new uint[_size];
        RequiresReval = false;

        foreach (var (offset, type, length, expression) in _values)
        {
            if (type == VariableDataType.FixedStrings)
            {
                for (var i = 0; i < expression.Length; i++)
                    Data[offset + i] = (byte)expression[i];
                continue;
            }

            var (result, requiresReval) = _expressionEvaluator.Evaluate(expression, Source, _procedure.Variables, Address + offset, finalParse);
            RequiresReval |= requiresReval;

            // the evaluator gives an int, so a long field takes it sign extended
            BitConverter.GetBytes((long)result)[..Math.Min(length, 8)].CopyTo(Data, offset);
        }
    }

    public void WriteToConsole(IEmulatorLogger logger)
    {
        logger.LogLine($"${Address:X4}:\t{string.Join(", ", Data.Select(a => $"${a:X2}")),-22}");
    }
}
