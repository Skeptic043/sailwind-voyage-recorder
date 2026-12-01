using System;
using System.Collections.Generic;
using System.Text;

namespace VoyageRecorder
{
    /// <summary>
    /// Targeted whole-word / phrase filter for user-entered voyage and world names. Allows ordinary profanity
    /// (such as "fuck" or "shit") and avoids naive substring false positives (such as "digger"), while blocking
    /// slurs and hate-speech phrases.
    /// </summary>
    internal static class NameFilter
    {
        // Whole-token blocked slurs (checked against normalized alphanumeric words so innocent words never match).
        private static readonly HashSet<string> BlockedWords = new HashSet<string>(StringComparer.Ordinal)
        {
            "nigger", "niggers", "nigga", "niggas", "niggaz",
            "chink", "chinks", "gook", "gooks", "spic", "spics", "wetback", "wetbacks",
            "kike", "kikes", "beaner", "beaners", "coon", "coons", "darkie", "darkies",
            "raghead", "ragheads", "towelhead", "towelheads", "zipperhead", "zipperheads",
            "faggot", "faggots", "fag", "fags", "dyke", "dykes", "tranny", "trannies",
            "retard", "retards", "retarded",
            "cunt", "cunts",
            "nazi", "nazis", "hitler", "swastika", "kkk",
            "rapist", "rapists", "pedophile", "pedophiles", "pedo", "pedos", "molest", "molester"
        };

        // Multi-word hate / self-harm phrases (checked against space-collapsed normalized text).
        private static readonly string[] BlockedPhrases =
        {
            "white power", "white supremacy", "heil hitler", "sieg heil",
            "kill yourself", "go die", "kys"
        };

        public static bool IsAllowed(string text, out string reason)
        {
            reason = null;
            if (string.IsNullOrWhiteSpace(text)) return true;

            var tokens = Tokenize(text);
            foreach (string token in tokens)
            {
                if (BlockedWords.Contains(token) || BlockedWords.Contains(CollapseRepeats(token)))
                {
                    reason = "That name contains a blocked word. Please choose another name.";
                    return false;
                }
            }

            if (tokens.Count > 0)
            {
                string joined = string.Join(" ", tokens.ToArray());
                foreach (string phrase in BlockedPhrases)
                {
                    if (ContainsPhrase(joined, phrase))
                    {
                        reason = "That name contains a blocked phrase. Please choose another name.";
                        return false;
                    }
                }
            }
            return true;
        }

        private static bool ContainsPhrase(string joined, string phrase)
        {
            int idx = joined.IndexOf(phrase, StringComparison.Ordinal);
            while (idx >= 0)
            {
                bool leftOk = idx == 0 || joined[idx - 1] == ' ';
                int end = idx + phrase.Length;
                bool rightOk = end == joined.Length || joined[end] == ' ';
                if (leftOk && rightOk) return true;
                idx = joined.IndexOf(phrase, idx + 1, StringComparison.Ordinal);
            }
            return false;
        }

        private static List<string> Tokenize(string text)
        {
            var result = new List<string>();
            var current = new StringBuilder();
            foreach (char raw in text)
            {
                char mapped = NormalizeChar(raw);
                if (mapped != '\0') current.Append(mapped);
                else if (current.Length > 0)
                {
                    result.Add(current.ToString());
                    current.Clear();
                }
            }
            if (current.Length > 0) result.Add(current.ToString());
            return result;
        }

        private static char NormalizeChar(char c)
        {
            if (c >= 'a' && c <= 'z') return c;
            if (c >= 'A' && c <= 'Z') return (char)(c - 'A' + 'a');
            switch (c)
            {
                case '0': return 'o';
                case '1': case '!': return 'i';
                case '3': return 'e';
                case '4': case '@': return 'a';
                case '5': case '$': return 's';
                case '7': return 't';
                default: return '\0';
            }
        }

        // Collapses runs of 3+ identical letters ("nigggeer" -> "niggeer" -> "niger" avoided; 2+ -> 1 for repeat evasion).
        private static string CollapseRepeats(string token)
        {
            var sb = new StringBuilder(token.Length);
            char prev = '\0';
            int run = 0;
            foreach (char c in token)
            {
                if (c == prev)
                {
                    run++;
                    if (run <= 2) sb.Append(c);
                }
                else
                {
                    prev = c;
                    run = 1;
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }
    }
}
