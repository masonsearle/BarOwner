using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using BarOwner.Localization;
using UnityEditor;
using UnityEngine;

namespace BarOwner.EditorTools
{
    /// <summary>
    /// BarOwner → Localization → Extract strings: finds every <c>Loc.T("…")</c> / <c>Loc.F("…")</c> in the code and
    /// writes them all to <c>Resources/Localization/_template.tsv</c> (with where each one is used), then adds any new
    /// ones, untranslated, to the end of every language table already there, so a translator only fills the gaps.
    /// </summary>
    public static class LocExtractor
    {
        private const string Root = "Assets/_Project";
        private const string TableDir = "Assets/_Project/Resources/Localization";

        // Loc.T("text") / Loc.T("text", "context") / Loc.F("format", ...)
        private static readonly Regex Call = new(
            @"Loc\.(T|F|Key)\(\s*""((?:[^""\\]|\\.)*)""(?:\s*,\s*""((?:[^""\\]|\\.)*)"")?",
            RegexOptions.Compiled);

        [MenuItem("BarOwner/Localization/Extract strings", priority = 40)]
        public static void Extract()
        {
            var found = Scan(out int files);
            Directory.CreateDirectory(TableDir);

            var sb = new StringBuilder();
            sb.AppendLine("# Pint Pullers: every text in the game. Copy to <code>.tsv (de.tsv, fr.tsv...), put the language's own name on the");
            sb.AppendLine("# #name line, and write each translation after the TAB. Keep {0} {1}... and <b>/<color> tags; \\n is a new line.");
            sb.AppendLine("#name\tEnglish");
            foreach (var kv in found.OrderBy(k => k.Value.First(), System.StringComparer.Ordinal))
            {
                sb.AppendLine("# " + string.Join(", ", kv.Value.Take(3)));
                sb.Append(Loc.Escape(kv.Key)).Append('\t').AppendLine();
            }
            File.WriteAllText(Path.Combine(TableDir, "_template.tsv"), sb.ToString(), new UTF8Encoding(false));

            // Top up the language tables with anything new.
            int added = 0, tables = 0;
            foreach (var path in Directory.GetFiles(TableDir, "*.tsv"))
            {
                string name = Path.GetFileNameWithoutExtension(path);
                if (name.StartsWith("_") || name == Loc.English) continue;
                tables++;
                var have = new HashSet<string>();
                foreach (var line in File.ReadAllLines(path))
                {
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int tab = line.IndexOf('\t');
                    have.Add(Loc.Unescape(tab < 0 ? line : line.Substring(0, tab)));
                }
                var extra = new StringBuilder();
                foreach (var key in found.Keys.Where(k => !have.Contains(k)).OrderBy(k => k, System.StringComparer.Ordinal))
                {
                    extra.Append(Loc.Escape(key)).Append('\t').AppendLine();
                    added++;
                }
                if (extra.Length > 0) File.AppendAllText(path, "\n# --- new since the last extract ---\n" + extra, new UTF8Encoding(false));
            }
            AssetDatabase.Refresh();
            Debug.Log($"[Loc] {found.Count} texts in {files} scripts → {TableDir}/_template.tsv; {added} new line(s) added to {tables} language table(s).");
        }

        /// <summary>Every key in the code, with where it's used.</summary>
        public static Dictionary<string, List<string>> Scan(out int files)
        {
            var found = new Dictionary<string, List<string>>();
            files = 0;
            foreach (var path in Directory.GetFiles(Root, "*.cs", SearchOption.AllDirectories))
            {
                if (path.Replace('\\', '/').EndsWith("Localization/Loc.cs")) continue;
                files++;
                var lines = File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    foreach (Match m in Call.Matches(lines[i]))
                    {
                        string text = CSharpUnescape(m.Groups[2].Value);
                        if (m.Groups[1].Value == "T" && m.Groups[3].Success) text = CSharpUnescape(m.Groups[3].Value) + "|" + text;
                        if (!found.TryGetValue(text, out var where)) found[text] = where = new List<string>();
                        where.Add($"{Path.GetFileName(path)}:{i + 1}");
                    }
                }
            }
            return found;
        }

        private static string CSharpUnescape(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != '\\' || i + 1 >= s.Length) { sb.Append(c); continue; }
                char n = s[++i];
                switch (n)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': break;
                    case 'u':
                        if (i + 4 < s.Length) { sb.Append((char)System.Convert.ToInt32(s.Substring(i + 1, 4), 16)); i += 4; }
                        break;
                    default: sb.Append(n); break;
                }
            }
            return sb.ToString();
        }
    }
}
