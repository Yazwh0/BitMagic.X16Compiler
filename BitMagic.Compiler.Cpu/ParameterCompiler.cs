using BitMagic.Common;
using System.Text.RegularExpressions;

namespace BitMagic.Compiler.Cpu;

/// <summary>
/// Turns an instruction's parameter from text to bytes, for any mode: what it looks like and its size come from the
/// AccessMode.
/// </summary>
public static class ParameterCompiler
{
    // a register on the end, eg ",x". There's no expression that ends like this
    private static readonly Regex _register = new(@",\w+$", RegexOptions.Compiled);

    /// <summary>
    /// Whether this text is how the mode is written. Not whether the value fits. There can't be spaces in the text.
    /// </summary>
    public static bool Matches(AccessMode mode, string text) => Split(mode, text) != null;

    /// <summary>
    /// The size of each of the mode's parameters here. Null if it can't be the size that's wanted (from lda.w).
    /// </summary>
    public static int[]? Sizes(AccessMode mode, CpuSettings settings, int? wanted)
    {
        if (wanted == null)
            return mode.Parameters.Select(i => i.BytesFor(settings)).ToArray();

        return mode.Parameters.Count == 1 && mode.Parameters[0].Sizes.Contains(wanted.Value) ? [wanted.Value] : null;
    }

    /// <summary>
    /// The bytes. Null if the text isn't how the mode is written, or the value doesn't fit. RequiresRecalc if a name in it
    /// isn't known yet, so the value isn't right (and might fit after all).
    /// </summary>
    public static (byte[]? Data, bool RequiresRecalc) Compile(CpuInstruction instruction, int[] sizes, string text, IOutputData line, IExpressionEvaluator evaluator, IVariables variables, bool final)
    {
        var mode = instruction.Mode;
        var expressions = Split(mode, text);

        if (expressions == null)
            return (null, false);

        var requiresRecalc = false;
        var parts = new byte[expressions.Length][];

        for (var i = 0; i < expressions.Length; i++)
        {
            var (value, unknown) = evaluator.Evaluate(expressions[i], line.Source, variables, line.Address, final);
            requiresRecalc |= unknown;

            if (mode.Parameters[i].Kind == ParameterKind.Relative)
            {
                long from = line.Address + (mode.Parameters[i].RelativeTo ?? instruction.OpCode.Count + sizes.Sum());
                var offset = value - from;
                var max = (1L << (sizes[i] * 8 - 1)) - 1;
                var min = -max - 1;

                if (offset < min || offset > max)
                {
                    if (final)
                        throw new BranchOutOfRangeException(expressions[i], offset, offset > max ? offset - max : min - offset, min, max);

                    offset = 0;
                    requiresRecalc = true;
                }

                value = (int)offset;
            }
            else if (!Fits(value, sizes[i]))
                return (null, requiresRecalc);

            parts[i] = new byte[sizes[i]];
            for (var j = 0; j < sizes[i]; j++)
                parts[i][j] = (byte)(value >> (8 * j));
        }

        if (mode.Reversed)
            Array.Reverse(parts);

        return (parts.SelectMany(i => i).ToArray(), requiresRecalc);
    }

    // a byte or word can be given as negative
    private static bool Fits(int value, int bytes) => bytes switch
    {
        1 => value is >= sbyte.MinValue and <= byte.MaxValue,
        2 => value is >= short.MinValue and <= ushort.MaxValue,
        3 => value is >= 0 and <= 0xffffff,
        _ => true
    };

    // the expression for each parameter, or null if it isn't written like this mode
    private static string[]? Split(AccessMode mode, string text)
    {
        if (mode.Parameters.Count == 0)
            return string.IsNullOrWhiteSpace(text) ? [] : null;

        if (string.IsNullOrWhiteSpace(text))
            return null;

        if (mode.Parameters.Count > 1)
        {
            var split = text.Split(',');
            if (split.Length != mode.Parameters.Count)
                return null;

            // the X16's documentation has a block move's banks as #$12,#$34
            for (var i = 0; i < split.Length; i++)
                if (mode.Parameters[i].Kind == ParameterKind.Bank && split[i].StartsWith('#'))
                    split[i] = split[i][1..];

            return split.Any(string.IsNullOrWhiteSpace) ? null : split;
        }

        if (text.Length <= mode.Before.Length + mode.After.Length ||
            !text.StartsWith(mode.Before, StringComparison.Ordinal) || !text.EndsWith(mode.After, StringComparison.OrdinalIgnoreCase))
            return null;

        var expression = text[mode.Before.Length..^mode.After.Length];

        // it's another mode if there's more around it than this one has. An immediate can be anything
        if (!mode.IsImmediate && mode.Parameters[0].Kind != ParameterKind.Relative && (_register.IsMatch(expression) || (mode.Before.Length == 0 && expression[0] is '#' or '(' or '[')))
            return null;

        return [expression];
    }
}
