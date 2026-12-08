using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace OfacMatch.Screening;

// A small JSON tree, reader and writer, because the library has no dependencies (System.Text.Json is not part of
// .NET Framework). Screening records are built as a tree, written indented for storage, and written in a canonical
// form (object keys in ordinal order, no whitespace, numbers exactly as written) for their hashes.
internal abstract class JsonNode
{
    public static JsonNode Parse(string json)
    {
        Guard.NotNull(json, nameof(json));
        var reader = new Reader(json);
        var node = reader.ReadValue();
        reader.SkipWhitespace();
        if (!reader.AtEnd)
        {
            throw new FormatException("Unexpected text after the JSON value at position " + reader.Position + ".");
        }

        return node;
    }

    public string ToJson(bool indented)
    {
        var b = new StringBuilder();
        Write(b, indented ? 0 : -1, sorted: false);
        return b.ToString();
    }

    public string ToCanonicalJson()
    {
        var b = new StringBuilder();
        Write(b, -1, sorted: true);
        return b.ToString();
    }

    /// <summary>SHA-256 (lower-case hex) of the canonical JSON in UTF-8.</summary>
    public string CanonicalHash()
    {
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(StrictUtf8.GetBytes(ToCanonicalJson()));
        var hex = new StringBuilder(hash.Length * 2);
        foreach (var b in hash)
        {
            hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
        }

        return hex.ToString();
    }

    // Throws on invalid text instead of replacing it, so two different strings never give the same bytes.
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

    // Deeper nesting is refused, so a crafted record cannot exhaust the stack.
    private const int MaxDepth = 64;

    // depth < 0 writes without whitespace.
    internal abstract void Write(StringBuilder b, int depth, bool sorted);

    protected static void NewLine(StringBuilder b, int depth)
    {
        if (depth >= 0)
        {
            b.Append('\n').Append(' ', depth * 2);
        }
    }

    internal static void WriteString(StringBuilder b, string value)
    {
        b.Append('"');
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (char.IsHighSurrogate(ch) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                b.Append(ch).Append(value[++i]);
                continue;
            }

            // An unpaired surrogate is written as \uXXXX, so it stays distinct from every other character.
            if (char.IsSurrogate(ch))
            {
                b.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                continue;
            }

            switch (ch)
            {
                case '"': b.Append("\\\""); break;
                case '\\': b.Append("\\\\"); break;
                case '\n': b.Append("\\n"); break;
                case '\r': b.Append("\\r"); break;
                case '\t': b.Append("\\t"); break;
                default:
                    if (ch < ' ')
                    {
                        b.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        b.Append(ch);
                    }

                    break;
            }
        }

        b.Append('"');
    }

    private sealed class Reader
    {
        // The JSON number grammar (RFC 8259): no leading zeros, no leading '+', digits on both sides of '.'.
        private static readonly Regex NumberGrammar =
            new(@"^-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?$", RegexOptions.CultureInvariant);

        private readonly string _s;
        private int _i;
        private int _depth;

        public Reader(string s) => _s = s;

        private void Enter()
        {
            if (++_depth > MaxDepth)
            {
                throw Error("Nested more than " + MaxDepth + " levels deep");
            }
        }

        public int Position => _i;

        public bool AtEnd => _i >= _s.Length;

        public void SkipWhitespace()
        {
            while (_i < _s.Length && (_s[_i] == ' ' || _s[_i] == '\t' || _s[_i] == '\n' || _s[_i] == '\r'))
            {
                _i++;
            }
        }

        public JsonNode ReadValue()
        {
            SkipWhitespace();
            if (AtEnd)
            {
                throw Error("Unexpected end of the JSON text");
            }

            switch (_s[_i])
            {
                case '{':
                case '[':
                    Enter();
                    JsonNode nested = _s[_i] == '{' ? ReadObject() : ReadArray();
                    _depth--;
                    return nested;
                case '"': return new JsonValue(ReadString(), JsonValueKind.String);
                case 't': Expect("true"); return JsonValue.True;
                case 'f': Expect("false"); return JsonValue.False;
                case 'n': Expect("null"); return JsonValue.Null;
                default: return ReadNumber();
            }
        }

        private JsonObject ReadObject()
        {
            var obj = new JsonObject();
            _i++;
            SkipWhitespace();
            if (_i < _s.Length && _s[_i] == '}')
            {
                _i++;
                return obj;
            }

            while (true)
            {
                SkipWhitespace();
                if (AtEnd || _s[_i] != '"')
                {
                    throw Error("Expected a property name");
                }

                var name = ReadString();
                SkipWhitespace();
                if (AtEnd || _s[_i] != ':')
                {
                    throw Error("Expected ':'");
                }

                _i++;
                if (obj.Contains(name))
                {
                    throw Error("Duplicate property \"" + name + "\"");
                }

                obj.Add(name, ReadValue());
                SkipWhitespace();
                if (AtEnd)
                {
                    throw Error("Unexpected end of the JSON text");
                }

                if (_s[_i] == ',')
                {
                    _i++;
                    continue;
                }

                if (_s[_i] == '}')
                {
                    _i++;
                    return obj;
                }

                throw Error("Expected ',' or '}'");
            }
        }

        private JsonArray ReadArray()
        {
            var array = new JsonArray();
            _i++;
            SkipWhitespace();
            if (_i < _s.Length && _s[_i] == ']')
            {
                _i++;
                return array;
            }

            while (true)
            {
                array.Items.Add(ReadValue());
                SkipWhitespace();
                if (AtEnd)
                {
                    throw Error("Unexpected end of the JSON text");
                }

                if (_s[_i] == ',')
                {
                    _i++;
                    continue;
                }

                if (_s[_i] == ']')
                {
                    _i++;
                    return array;
                }

                throw Error("Expected ',' or ']'");
            }
        }

        private string ReadString()
        {
            _i++;
            var b = new StringBuilder();
            while (true)
            {
                if (AtEnd)
                {
                    throw Error("Unterminated string");
                }

                var ch = _s[_i++];
                if (ch == '"')
                {
                    return b.ToString();
                }

                if (ch < ' ')
                {
                    throw Error("Unescaped control character in a string");
                }

                if (ch != '\\')
                {
                    b.Append(ch);
                    continue;
                }

                if (AtEnd)
                {
                    throw Error("Unterminated string");
                }

                var esc = _s[_i++];
                switch (esc)
                {
                    case '"': b.Append('"'); break;
                    case '\\': b.Append('\\'); break;
                    case '/': b.Append('/'); break;
                    case 'b': b.Append('\b'); break;
                    case 'f': b.Append('\f'); break;
                    case 'n': b.Append('\n'); break;
                    case 'r': b.Append('\r'); break;
                    case 't': b.Append('\t'); break;
                    case 'u':
                        if (_i + 4 > _s.Length || !_s.Substring(_i, 4).All(Uri.IsHexDigit))
                        {
                            throw Error("Bad \\u escape");
                        }

                        b.Append((char)int.Parse(_s.Substring(_i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        _i += 4;
                        break;
                    default:
                        throw Error("Bad escape \\" + esc);
                }
            }
        }

        private JsonValue ReadNumber()
        {
            var start = _i;
            while (_i < _s.Length && "+-0123456789.eE".IndexOf(_s[_i]) >= 0)
            {
                _i++;
            }

            var text = _s.Substring(start, _i - start);
            if (!NumberGrammar.IsMatch(text))
            {
                throw Error(text.Length == 0 ? "Unexpected character" : "Bad number \"" + text + "\"");
            }

            return new JsonValue(text, JsonValueKind.Number);
        }

        private void Expect(string word)
        {
            if (string.CompareOrdinal(_s, _i, word, 0, word.Length) != 0)
            {
                throw Error("Unexpected character");
            }

            _i += word.Length;
        }

        private FormatException Error(string message) =>
            new(message + " at position " + _i + ".");
    }
}

internal enum JsonValueKind
{
    String,
    Number,
    True,
    False,
    Null,
}

internal sealed class JsonValue : JsonNode
{
    public static readonly JsonValue True = new("true", JsonValueKind.True);
    public static readonly JsonValue False = new("false", JsonValueKind.False);
    public static readonly JsonValue Null = new("null", JsonValueKind.Null);

    // For a string, the text itself; otherwise the literal as written.
    public JsonValue(string text, JsonValueKind kind)
    {
        Text = text;
        Kind = kind;
    }

    public string Text { get; }

    public JsonValueKind Kind { get; }

    public static JsonNode From(string? value) => value is null ? Null : new JsonValue(value, JsonValueKind.String);

    public static JsonNode From(bool value) => value ? True : False;

    public static JsonNode From(int value) => From((int?)value);

    public static JsonNode From(int? value) =>
        value is null ? Null : new JsonValue(value.Value.ToString(CultureInfo.InvariantCulture), JsonValueKind.Number);

    public static JsonNode From(double value) => new JsonValue(value.ToString("R", CultureInfo.InvariantCulture), JsonValueKind.Number);

    public static JsonNode From(DateTimeOffset? value) =>
        From(value?.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));

    internal override void Write(StringBuilder b, int depth, bool sorted)
    {
        if (Kind == JsonValueKind.String)
        {
            WriteString(b, Text);
        }
        else
        {
            b.Append(Text);
        }
    }
}

internal sealed class JsonArray : JsonNode
{
    public JsonArray()
    {
    }

    public JsonArray(IEnumerable<JsonNode> items) => Items.AddRange(items);

    public List<JsonNode> Items { get; } = new();

    public static JsonArray Strings(IEnumerable<string> values) => new(values.Select(v => JsonValue.From(v)));

    internal override void Write(StringBuilder b, int depth, bool sorted)
    {
        b.Append('[');
        for (var i = 0; i < Items.Count; i++)
        {
            if (i > 0)
            {
                b.Append(',');
            }

            NewLine(b, depth < 0 ? -1 : depth + 1);
            Items[i].Write(b, depth < 0 ? -1 : depth + 1, sorted);
        }

        if (Items.Count > 0)
        {
            NewLine(b, depth);
        }

        b.Append(']');
    }
}

internal sealed class JsonObject : JsonNode
{
    private readonly List<KeyValuePair<string, JsonNode>> _properties = new();

    public IReadOnlyList<KeyValuePair<string, JsonNode>> Properties => _properties;

    public JsonNode? this[string name] => _properties.FirstOrDefault(p => p.Key == name).Value;

    public bool Contains(string name) => _properties.Any(p => p.Key == name);

    public JsonObject Add(string name, JsonNode value)
    {
        _properties.Add(new KeyValuePair<string, JsonNode>(name, value));
        return this;
    }

    public JsonObject Add(string name, string? value) => Add(name, JsonValue.From(value));

    public JsonObject Add(string name, bool value) => Add(name, JsonValue.From(value));

    public JsonObject Add(string name, int value) => Add(name, JsonValue.From(value));

    public JsonObject Add(string name, int? value) => Add(name, JsonValue.From(value));

    public JsonObject Add(string name, double value) => Add(name, JsonValue.From(value));

    public JsonObject Add(string name, DateTimeOffset? value) => Add(name, JsonValue.From(value));

    public static JsonObject Map(IEnumerable<KeyValuePair<string, string>> map)
    {
        var obj = new JsonObject();
        foreach (var pair in map)
        {
            obj.Add(pair.Key, pair.Value);
        }

        return obj;
    }

    /// <summary>A shallow copy without the named properties.</summary>
    public JsonObject Without(params string[] names)
    {
        var copy = new JsonObject();
        foreach (var p in _properties.Where(p => Array.IndexOf(names, p.Key) < 0))
        {
            copy.Add(p.Key, p.Value);
        }

        return copy;
    }

    public string? GetString(string name) => this[name] is JsonValue { Kind: JsonValueKind.String } v ? v.Text : null;

    internal override void Write(StringBuilder b, int depth, bool sorted)
    {
        b.Append('{');
        var properties = sorted
            ? _properties.OrderBy(p => p.Key, StringComparer.Ordinal).ToList()
            : _properties;
        for (var i = 0; i < properties.Count; i++)
        {
            if (i > 0)
            {
                b.Append(',');
            }

            NewLine(b, depth < 0 ? -1 : depth + 1);
            WriteString(b, properties[i].Key);
            b.Append(depth < 0 ? ":" : ": ");
            properties[i].Value.Write(b, depth < 0 ? -1 : depth + 1, sorted);
        }

        if (properties.Count > 0)
        {
            NewLine(b, depth);
        }

        b.Append('}');
    }
}
