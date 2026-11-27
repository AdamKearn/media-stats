using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace MediaStats.Core.Util
{
    /// <summary>
    /// Small, dependency-free JSON serializer/parser. MediaStats ships inside two different hosts
    /// that each bundle their own JSON stacks; owning this keeps the plugin free of version conflicts.
    /// Output uses camelCase property names for POCOs.
    /// </summary>
    public static class Json
    {
        public static string Serialize(object value)
        {
            var sb = new StringBuilder(1024);
            Write(sb, value, 0);
            return sb.ToString();
        }

        private static void Write(StringBuilder sb, object v, int depth)
        {
            if (depth > 64) throw new InvalidOperationException("JSON nesting too deep");
            switch (v)
            {
                case null: sb.Append("null"); return;
                case string s: WriteString(sb, s); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); return;
                case long l: sb.Append(l.ToString(CultureInfo.InvariantCulture)); return;
                case short sh: sb.Append(sh.ToString(CultureInfo.InvariantCulture)); return;
                case byte by: sb.Append(by.ToString(CultureInfo.InvariantCulture)); return;
                case uint ui: sb.Append(ui.ToString(CultureInfo.InvariantCulture)); return;
                case ulong ul: sb.Append(ul.ToString(CultureInfo.InvariantCulture)); return;
                case float f: WriteDouble(sb, f); return;
                case double d: WriteDouble(sb, d); return;
                case decimal m: sb.Append(m.ToString(CultureInfo.InvariantCulture)); return;
                case DateTime dt: WriteString(sb, dt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)); return;
                case Enum e: WriteString(sb, e.ToString()); return;
                case Guid g: WriteString(sb, g.ToString("N")); return;
                case IDictionary dict:
                    sb.Append('{');
                    var firstD = true;
                    foreach (DictionaryEntry kv in dict)
                    {
                        if (!firstD) sb.Append(',');
                        firstD = false;
                        WriteString(sb, Convert.ToString(kv.Key, CultureInfo.InvariantCulture));
                        sb.Append(':');
                        Write(sb, kv.Value, depth + 1);
                    }

                    sb.Append('}');
                    return;
                case IEnumerable seq:
                    sb.Append('[');
                    var firstS = true;
                    foreach (var item in seq)
                    {
                        if (!firstS) sb.Append(',');
                        firstS = false;
                        Write(sb, item, depth + 1);
                    }

                    sb.Append(']');
                    return;
                default:
                    WriteObject(sb, v, depth);
                    return;
            }
        }

        private static readonly Dictionary<Type, PropertyInfo[]> PropCache = new Dictionary<Type, PropertyInfo[]>();

        private static void WriteObject(StringBuilder sb, object v, int depth)
        {
            PropertyInfo[] props;
            var t = v.GetType();
            lock (PropCache)
            {
                if (!PropCache.TryGetValue(t, out props))
                {
                    props = Array.FindAll(t.GetProperties(BindingFlags.Public | BindingFlags.Instance), p => p.CanRead && p.GetIndexParameters().Length == 0);
                    PropCache[t] = props;
                }
            }

            sb.Append('{');
            var first = true;
            foreach (var p in props)
            {
                if (!first) sb.Append(',');
                first = false;
                WriteString(sb, CamelCase(p.Name));
                sb.Append(':');
                Write(sb, p.GetValue(v), depth + 1);
            }

            sb.Append('}');
        }

        public static string CamelCase(string name) => string.IsNullOrEmpty(name) || char.IsLower(name[0]) ? name : char.ToLowerInvariant(name[0]) + name.Substring(1);

        private static void WriteDouble(StringBuilder sb, double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) { sb.Append("null"); return; }
            sb.Append(Math.Round(d, 4).ToString("R", CultureInfo.InvariantCulture));
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '<': sb.Append("\\u003c"); break; // safe to embed in HTML
                    case '>': sb.Append("\\u003e"); break;
                    case '&': sb.Append("\\u0026"); break;
                    default:
                        if (c < 0x20 || c == 0x2028 || c == 0x2029) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }

            sb.Append('"');
        }

        // ------------------------------------------------------------------ parsing

        /// <summary>Parses JSON into Dictionary&lt;string,object&gt; / List&lt;object&gt; / string / double / bool / null.</summary>
        public static object Parse(string json)
        {
            if (json == null) return null;
            var p = new Parser(json);
            p.Ws();
            var v = p.Value(0);
            p.Ws();
            if (!p.End) throw new FormatException("Unexpected trailing JSON content at " + p.Pos);
            return v;
        }

        private sealed class Parser
        {
            private readonly string _s;
            private int _i;

            public Parser(string s) { _s = s; }

            public bool End => _i >= _s.Length;

            public int Pos => _i;

            public void Ws() { while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; }

            public object Value(int depth)
            {
                if (depth > 64) throw new FormatException("JSON nesting too deep");
                if (End) throw new FormatException("Unexpected end of JSON");
                var c = _s[_i];
                if (c == '{') return Obj(depth);
                if (c == '[') return Arr(depth);
                if (c == '"') return Str();
                if (c == 't' && Lit("true")) return true;
                if (c == 'f' && Lit("false")) return false;
                if (c == 'n' && Lit("null")) return null;
                return Num();
            }

            private bool Lit(string l)
            {
                if (string.CompareOrdinal(_s, _i, l, 0, l.Length) != 0) throw new FormatException("Invalid JSON literal at " + _i);
                _i += l.Length;
                return true;
            }

            private Dictionary<string, object> Obj(int depth)
            {
                var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                _i++;
                Ws();
                if (!End && _s[_i] == '}') { _i++; return d; }
                while (true)
                {
                    Ws();
                    var k = Str();
                    Ws();
                    Expect(':');
                    Ws();
                    d[k] = Value(depth + 1);
                    Ws();
                    if (Peek() == ',') { _i++; continue; }
                    Expect('}');
                    return d;
                }
            }

            private List<object> Arr(int depth)
            {
                var l = new List<object>();
                _i++;
                Ws();
                if (!End && _s[_i] == ']') { _i++; return l; }
                while (true)
                {
                    Ws();
                    l.Add(Value(depth + 1));
                    Ws();
                    if (Peek() == ',') { _i++; continue; }
                    Expect(']');
                    return l;
                }
            }

            private char Peek() => End ? '\0' : _s[_i];

            private void Expect(char c)
            {
                if (Peek() != c) throw new FormatException("Expected '" + c + "' at " + _i);
                _i++;
            }

            private string Str()
            {
                Expect('"');
                var sb = new StringBuilder();
                while (true)
                {
                    if (End) throw new FormatException("Unterminated string");
                    var c = _s[_i++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    if (End) throw new FormatException("Bad escape");
                    var e = _s[_i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (_i + 4 > _s.Length) throw new FormatException("Bad unicode escape");
                            sb.Append((char)int.Parse(_s.Substring(_i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            _i += 4;
                            break;
                        default: throw new FormatException("Bad escape");
                    }
                }
            }

            private double Num()
            {
                var start = _i;
                while (!End && "+-0123456789.eE".IndexOf(_s[_i]) >= 0) _i++;
                if (start == _i) throw new FormatException("Unexpected character at " + _i);
                return double.Parse(_s.Substring(start, _i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }
    }
}
