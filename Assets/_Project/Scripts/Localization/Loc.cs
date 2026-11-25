using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace BarOwner.Localization
{
    /// <summary>
    /// Every bit of text a player reads goes through here, so the game can be translated.
    ///
    /// The English text is the key (gettext style): <c>Loc.T("Open up!")</c>, and for text with values in it
    /// <c>Loc.F("{0} wants a {1}", name, drink)</c> (numbered holes, so a translation can put them in any order; format
    /// specifiers work as normal, <c>{0:0.0}</c>). The same English in two places that should translate differently
    /// gets a context: <c>Loc.T("Open", "sign")</c>.
    ///
    /// Translations live in <c>Resources/Localization/&lt;code&gt;.tsv</c> (for example <c>de.tsv</c>): one line per text,
    /// <c>key TAB translation</c>, with \n for new lines and \t for tabs; a key with a context is <c>context|English</c>.
    /// The first line can be <c>#name TAB Deutsch</c> (the language's own name, for the settings menu). Anything missing
    /// falls back to English. <c>BarOwner → Localization → Extract strings</c> (Editor) lists every key in the code
    /// into <c>_template.tsv</c>, ready for a translator.
    ///
    /// Changing language reloads the main menu, so nothing needs to re-translate itself while the game runs (a few
    /// lists of lines kept in static fields only switch after a restart).
    /// </summary>
    public static class Loc
    {
        public const string English = "en";
        private const string PrefKey = "bo.language";
        private const string Folder = "Localization";

        private static string _language = English;
        private static Dictionary<string, string> _table;
        private static bool _ready;

        /// <summary>The language in use (a code like "en", "de", "fr").</summary>
        public static string Language => _language;

        /// <summary>
        /// Read the chosen language and load its table before the first scene loads. (Done here and not on first use,
        /// because text is also looked up from static fields, where Unity doesn't allow PlayerPrefs or Resources.)
        /// Anything looked up before this is English.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Init()
        {
            _language = PlayerPrefs.GetString(PrefKey, English);
            _table = null;
            _ready = true;
            if (!IsEnglish) Table();
        }

        public static bool IsEnglish => Language == English;

        /// <summary>Switch language (saved). The caller reloads the menu afterwards.</summary>
        public static void SetLanguage(string code)
        {
            if (string.IsNullOrEmpty(code)) code = English;
            _language = code;
            _table = null;
            PlayerPrefs.SetString(PrefKey, code);
            PlayerPrefs.Save();
        }

        /// <summary>The languages there are tables for (code, own name), English first.</summary>
        public static List<(string code, string name)> Available()
        {
            var list = new List<(string, string)> { (English, "English") };
            foreach (var asset in Resources.LoadAll<TextAsset>(Folder))
            {
                if (asset == null || asset.name.StartsWith("_") || asset.name == English) continue;
                string name = asset.name;
                string text = asset.text;
                if (text.StartsWith("#name\t"))
                {
                    int end = text.IndexOf('\n');
                    name = text.Substring(6, (end < 0 ? text.Length : end) - 6).Trim();
                }
                list.Add((asset.name, name));
            }
            return list;
        }

        // ---------------------------------------------------------------- looking up

        /// <summary>Translate a fixed bit of text (English in, the player's language out).</summary>
        public static string T(string english)
        {
            if (string.IsNullOrEmpty(english) || IsEnglish || !_ready) return english;
            return Table().TryGetValue(english, out var t) && t.Length > 0 ? t : english;
        }

        /// <summary>Translate text that means something different in different places ("Open" the sign vs "Open" a box).</summary>
        public static string T(string english, string context)
        {
            if (string.IsNullOrEmpty(english) || IsEnglish || !_ready) return english;
            var table = Table();
            if (table.TryGetValue(context + "|" + english, out var t) && t.Length > 0) return t;
            return table.TryGetValue(english, out t) && t.Length > 0 ? t : english;
        }

        /// <summary>
        /// Marks text in editor-built UI (scene builders) as translatable without translating it there: the builder
        /// always bakes English into the scene, and <see cref="TranslateTree"/> swaps it when the scene loads.
        /// </summary>
        public static string Key(string english) => english;

        /// <summary>Translate text with values in it: <c>Loc.F("Day {0} report", day)</c>.</summary>
        public static string F(string englishFormat, params object[] args)
        {
            string format = T(englishFormat);
            try { return string.Format(format, args); }
            catch (FormatException)
            {
                // A broken translation shouldn't break the game: fall back to the English.
                try { return string.Format(englishFormat, args); }
                catch (FormatException) { return englishFormat; }
            }
        }

        /// <summary>
        /// Translate the fixed labels under a piece of UI built in the editor (buttons, headings): each Text whose
        /// whole text is a known key. Call once when the UI wakes; text set from code later is translated there.
        /// </summary>
        public static void TranslateTree(Transform root)
        {
            if (root == null || IsEnglish || !_ready) return;
            var table = Table();
            foreach (var text in root.GetComponentsInChildren<Text>(true))
                if (text != null && !string.IsNullOrEmpty(text.text) && table.TryGetValue(text.text, out var t) && t.Length > 0)
                    text.text = t;
        }

        // ---------------------------------------------------------------- the table

        private static Dictionary<string, string> Table()
        {
            if (_table != null) return _table;
            _table = new Dictionary<string, string>();
            var asset = Resources.Load<TextAsset>($"{Folder}/{Language}");
            if (asset == null)
            {
                Debug.LogWarning($"[Loc] No table for '{Language}': using English.");
                return _table;
            }
            foreach (var raw in asset.text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int tab = line.IndexOf('\t');
                if (tab <= 0) continue;
                _table[Unescape(line.Substring(0, tab))] = Unescape(line.Substring(tab + 1));
            }
            return _table;
        }

        /// <summary>\n, \t and \\ in a table file.</summary>
        public static string Unescape(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\' && i + 1 < s.Length)
                {
                    char n = s[++i];
                    sb.Append(n == 'n' ? '\n' : n == 't' ? '\t' : n);
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }

        public static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "").Replace("\n", "\\n");
    }
}
