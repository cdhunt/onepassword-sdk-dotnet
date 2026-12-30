using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace OnePassword.Desktop;

// .NET Standard 2.0 has no JSON object model. Objects are Dictionary<string, object?>, arrays are List<object?>, and
// numbers are long, ulong or double. Data that this library does not know stays unchanged when an item is sent back.
internal static class Json
{
    private const int MaxDepth = 64;

    public static object? Parse(string text)
    {
        var position = 0;
        var value = ReadValue(text, ref position, 0);
        SkipSpace(text, ref position);
        if (position != text.Length) throw Error(position);
        return value;
    }

    public static string Write(object? value)
    {
        var builder = new StringBuilder();
        WriteValue(builder, value);
        return builder.ToString();
    }

    // The message has no part of the text, because that can be a secret
    private static FormatException Error(int position) => new($"The JSON text is not valid at position {position}.");

    private static void SkipSpace(string text, ref int position)
    {
        while (position < text.Length && text[position] is ' ' or '\t' or '\r' or '\n') position++;
    }

    private static object? ReadValue(string text, ref int position, int depth)
    {
        if (depth > MaxDepth) throw Error(position);
        SkipSpace(text, ref position);
        if (position >= text.Length) throw Error(position);
        switch (text[position])
        {
            case '{': return ReadObject(text, ref position, depth);
            case '[': return ReadArray(text, ref position, depth);
            case '"': return ReadString(text, ref position);
            case 't': ReadWord(text, ref position, "true"); return true;
            case 'f': ReadWord(text, ref position, "false"); return false;
            case 'n': ReadWord(text, ref position, "null"); return null;
            default: return ReadNumber(text, ref position);
        }
    }

    private static Dictionary<string, object?> ReadObject(string text, ref int position, int depth)
    {
        var result = new Dictionary<string, object?>();
        position++;
        if (TryRead(text, ref position, '}')) return result;
        while (true)
        {
            SkipSpace(text, ref position);
            if (position >= text.Length || text[position] != '"') throw Error(position);
            var name = ReadString(text, ref position);
            if (!TryRead(text, ref position, ':')) throw Error(position);
            result[name] = ReadValue(text, ref position, depth + 1);
            if (TryRead(text, ref position, '}')) return result;
            if (!TryRead(text, ref position, ',')) throw Error(position);
        }
    }

    private static List<object?> ReadArray(string text, ref int position, int depth)
    {
        var result = new List<object?>();
        position++;
        if (TryRead(text, ref position, ']')) return result;
        while (true)
        {
            result.Add(ReadValue(text, ref position, depth + 1));
            if (TryRead(text, ref position, ']')) return result;
            if (!TryRead(text, ref position, ',')) throw Error(position);
        }
    }

    private static bool TryRead(string text, ref int position, char expected)
    {
        SkipSpace(text, ref position);
        if (position >= text.Length || text[position] != expected) return false;
        position++;
        return true;
    }

    private static void ReadWord(string text, ref int position, string word)
    {
        if (string.CompareOrdinal(text, position, word, 0, word.Length) != 0) throw Error(position);
        position += word.Length;
    }

    private static object ReadNumber(string text, ref int position)
    {
        var start = position;
        while (position < text.Length && (text[position] is >= '0' and <= '9' or '-' or '+' or '.' or 'e' or 'E')) position++;
        var number = text.Substring(start, position - start);
        var culture = CultureInfo.InvariantCulture;
        if (long.TryParse(number, NumberStyles.AllowLeadingSign, culture, out var signed)) return signed;
        if (ulong.TryParse(number, NumberStyles.None, culture, out var unsigned)) return unsigned;
        if (double.TryParse(number, NumberStyles.Float, culture, out var real)) return real;
        throw Error(start);
    }

    private static string ReadString(string text, ref int position)
    {
        var builder = new StringBuilder();
        position++;
        while (position < text.Length)
        {
            var character = text[position++];
            if (character == '"') return builder.ToString();
            if (character != '\\')
            {
                builder.Append(character);
                continue;
            }
            if (position >= text.Length) break;
            var escape = text[position++];
            switch (escape)
            {
                case '"': case '\\': case '/': builder.Append(escape); break;
                case 'b': builder.Append('\b'); break;
                case 'f': builder.Append('\f'); break;
                case 'n': builder.Append('\n'); break;
                case 'r': builder.Append('\r'); break;
                case 't': builder.Append('\t'); break;
                case 'u':
                    if (position + 4 > text.Length || !ushort.TryParse(text.Substring(position, 4), NumberStyles.AllowHexSpecifier,
                            CultureInfo.InvariantCulture, out var code)) throw Error(position);
                    builder.Append((char)code);
                    position += 4;
                    break;
                default: throw Error(position);
            }
        }
        throw Error(position);
    }

    private static void WriteValue(StringBuilder builder, object? value)
    {
        switch (value)
        {
            case null: builder.Append("null"); break;
            case string text: WriteString(builder, text); break;
            case bool flag: builder.Append(flag ? "true" : "false"); break;
            case double real: builder.Append(real.ToString("R", CultureInfo.InvariantCulture)); break;
            case int or long or uint or ulong: builder.Append(((IFormattable)value).ToString(null, CultureInfo.InvariantCulture)); break;
            case IDictionary<string, object?> map:
                builder.Append('{');
                var first = true;
                foreach (var pair in map)
                {
                    if (!first) builder.Append(',');
                    first = false;
                    WriteString(builder, pair.Key);
                    builder.Append(':');
                    WriteValue(builder, pair.Value);
                }
                builder.Append('}');
                break;
            case IEnumerable list:
                builder.Append('[');
                var start = builder.Length;
                foreach (var item in list)
                {
                    if (builder.Length > start) builder.Append(',');
                    WriteValue(builder, item);
                }
                builder.Append(']');
                break;
            default: throw new ArgumentException($"The type {value.GetType()} has no JSON form.");
        }
    }

    private static void WriteString(StringBuilder builder, string text)
    {
        builder.Append('"');
        foreach (var character in text)
        {
            if (character is '"' or '\\') builder.Append('\\').Append(character);
            // Also escape half of a surrogate pair, which UTF-8 cannot encode
            else if (character < ' ' || char.IsSurrogate(character)) builder.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
            else builder.Append(character);
        }
        builder.Append('"');
    }
}
