using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace YouTube.Json
{
    // Same names and behaviour as Windows.Data.Json, but plain managed objects. There every
    // single value is a COM object with its own wrapper and finalizer: walking one watch page
    // took a Lumia 950 many seconds and hundreds of garbage collections, each of which also
    // stops the UI thread. Here a value is one small object and text is decoded when it is read.
    public enum JsonValueType { Null, Boolean, Number, String, Array, Object }

    public interface IJsonValue
    {
        JsonValueType ValueType { get; }
        string GetString();
        double GetNumber();
        bool GetBoolean();
        JsonArray GetArray();
        JsonObject GetObject();
        string Stringify();
    }

    public abstract class JsonValue : IJsonValue
    {
        internal JsonValue() { }

        public abstract JsonValueType ValueType { get; }
        internal abstract void Write(StringBuilder target);

        public virtual string GetString() { throw WrongType("string"); }
        public virtual double GetNumber() { throw WrongType("number"); }
        public virtual bool GetBoolean() { throw WrongType("boolean"); }
        public virtual JsonArray GetArray() { throw WrongType("array"); }
        public virtual JsonObject GetObject() { throw WrongType("object"); }

        public string Stringify()
        {
            var target = new StringBuilder();
            Write(target);
            return target.ToString();
        }

        public override string ToString() { return Stringify(); }

        public static JsonValue CreateStringValue(string value) { return new JsonText(value ?? string.Empty); }
        public static JsonValue CreateNumberValue(double value) { return new JsonNumber(value.ToString("R", CultureInfo.InvariantCulture)); }
        public static JsonValue CreateBooleanValue(bool value) { return value ? JsonLiteral.True : JsonLiteral.False; }
        public static JsonValue CreateNullValue() { return JsonLiteral.Null; }

        public static JsonValue Parse(string input)
        {
            JsonValue result;
            if (!TryParse(input, out result)) throw new FormatException("Invalid JSON string.");
            return result;
        }

        public static bool TryParse(string input, out JsonValue result)
        {
            result = string.IsNullOrEmpty(input) ? null : new JsonReader(input).ReadDocument();
            return result != null;
        }

        private InvalidOperationException WrongType(string wanted)
        {
            return new InvalidOperationException("This JSON value is not a " + wanted + ", it is " + ValueType + ".");
        }

        internal static void WriteText(StringBuilder target, string value)
        {
            target.Append('"');
            var plain = 0;
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c >= ' ' && c != '"' && c != '\\') continue;
                target.Append(value, plain, i - plain);
                plain = i + 1;
                switch (c)
                {
                    case '"': target.Append("\\\""); break;
                    case '\\': target.Append("\\\\"); break;
                    case '\b': target.Append("\\b"); break;
                    case '\f': target.Append("\\f"); break;
                    case '\n': target.Append("\\n"); break;
                    case '\r': target.Append("\\r"); break;
                    case '\t': target.Append("\\t"); break;
                    default: target.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture)); break;
                }
            }
            target.Append(value, plain, value.Length - plain).Append('"');
        }
    }

    internal sealed class JsonLiteral : JsonValue
    {
        internal static readonly JsonLiteral Null = new JsonLiteral(JsonValueType.Null, false, "null");
        internal static readonly JsonLiteral True = new JsonLiteral(JsonValueType.Boolean, true, "true");
        internal static readonly JsonLiteral False = new JsonLiteral(JsonValueType.Boolean, false, "false");

        private readonly JsonValueType _type;
        private readonly bool _value;
        internal readonly string Text;

        private JsonLiteral(JsonValueType type, bool value, string text)
        {
            _type = type;
            _value = value;
            Text = text;
        }

        public override JsonValueType ValueType { get { return _type; } }
        public override bool GetBoolean() { return _type == JsonValueType.Boolean ? _value : base.GetBoolean(); }
        internal override void Write(StringBuilder target) { target.Append(Text); }
    }

    internal sealed class JsonNumber : JsonValue
    {
        private readonly string _text;

        internal JsonNumber(string text) { _text = text; }

        public override JsonValueType ValueType { get { return JsonValueType.Number; } }
        internal override void Write(StringBuilder target) { target.Append(_text); }

        public override double GetNumber()
        {
            return double.Parse(_text, NumberStyles.Float, CultureInfo.InvariantCulture);
        }
    }

    internal sealed class JsonText : JsonValue
    {
        private readonly string _source;
        private readonly int _start;
        private readonly int _length;
        private string _value;

        internal JsonText(string value) { _value = value; }

        internal JsonText(string source, int start, int length)
        {
            _source = source;
            _start = start;
            _length = length;
        }

        public override JsonValueType ValueType { get { return JsonValueType.String; } }
        internal override void Write(StringBuilder target) { WriteText(target, GetString()); }

        public override string GetString()
        {
            var value = _value;
            if (value == null) _value = value = Decode(_source, _start, _length);
            return value;
        }

        // The reader has already checked every escape.
        internal static string Decode(string source, int start, int length)
        {
            var end = start + length;
            var next = length == 0 ? -1 : source.IndexOf('\\', start, length);
            if (next < 0) return source.Substring(start, length);

            var result = new StringBuilder(length);
            while (next >= 0)
            {
                result.Append(source, start, next - start);
                var c = source[next + 1];
                start = next + 2;
                switch (c)
                {
                    case 'b': result.Append('\b'); break;
                    case 'f': result.Append('\f'); break;
                    case 'n': result.Append('\n'); break;
                    case 'r': result.Append('\r'); break;
                    case 't': result.Append('\t'); break;
                    case 'u':
                        result.Append((char)((Hex(source[start]) << 12) | (Hex(source[start + 1]) << 8)
                            | (Hex(source[start + 2]) << 4) | Hex(source[start + 3])));
                        start += 4;
                        break;
                    default: result.Append(c); break;
                }
                next = start < end ? source.IndexOf('\\', start, end - start) : -1;
            }
            return result.Append(source, start, end - start).ToString();
        }

        internal static int Hex(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }
    }

    public sealed class JsonArray : JsonValue, IList<IJsonValue>
    {
        private static readonly IJsonValue[] Empty = new IJsonValue[0];
        private IJsonValue[] _items;
        private int _count;

        public JsonArray() { _items = Empty; }
        internal JsonArray(IJsonValue[] items) { _items = items; _count = items.Length; }

        public new static JsonArray Parse(string input)
        {
            JsonArray result;
            if (!TryParse(input, out result)) throw new FormatException("Invalid JSON array.");
            return result;
        }

        public static bool TryParse(string input, out JsonArray result)
        {
            JsonValue value;
            JsonValue.TryParse(input, out value);
            result = value as JsonArray;
            return result != null;
        }

        public override JsonValueType ValueType { get { return JsonValueType.Array; } }
        public override JsonArray GetArray() { return this; }

        public int Count { get { return _count; } }
        public bool IsReadOnly { get { return false; } }

        public IJsonValue this[int index]
        {
            get { Check(index); return _items[index]; }
            set { Check(index); _items[index] = value; }
        }

        public JsonObject GetObjectAt(uint index) { return this[(int)index].GetObject(); }
        public JsonArray GetArrayAt(uint index) { return this[(int)index].GetArray(); }
        public string GetStringAt(uint index) { return this[(int)index].GetString(); }
        public double GetNumberAt(uint index) { return this[(int)index].GetNumber(); }
        public bool GetBooleanAt(uint index) { return this[(int)index].GetBoolean(); }

        public void Add(IJsonValue item) { Insert(_count, item); }

        public void Insert(int index, IJsonValue item)
        {
            if (index < 0 || index > _count) throw new ArgumentOutOfRangeException("index");
            if (_count == _items.Length) Array.Resize(ref _items, Math.Max(4, _count * 2));
            Array.Copy(_items, index, _items, index + 1, _count - index);
            _items[index] = item;
            _count++;
        }

        public void RemoveAt(int index)
        {
            Check(index);
            Array.Copy(_items, index + 1, _items, index, _count - index - 1);
            _items[--_count] = null;
        }

        public bool Remove(IJsonValue item)
        {
            var index = IndexOf(item);
            if (index >= 0) RemoveAt(index);
            return index >= 0;
        }

        public void Clear() { _items = Empty; _count = 0; }
        public int IndexOf(IJsonValue item) { return Array.IndexOf(_items, item, 0, _count); }
        public bool Contains(IJsonValue item) { return IndexOf(item) >= 0; }
        public void CopyTo(IJsonValue[] array, int index) { Array.Copy(_items, 0, array, index, _count); }

        public Enumerator GetEnumerator() { return new Enumerator(this); }
        IEnumerator<IJsonValue> IEnumerable<IJsonValue>.GetEnumerator() { return GetEnumerator(); }
        IEnumerator IEnumerable.GetEnumerator() { return GetEnumerator(); }

        internal override void Write(StringBuilder target)
        {
            target.Append('[');
            for (var i = 0; i < _count; i++)
            {
                if (i > 0) target.Append(',');
                JsonObject.WriteValue(target, _items[i]);
            }
            target.Append(']');
        }

        private void Check(int index)
        {
            if (index < 0 || index >= _count) throw new ArgumentOutOfRangeException("index");
        }

        public struct Enumerator : IEnumerator<IJsonValue>
        {
            private readonly JsonArray _owner;
            private int _index;

            internal Enumerator(JsonArray owner) { _owner = owner; _index = -1; }
            public IJsonValue Current { get { return _owner._items[_index]; } }
            object IEnumerator.Current { get { return Current; } }
            public bool MoveNext() { return ++_index < _owner._count; }
            public void Reset() { _index = -1; }
            public void Dispose() { }
        }
    }

    public sealed class JsonObject : JsonValue, IDictionary<string, IJsonValue>
    {
        // Nearly every object has a handful of fields, where a plain scan beats hashing.
        private const int ScanLimit = 16;
        private static readonly KeyValuePair<string, IJsonValue>[] Empty = new KeyValuePair<string, IJsonValue>[0];

        private KeyValuePair<string, IJsonValue>[] _items;
        private int _count;
        private Dictionary<string, int> _index;

        public JsonObject() { _items = Empty; }
        internal JsonObject(KeyValuePair<string, IJsonValue>[] items) { _items = items; _count = items.Length; }

        public new static JsonObject Parse(string input)
        {
            JsonObject result;
            if (!TryParse(input, out result)) throw new FormatException("Invalid JSON object.");
            return result;
        }

        public static bool TryParse(string input, out JsonObject result)
        {
            JsonValue value;
            JsonValue.TryParse(input, out value);
            result = value as JsonObject;
            return result != null;
        }

        public override JsonValueType ValueType { get { return JsonValueType.Object; } }
        public override JsonObject GetObject() { return this; }

        public int Count { get { return _count; } }
        public bool IsReadOnly { get { return false; } }

        public JsonValue GetNamedValue(string name) { return (JsonValue)this[name]; }
        public JsonObject GetNamedObject(string name) { return this[name].GetObject(); }
        public JsonArray GetNamedArray(string name) { return this[name].GetArray(); }
        public string GetNamedString(string name) { return this[name].GetString(); }
        public double GetNamedNumber(string name) { return this[name].GetNumber(); }
        public bool GetNamedBoolean(string name) { return this[name].GetBoolean(); }

        public JsonValue GetNamedValue(string name, JsonValue defaultValue) { var i = Find(name); return i < 0 ? defaultValue : (JsonValue)_items[i].Value; }
        public JsonObject GetNamedObject(string name, JsonObject defaultValue) { var i = Find(name); return i < 0 ? defaultValue : _items[i].Value.GetObject(); }
        public JsonArray GetNamedArray(string name, JsonArray defaultValue) { var i = Find(name); return i < 0 ? defaultValue : _items[i].Value.GetArray(); }
        public string GetNamedString(string name, string defaultValue) { var i = Find(name); return i < 0 ? defaultValue : _items[i].Value.GetString(); }
        public double GetNamedNumber(string name, double defaultValue) { var i = Find(name); return i < 0 ? defaultValue : _items[i].Value.GetNumber(); }
        public bool GetNamedBoolean(string name, bool defaultValue) { var i = Find(name); return i < 0 ? defaultValue : _items[i].Value.GetBoolean(); }

        public bool ContainsKey(string key) { return Find(key) >= 0; }

        public bool TryGetValue(string key, out IJsonValue value)
        {
            var i = Find(key);
            value = i < 0 ? null : _items[i].Value;
            return i >= 0;
        }

        public IJsonValue this[string key]
        {
            get
            {
                var i = Find(key);
                if (i < 0) throw new KeyNotFoundException("JSON value not found: " + key);
                return _items[i].Value;
            }
            set { SetNamedValue(key, value); }
        }

        public void SetNamedValue(string name, IJsonValue value)
        {
            var i = Find(name);
            var item = new KeyValuePair<string, IJsonValue>(name, value);
            if (i >= 0)
            {
                _items[i] = item;
                return;
            }
            if (_count == _items.Length) Array.Resize(ref _items, Math.Max(4, _count * 2));
            _items[_count++] = item;
            _index = null;
        }

        public void Add(string key, IJsonValue value)
        {
            if (ContainsKey(key)) throw new ArgumentException("The JSON object already has the key " + key + ".");
            SetNamedValue(key, value);
        }

        public bool Remove(string key)
        {
            var i = Find(key);
            if (i < 0) return false;
            Array.Copy(_items, i + 1, _items, i, _count - i - 1);
            _items[--_count] = new KeyValuePair<string, IJsonValue>();
            _index = null;
            return true;
        }

        public void Clear() { _items = Empty; _count = 0; _index = null; }

        public ICollection<string> Keys
        {
            get
            {
                var keys = new string[_count];
                for (var i = 0; i < keys.Length; i++) keys[i] = _items[i].Key;
                return keys;
            }
        }

        public ICollection<IJsonValue> Values
        {
            get
            {
                var values = new IJsonValue[_count];
                for (var i = 0; i < values.Length; i++) values[i] = _items[i].Value;
                return values;
            }
        }

        public void Add(KeyValuePair<string, IJsonValue> item) { Add(item.Key, item.Value); }
        public bool Contains(KeyValuePair<string, IJsonValue> item) { var i = Find(item.Key); return i >= 0 && ReferenceEquals(_items[i].Value, item.Value); }
        public bool Remove(KeyValuePair<string, IJsonValue> item) { return Contains(item) && Remove(item.Key); }
        public void CopyTo(KeyValuePair<string, IJsonValue>[] array, int index) { Array.Copy(_items, 0, array, index, _count); }

        public Enumerator GetEnumerator() { return new Enumerator(this); }
        IEnumerator<KeyValuePair<string, IJsonValue>> IEnumerable<KeyValuePair<string, IJsonValue>>.GetEnumerator() { return GetEnumerator(); }
        IEnumerator IEnumerable.GetEnumerator() { return GetEnumerator(); }

        internal override void Write(StringBuilder target)
        {
            target.Append('{');
            for (var i = 0; i < _count; i++)
            {
                if (i > 0) target.Append(',');
                WriteText(target, _items[i].Key);
                target.Append(':');
                WriteValue(target, _items[i].Value);
            }
            target.Append('}');
        }

        internal static void WriteValue(StringBuilder target, IJsonValue value)
        {
            ((JsonValue)value ?? JsonLiteral.Null).Write(target);
        }

        private int Find(string name)
        {
            if (name == null) throw new ArgumentNullException("name");
            if (_count > ScanLimit)
            {
                var index = _index;
                if (index == null)
                {
                    // Built aside and published whole: parsed objects are read from several threads.
                    index = new Dictionary<string, int>(_count, StringComparer.Ordinal);
                    for (var i = 0; i < _count; i++) index[_items[i].Key] = i;
                    _index = index;
                }
                int found;
                return index.TryGetValue(name, out found) ? found : -1;
            }
            var items = _items;
            for (var i = 0; i < _count; i++)
                if (string.Equals(items[i].Key, name)) return i;
            return -1;
        }

        public struct Enumerator : IEnumerator<KeyValuePair<string, IJsonValue>>
        {
            private readonly JsonObject _owner;
            private int _index;

            internal Enumerator(JsonObject owner) { _owner = owner; _index = -1; }
            public KeyValuePair<string, IJsonValue> Current { get { return _owner._items[_index]; } }
            object IEnumerator.Current { get { return Current; } }
            public bool MoveNext() { return ++_index < _owner._count; }
            public void Reset() { _index = -1; }
            public void Dispose() { }
        }
    }

    // One pass over the text. Returns null for anything that is not strict JSON.
    internal sealed class JsonReader
    {
        private const int MaxDepth = 512;
        // Field names repeat thousands of times; sharing them saves most string allocations.
        // Slots are only a cache: a lost race between threads costs one more string.
        private static readonly string[] KnownNames = new string[4096];

        private readonly string _text;
        private int _position;
        private KeyValuePair<string, IJsonValue>[] _fields = new KeyValuePair<string, IJsonValue>[64];
        private int _fieldCount;
        private IJsonValue[] _elements = new IJsonValue[64];
        private int _elementCount;

        internal JsonReader(string text) { _text = text; }

        internal JsonValue ReadDocument()
        {
            var value = ReadValue(0);
            if (value == null) return null;
            SkipSpace();
            return _position == _text.Length ? value : null;
        }

        private JsonValue ReadValue(int depth)
        {
            if (depth > MaxDepth) return null;
            SkipSpace();
            if (_position >= _text.Length) return null;
            switch (_text[_position])
            {
                case '{': return ReadObject(depth);
                case '[': return ReadArray(depth);
                case '"':
                    int start, length;
                    return SkipText(out start, out length) ? new JsonText(_text, start, length) : null;
                case 't': return ReadLiteral(JsonLiteral.True);
                case 'f': return ReadLiteral(JsonLiteral.False);
                case 'n': return ReadLiteral(JsonLiteral.Null);
                default: return ReadNumber();
            }
        }

        private JsonValue ReadObject(int depth)
        {
            var first = _fieldCount;
            _position++;
            if (TryTake('}')) return new JsonObject();
            do
            {
                SkipSpace();
                int start, length;
                if (_position >= _text.Length || _text[_position] != '"' || !SkipText(out start, out length)) return null;
                var name = GetName(start, length);
                if (!TryTake(':')) return null;
                var value = ReadValue(depth + 1);
                if (value == null) return null;

                var item = new KeyValuePair<string, IJsonValue>(name, value);
                var same = _fieldCount - 1;
                while (same >= first && !string.Equals(_fields[same].Key, name)) same--;
                if (same >= first)
                {
                    _fields[same] = item;
                    continue;
                }
                if (_fieldCount == _fields.Length) Array.Resize(ref _fields, _fieldCount * 2);
                _fields[_fieldCount++] = item;
            }
            while (TryTake(','));
            if (!TryTake('}')) return null;

            var items = new KeyValuePair<string, IJsonValue>[_fieldCount - first];
            Array.Copy(_fields, first, items, 0, items.Length);
            _fieldCount = first;
            return new JsonObject(items);
        }

        private JsonValue ReadArray(int depth)
        {
            var first = _elementCount;
            _position++;
            if (TryTake(']')) return new JsonArray();
            do
            {
                var value = ReadValue(depth + 1);
                if (value == null) return null;
                if (_elementCount == _elements.Length) Array.Resize(ref _elements, _elementCount * 2);
                _elements[_elementCount++] = value;
            }
            while (TryTake(','));
            if (!TryTake(']')) return null;

            var items = new IJsonValue[_elementCount - first];
            Array.Copy(_elements, first, items, 0, items.Length);
            _elementCount = first;
            return new JsonArray(items);
        }

        // Leaves the position after the closing quote.
        private bool SkipText(out int start, out int length)
        {
            var text = _text;
            var i = _position + 1;
            start = i;
            length = 0;
            while (i < text.Length)
            {
                var c = text[i];
                if (c == '"')
                {
                    length = i - start;
                    _position = i + 1;
                    return true;
                }
                if (c < ' ') return false;
                if (c != '\\')
                {
                    i++;
                    continue;
                }
                if (++i >= text.Length) return false;
                switch (text[i])
                {
                    case '"': case '\\': case '/': case 'b': case 'f': case 'n': case 'r': case 't':
                        i++;
                        break;
                    case 'u':
                        if (i + 4 >= text.Length) return false;
                        for (var digit = 1; digit <= 4; digit++)
                            if (JsonText.Hex(text[i + digit]) < 0) return false;
                        i += 5;
                        break;
                    default: return false;
                }
            }
            return false;
        }

        private string GetName(int start, int length)
        {
            if (length == 0) return string.Empty;
            var hash = length;
            for (var i = start; i < start + length; i++) hash = hash * 31 + _text[i];
            var slot = (hash ^ (hash >> 12)) & (KnownNames.Length - 1);
            var known = KnownNames[slot];
            if (known != null && known.Length == length
                && string.CompareOrdinal(known, 0, _text, start, length) == 0)
                return known;

            var name = JsonText.Decode(_text, start, length);
            if (length <= 64 && name.Length == length) KnownNames[slot] = name; // only names without escapes
            return name;
        }

        private JsonValue ReadLiteral(JsonLiteral literal)
        {
            if (string.CompareOrdinal(_text, _position, literal.Text, 0, literal.Text.Length) != 0) return null;
            _position += literal.Text.Length;
            return literal;
        }

        private JsonValue ReadNumber()
        {
            var start = _position;
            if (Current == '-') _position++;
            if (Current == '0') _position++;
            else if (!SkipDigits()) return null;
            if (Current == '.')
            {
                _position++;
                if (!SkipDigits()) return null;
            }
            if (Current == 'e' || Current == 'E')
            {
                _position++;
                if (Current == '+' || Current == '-') _position++;
                if (!SkipDigits()) return null;
            }
            return new JsonNumber(_text.Substring(start, _position - start));
        }

        private char Current { get { return _position < _text.Length ? _text[_position] : '\0'; } }

        private bool SkipDigits()
        {
            var start = _position;
            while (_position < _text.Length && _text[_position] >= '0' && _text[_position] <= '9') _position++;
            return _position > start;
        }

        private bool TryTake(char expected)
        {
            SkipSpace();
            if (_position >= _text.Length || _text[_position] != expected) return false;
            _position++;
            return true;
        }

        private void SkipSpace()
        {
            while (_position < _text.Length)
            {
                var c = _text[_position];
                if (c != ' ' && c != '\n' && c != '\r' && c != '\t') return;
                _position++;
            }
        }
    }
}
