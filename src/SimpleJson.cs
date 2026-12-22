using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace VoyageRecorder
{
    /// <summary>
    /// Minimal RFC-8259 JSON parser and serializer with zero external dependencies, shared between the net471
    /// plugin and net10.0 offline logic checks.
    /// </summary>
    internal static class SimpleJson
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        public static object Parse(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            int index = 0;
            object value = ReadValue(json, ref index);
            SkipWhitespace(json, ref index);
            if (index != json.Length) throw new FormatException("Trailing characters in JSON at " + index);
            return value;
        }

        public static Dictionary<string, object> ParseObject(string json) =>
            Parse(json) as Dictionary<string, object>;

        public static List<object> ParseArray(string json) =>
            Parse(json) as List<object>;

        public static string Stringify(object value)
        {
            var sb = new StringBuilder(256);
            WriteValue(sb, value);
            return sb.ToString();
        }

        public static string Str(this Dictionary<string, object> obj, string key, string fallback = null) =>
            obj != null && obj.TryGetValue(key, out object v) && v is string s ? s : fallback;

        public static double? Num(this Dictionary<string, object> obj, string key)
        {
            if (obj == null || !obj.TryGetValue(key, out object v) || v == null) return null;
            if (v is double d) return d;
            if (v is long l) return l;
            if (v is int i) return i;
            return null;
        }

        public static int? Int(this Dictionary<string, object> obj, string key)
        {
            double? n = obj.Num(key);
            if (!n.HasValue || double.IsNaN(n.Value) || double.IsInfinity(n.Value)) return null;
            double rounded = Math.Round(n.Value);
            if (Math.Abs(n.Value - rounded) > 1e-6 || rounded < int.MinValue || rounded > int.MaxValue) return null;
            return (int)rounded;
        }

        public static bool? Bool(this Dictionary<string, object> obj, string key) =>
            obj != null && obj.TryGetValue(key, out object v) && v is bool b ? b : (bool?)null;

        public static Dictionary<string, object> Obj(this Dictionary<string, object> obj, string key) =>
            obj != null && obj.TryGetValue(key, out object v) ? v as Dictionary<string, object> : null;

        public static List<object> Arr(this Dictionary<string, object> obj, string key) =>
            obj != null && obj.TryGetValue(key, out object v) ? v as List<object> : null;

        private static object ReadValue(string s, ref int i)
        {
            SkipWhitespace(s, ref i);
            if (i >= s.Length) throw new FormatException("Unexpected end of JSON.");
            char c = s[i];
            if (c == '{') return ReadObject(s, ref i);
            if (c == '[') return ReadArray(s, ref i);
            if (c == '"') return ReadString(s, ref i);
            if (c == 't' && Match(s, ref i, "true")) return true;
            if (c == 'f' && Match(s, ref i, "false")) return false;
            if (c == 'n' && Match(s, ref i, "null")) return null;
            if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber(s, ref i);
            throw new FormatException("Unexpected JSON character '" + c + "' at " + i);
        }

        private static Dictionary<string, object> ReadObject(string s, ref int i)
        {
            i++; // '{'
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            SkipWhitespace(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return dict; }
            while (true)
            {
                SkipWhitespace(s, ref i);
                if (i >= s.Length || s[i] != '"') throw new FormatException("Expected string key at " + i);
                string key = ReadString(s, ref i);
                SkipWhitespace(s, ref i);
                if (i >= s.Length || s[i] != ':') throw new FormatException("Expected ':' at " + i);
                i++;
                dict[key] = ReadValue(s, ref i);
                SkipWhitespace(s, ref i);
                if (i >= s.Length) throw new FormatException("Unterminated object.");
                if (s[i] == '}') { i++; return dict; }
                if (s[i] != ',') throw new FormatException("Expected ',' or '}' at " + i);
                i++;
            }
        }

        private static List<object> ReadArray(string s, ref int i)
        {
            i++; // '['
            var list = new List<object>();
            SkipWhitespace(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return list; }
            while (true)
            {
                list.Add(ReadValue(s, ref i));
                SkipWhitespace(s, ref i);
                if (i >= s.Length) throw new FormatException("Unterminated array.");
                if (s[i] == ']') { i++; return list; }
                if (s[i] != ',') throw new FormatException("Expected ',' or ']' at " + i);
                i++;
            }
        }

        private static string ReadString(string s, ref int i)
        {
            i++; // '"'
            // Most strings have no escapes, so they are copied out whole.
            int plain = i;
            while (plain < s.Length && s[plain] != '"' && s[plain] != '\\') plain++;
            if (plain < s.Length && s[plain] == '"')
            {
                string whole = s.Substring(i, plain - i);
                i = plain + 1;
                return whole;
            }
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) throw new FormatException("Unterminated escape.");
                char esc = s[i++];
                switch (esc)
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
                        if (i + 4 > s.Length) throw new FormatException("Short unicode escape.");
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, Invariant));
                        i += 4;
                        break;
                    default: throw new FormatException("Invalid escape '\\" + esc + "'.");
                }
            }
            throw new FormatException("Unterminated string.");
        }

        private static readonly double[] PowersOfTen =
        {
            1e0, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11, 1e12, 1e13, 1e14, 1e15
        };

        private static double ReadNumber(string s, ref int i)
        {
            int start = i;
            long digits = 0;
            int decimals = 0;
            if (s[i] == '-') i++;
            int first = i;
            while (i < s.Length && s[i] >= '0' && s[i] <= '9')
            {
                if (i - first < 15) digits = digits * 10 + (s[i] - '0');
                i++;
            }
            int length = i - first;
            if (i < s.Length && s[i] == '.')
            {
                i++;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                {
                    if (length++ < 15) digits = digits * 10 + (s[i] - '0');
                    decimals++;
                    i++;
                }
            }
            // Up to 15 digits over a power of ten divide to exactly what double.Parse gives, without its cost.
            if (length > 0 && length <= 15 && (i >= s.Length || (s[i] != 'e' && s[i] != 'E')))
            {
                double value = digits / PowersOfTen[decimals];
                return s[start] == '-' ? -value : value;
            }
            if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
            {
                i++;
                if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            }
            return double.Parse(s.Substring(start, i - start), NumberStyles.Float, Invariant);
        }

        private static bool Match(string s, ref int i, string literal)
        {
            if (i + literal.Length > s.Length) return false;
            for (int j = 0; j < literal.Length; j++)
                if (s[i + j] != literal[j]) return false;
            i += literal.Length;
            return true;
        }

        private static void SkipWhitespace(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++;
        }

        private static void WriteValue(StringBuilder sb, object value)
        {
            if (value == null) { sb.Append("null"); return; }
            if (value is bool b) { sb.Append(b ? "true" : "false"); return; }
            if (value is string text) { WriteString(sb, text); return; }
            if (value is int iv) { sb.Append(iv.ToString(Invariant)); return; }
            if (value is long lv) { sb.Append(lv.ToString(Invariant)); return; }
            if (value is double dv)
            {
                if (double.IsNaN(dv) || double.IsInfinity(dv)) sb.Append("null");
                else sb.Append((dv == 0 ? 0 : dv).ToString("G17", Invariant));
                return;
            }
            if (value is float fv)
            {
                if (float.IsNaN(fv) || float.IsInfinity(fv)) sb.Append("null");
                else sb.Append((fv == 0 ? 0 : fv).ToString("G9", Invariant));
                return;
            }
            if (value is IDictionary<string, object> dict)
            {
                sb.Append('{');
                bool first = true;
                foreach (var pair in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, pair.Key);
                    sb.Append(':');
                    WriteValue(sb, pair.Value);
                }
                sb.Append('}');
                return;
            }
            if (value is System.Collections.IEnumerable list)
            {
                sb.Append('[');
                bool first = true;
                foreach (object item in list)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteValue(sb, item);
                }
                sb.Append(']');
                return;
            }
            WriteString(sb, value.ToString());
        }

        public static void WriteString(StringBuilder sb, string text)
        {
            sb.Append('"');
            foreach (char c in text)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\b') sb.Append("\\b");
                else if (c == '\f') sb.Append("\\f");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4", Invariant));
                else sb.Append(c);
            }
            sb.Append('"');
        }
    }
}
