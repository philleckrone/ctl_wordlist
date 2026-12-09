// A C# port of CTL_Wordlist\tools\final_syllable_list.py (Text, read_teckit_map,
// split_word, shown_key, read_project and the sort order). Keep the two in step:
// tests\compare_list.py checks that both give the same list.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CtlSpellingMarker
{
    /// <summary>One word of the list (one row of the Python "Words" sheet).</summary>
    public sealed class WordRow
    {
        public string Key;        // final syllable without tone (Unicode, lower case): the group
        public string Shown;      // final syllable as written, without tone, lower case
        public string Final;      // final syllable as written
        public string Ending;     // what comes after the final syllable
        public string Word;       // the word as written (its most common form)
        public int Count;
        public string FirstRef;   // e.g. "MRK 1:4"
        public string Unicode;    // the word in Unicode (NFC)
        public string Lower { get { return Word.ToLowerInvariant(); } }  // SpellingStatus.xml's Word
        public List<int> Places = new List<int>();  // indices into the verse list, each verse once
    }

    /// <summary>One verse's text, for the concordance: markers taken out, as the words are read.</summary>
    public sealed class Verse
    {
        public string Ref;        // e.g. "MRK 1:4"
        public string Text;
    }

    /// <summary>How the project's characters are read (TECkit map for an ANSI project).</summary>
    public sealed class TextConv
    {
        public const string Tones = "\u00AF\"\u02CD\u02CB\uA78C";  // \u00AF " \u02CD \u02CB \uA78C
        public const char Under = '\u0331';                         // combining macron below
        public const char Cgj = '\u034F';                           // combining grapheme joiner

        public readonly bool Ansi;
        private readonly Dictionary<char, string> table = new Dictionary<char, string>();
        private static readonly char[] byteChars = MakeByteChars();
        public readonly Regex WordRe;

        /// <summary>MapFile value for an ANSI project with no map of its own: the Chnctln font's
        /// table built into the program (CHNCTLN.map, embedded).</summary>
        public const string BuiltIn = "<built-in CHNCTLN.map>";

        public TextConv(string mapFile)
        {
            Ansi = mapFile != null;
            if (Ansi)
            {
                string[] map = ReadTeckitMap(mapFile);
                for (int b = 0; b < 256; b++) table[byteChars[b]] = map[b];
                WordRe = AnsiWordRe();
            }
            else
            {
                // Letters, combining marks and tone marks; a " only after something else.
                const string wch = @"(?:[\p{L}\p{Nl}\p{No}]|[\u0300-\u036F\u00AF\u02CD\u02CB\uA78C\u200C\u200D])";
                WordRe = new Regex(wch + "(?:" + wch + "|\")*");
            }
        }

        public string Uni(char c)
        {
            if (!Ansi) return c.ToString();
            string u;
            return table.TryGetValue(c, out u) ? u : c.ToString();
        }

        public string Uni(string s)
        {
            if (!Ansi) return s;
            var sb = new StringBuilder();
            foreach (char c in s) sb.Append(Uni(c));
            return sb.ToString();
        }

        public string Decode(byte[] data)
        {
            if (!Ansi)
            {
                int start = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? 3 : 0;
                return new UTF8Encoding(false, false).GetString(data, start, data.Length - start);
            }
            var chars = new char[data.Length];
            for (int i = 0; i < data.Length; i++) chars[i] = byteChars[data[i]];
            return new string(chars);
        }

        /// <summary>The character Windows-1252 shows for each byte (Latin-1 where 1252 has none).</summary>
        private static char[] MakeByteChars()
        {
            Encoding strict = Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback,
                                                   DecoderFallback.ExceptionFallback);
            var r = new char[256];
            for (int b = 0; b < 256; b++)
            {
                try { r[b] = strict.GetString(new[] { (byte)b })[0]; }
                catch (DecoderFallbackException) { r[b] = (char)b; }
            }
            return r;
        }

        /// <summary>byte -> Unicode text, from the one-byte rules of a TECkit .map file.</summary>
        private static string[] ReadTeckitMap(string path)
        {
            var map = new string[256];
            for (int b = 0; b < 256; b++) map[b] = byteChars[b].ToString();
            var rule = new Regex(@"^\s*0x([0-9A-Fa-f]{2})\s*(?:<>|>)\s*((?:U\+[0-9A-Fa-f]{4,6}\s*)+)");
            var cp = new Regex(@"U\+([0-9A-Fa-f]+)");
            foreach (string line in MapLines(path))
            {
                Match m = rule.Match(line.Split(';')[0]);
                if (!m.Success) continue;
                var sb = new StringBuilder();
                foreach (Match x in cp.Matches(m.Groups[2].Value))
                    sb.Append(char.ConvertFromUtf32(int.Parse(x.Groups[1].Value, NumberStyles.HexNumber)));
                map[int.Parse(m.Groups[1].Value, NumberStyles.HexNumber)] = sb.ToString();
            }
            return map;
        }

        private static IEnumerable<string> MapLines(string path)
        {
            if (path != BuiltIn) return File.ReadAllLines(path, new UTF8Encoding(false, false));
            using (Stream s = typeof(TextConv).Assembly.GetManifestResourceStream("CtlSpellingMarker.CHNCTLN.map"))
            using (var r = new StreamReader(s, new UTF8Encoding(false, false)))
            {
                var lines = new List<string>();
                string line;
                while ((line = r.ReadLine()) != null) lines.Add(line);
                return lines;
            }
        }

        private Regex AnsiWordRe()
        {
            var start = new StringBuilder();
            var cont = new StringBuilder();
            foreach (var kv in table)
            {
                char c = kv.Key;
                string u = kv.Value;
                if (u.Length == 0 || (c < 0x30 && c != '"')) continue;
                char f = u[0];
                if (f == '"') cont.Append(Esc(c));
                else if (IsLetter(f) || IsMark(f) || Tones.IndexOf(f) >= 0 || f == '\u200C' || f == '\u200D')
                    start.Append(Esc(c));
            }
            string s = "[" + start + "]";
            string sc = "[" + start + cont + "]";
            return new Regex(s + sc + "*");
        }

        private static string Esc(char c)
        {
            return "\\u" + ((int)c).ToString("X4");
        }

        public static bool IsLetter(char c)
        {
            switch (CharUnicodeInfo.GetUnicodeCategory(c))
            {
                case UnicodeCategory.UppercaseLetter:
                case UnicodeCategory.LowercaseLetter:
                case UnicodeCategory.TitlecaseLetter:
                case UnicodeCategory.ModifierLetter:
                case UnicodeCategory.OtherLetter:
                    return true;
            }
            return false;
        }

        public static bool IsMark(char c)
        {
            UnicodeCategory k = CharUnicodeInfo.GetUnicodeCategory(c);
            return k == UnicodeCategory.NonSpacingMark || k == UnicodeCategory.SpacingCombiningMark
                || k == UnicodeCategory.EnclosingMark;
        }
    }

    public static class WordList
    {
        private static readonly string[] Endings = { "s", "pa", "pas" };
        private static readonly Regex SkipLine = new Regex(@"^\\(id|rem|toc\d*|h|ide|sts|restore)\b");
        private static readonly Regex[] Remove =
        {
            new Regex(@"\\x .*?\\x\*", RegexOptions.Singleline),   // cross-references
            new Regex(@"\\fig .*?\\fig\*", RegexOptions.Singleline),// figures
            new Regex(@"\\(fr|xo) [^\\]*"),                         // note origin refs
            new Regex(@"\|[^\\]*(?=\\w\*)"),                        // \w word|lemma attributes
        };
        private static readonly Regex Marker = new Regex(@"\\[A-Za-z0-9+]+\*?");
        private static readonly Regex IdLine = new Regex(@"^\\id (\S+)");
        private static readonly Regex CLine = new Regex(@"^\\c (\S+)");
        private static readonly Regex VSplit = new Regex(@"(?=\\v \S+)");
        private static readonly Regex VStart = new Regex(@"^\\v (\S+)");

        public static string Nfc(string s) { return s.Normalize(NormalizationForm.FormC); }

        /// <summary>Letters without accents, lower case: the first sort level.</summary>
        public static string Base(string s)
        {
            string d = s.ToLowerInvariant().Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder();
            foreach (char c in d) if (!TextConv.IsMark(c)) sb.Append(c);
            return sb.ToString();
        }

        public static string NoTone(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s)
                if (TextConv.Tones.IndexOf(c) < 0 && c != TextConv.Under && c != TextConv.Cgj) sb.Append(c);
            return Nfc(sb.ToString()).ToLowerInvariant();
        }

        private static int Letters(string u)
        {
            int n = 0;
            foreach (char c in u) if (TextConv.Tones.IndexOf(c) < 0 && TextConv.IsLetter(c)) n++;
            return n;
        }

        /// <summary>(syllables before the final one, final syllable, ending), as written.</summary>
        public static void SplitWord(string w, TextConv tx, out List<string> before, out string final, out string ending)
        {
            var pieces = new List<string>();
            var cur = new StringBuilder();
            int i = 0;
            while (i < w.Length)
            {
                cur.Append(w[i]);
                string u = tx.Uni(w[i]);
                i++;
                if (u.Length > 0 && TextConv.Tones.IndexOf(u[0]) >= 0)
                {
                    while (i < w.Length && tx.Uni(w[i]) == TextConv.Under.ToString())
                    {
                        cur.Append(w[i]);
                        i++;
                    }
                    pieces.Add(cur.ToString());
                    cur.Clear();
                }
            }
            string tail = cur.ToString();
            ending = "";
            if (tail.Length > 0)
            {
                if (pieces.Count > 0 && Array.IndexOf(Endings, tx.Uni(tail).ToLowerInvariant()) >= 0)
                    ending = tail;
                else
                    pieces.Add(tail);      // no tone after it (names such as Siria)
            }
            if (pieces.Count == 0)
            {
                before = new List<string>();
                final = w;
                return;
            }
            // The final syllable has 2 or more letters: one-letter pieces after it join the ending.
            for (int k = pieces.Count - 1; k >= 0; k--)
            {
                if (Letters(tx.Uni(pieces[k])) >= 2)
                {
                    before = pieces.GetRange(0, k);
                    final = pieces[k];
                    ending = string.Concat(pieces.GetRange(k + 1, pieces.Count - k - 1)) + ending;
                    return;
                }
            }
            before = new List<string>();
            final = string.Concat(pieces);       // no piece has 2 letters: whole word
        }

        /// <summary>The final syllable as written, without its tone, lower case.</summary>
        public static string ShownKey(string final, TextConv tx)
        {
            var sb = new StringBuilder();
            foreach (char c in final)
            {
                string u = tx.Uni(c);
                // Python: uni(c)[:1] in TONES, which is also true for an empty mapping.
                bool tone = u.Length == 0 || TextConv.Tones.IndexOf(u[0]) >= 0;
                if (!(tone || u == TextConv.Under.ToString() || u == TextConv.Cgj.ToString())) sb.Append(c);
            }
            string keep = sb.ToString();
            return (tx.Ansi ? keep : Nfc(keep)).ToLowerInvariant();
        }

        private sealed class Ident
        {
            public int Count;
            public string First;
            public readonly List<int> Places = new List<int>();
            public readonly List<string> FormOrder = new List<string>();
            public readonly Dictionary<string, int> Forms = new Dictionary<string, int>();
        }

        private sealed class SortKey
        {
            public string A, B, D, E;
            public List<string> C;
        }

        private static int CompareKeys(SortKey x, SortKey y)
        {
            int r = string.CompareOrdinal(x.A, y.A);
            if (r != 0) return r;
            r = string.CompareOrdinal(x.B, y.B);
            if (r != 0) return r;
            for (int i = 0; i < Math.Min(x.C.Count, y.C.Count); i++)
            {
                r = string.CompareOrdinal(x.C[i], y.C[i]);
                if (r != 0) return r;
            }
            r = x.C.Count.CompareTo(y.C.Count);
            if (r != 0) return r;
            r = string.CompareOrdinal(x.D, y.D);
            if (r != 0) return r;
            return string.CompareOrdinal(x.E, y.E);
        }

        /// <summary>The project's book files, as Python's glob('*.SFM') gives them.</summary>
        public static List<string> BookFiles(string folder)
        {
            var files = Directory.GetFiles(folder)
                .Where(f => f.EndsWith(".SFM", StringComparison.OrdinalIgnoreCase))
                .ToList();
            files.Sort(string.CompareOrdinal);
            return files;
        }

        /// <summary>The identity of a word as written: how Read groups its forms.</summary>
        public static string IdOf(string w, TextConv tx)
        {
            if (!tx.Ansi) w = Nfc(w);
            return Nfc(tx.Uni(w)).ToLowerInvariant();
        }

        private static readonly Regex Spaces = new Regex(@"\s+");

        public static List<WordRow> Read(string folder, TextConv tx, Action<string> progress)
        {
            List<Verse> verses;
            return Read(folder, tx, progress, out verses);
        }

        public static List<WordRow> Read(string folder, TextConv tx, Action<string> progress, out List<Verse> verses)
        {
            verses = new List<Verse>();
            var idents = new Dictionary<string, Ident>();
            foreach (string path in BookFiles(folder))
            {
                string name = Path.GetFileName(path);
                if (progress != null) progress(name);
                string text = tx.Decode(File.ReadAllBytes(path));
                string book = name.Length >= 5 ? name.Substring(2, 3) : name.Substring(Math.Min(2, name.Length));
                string chap = "0", verse = "0";
                foreach (string raw in text.Split('\n'))
                {
                    string line = raw.Trim();
                    Match m = IdLine.Match(line);
                    if (m.Success) { book = m.Groups[1].Value; continue; }
                    m = CLine.Match(line);
                    if (m.Success) { chap = m.Groups[1].Value; verse = "0"; continue; }
                    if (SkipLine.IsMatch(line)) continue;
                    foreach (string p in VSplit.Split(line))
                    {
                        string part = p;
                        m = VStart.Match(part);
                        if (m.Success)
                        {
                            verse = m.Groups[1].Value;
                            part = part.Substring(m.Length);
                        }
                        foreach (Regex rx in Remove) part = rx.Replace(part, " ");
                        part = Marker.Replace(part, " ");
                        string clean = Spaces.Replace(part, " ").Trim();
                        if (clean.Length > 0)
                        {
                            string vref = book + " " + chap + ":" + verse;
                            if (verses.Count == 0 || verses[verses.Count - 1].Ref != vref)
                                verses.Add(new Verse { Ref = vref, Text = clean });
                            else
                                verses[verses.Count - 1].Text += " " + clean;
                        }
                        int vi = verses.Count - 1;
                        foreach (Match wm in tx.WordRe.Matches(part))
                        {
                            string w = wm.Value;
                            if (!tx.Ansi) w = Nfc(w);
                            string id = Nfc(tx.Uni(w)).ToLowerInvariant();
                            Ident it;
                            if (!idents.TryGetValue(id, out it))
                            {
                                it = new Ident { First = book + " " + chap + ":" + verse };
                                idents[id] = it;
                            }
                            it.Count++;
                            if (it.Places.Count == 0 || it.Places[it.Places.Count - 1] != vi) it.Places.Add(vi);
                            int n;
                            if (!it.Forms.TryGetValue(w, out n)) it.FormOrder.Add(w);
                            it.Forms[w] = n + 1;
                        }
                    }
                }
            }
            var rows = new List<KeyValuePair<SortKey, WordRow>>();
            foreach (Ident it in idents.Values)
            {
                // Counter.most_common(1): the highest count, the first seen among ties.
                string word = it.FormOrder[0];
                foreach (string f in it.FormOrder) if (it.Forms[f] > it.Forms[word]) word = f;
                List<string> before;
                string final, ending;
                SplitWord(word, tx, out before, out final, out ending);
                string key = NoTone(tx.Uni(final));
                var c = new List<string>();
                for (int i = before.Count - 1; i >= 0; i--) c.Add(Base(NoTone(tx.Uni(before[i]))));
                var sk = new SortKey { A = Base(key), B = key, C = c, D = Base(tx.Uni(word)), E = tx.Uni(word) };
                rows.Add(new KeyValuePair<SortKey, WordRow>(sk, new WordRow
                {
                    Key = key, Shown = ShownKey(final, tx), Final = final, Ending = ending, Word = word,
                    Count = it.Count, FirstRef = it.First, Unicode = Nfc(tx.Uni(word)), Places = it.Places,
                }));
            }
            rows.Sort((x, y) => CompareKeys(x.Key, y.Key));
            return rows.Select(r => r.Value).ToList();
        }
    }
}
