// Paratext's SpellingStatus.xml, read and changed as text (as tools\update_spelling.py does),
// so every entry the program does not change stays exactly as it was.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace CtlSpellingMarker
{
    public enum Spell { Unknown, Correct, Incorrect }

    /// <summary>A word's status: state + correction (the correction counts only for Incorrect).</summary>
    public struct Status
    {
        public Spell State;
        public string Correction;

        public Status(Spell state, string correction)
        {
            State = state;
            Correction = state == Spell.Incorrect ? (correction ?? "") : "";
        }

        public bool SameAs(Status o) { return State == o.State && Correction == o.Correction; }

        public static Status Unknown { get { return new Status(Spell.Unknown, ""); } }

        public string Code
        {
            get { return State == Spell.Correct ? "R" : State == Spell.Incorrect ? "W" : ""; }
        }

        public static Spell FromCode(string code)
        {
            return code == "R" ? Spell.Correct : code == "W" ? Spell.Incorrect : Spell.Unknown;
        }
    }

    public sealed class Entry
    {
        public Match Match;
        public Status Status;
        public string SpecificCase;
    }

    public sealed class SaveResult
    {
        public int Added, Moved, Removed;
        public List<string> Conflicts = new List<string>();   // words changed in Paratext meanwhile
        public string Backup;
    }

    public sealed class SpellingFile
    {
        public const string FileName = "SpellingStatus.xml";
        private static readonly Regex EntryRe = new Regex(
            @"[ \t]*<Status\s+Word=""([^""]*)""\s+State=""([^""]*)""\s*(?:/>|>(.*?)</Status>)[ \t]*\r?\n",
            RegexOptions.Singleline);

        public readonly string Path;
        public string Text;
        public bool Bom;
        public string NewLine;
        public Dictionary<string, Entry> Entries;

        private SpellingFile(string path) { Path = path; }

        /// <summary>Reads the file; a missing file is an empty list (Paratext's own form).</summary>
        public static SpellingFile Read(string projectDir)
        {
            var f = new SpellingFile(System.IO.Path.Combine(projectDir, FileName));
            if (!File.Exists(f.Path))
            {
                f.Bom = true;
                f.NewLine = "\r\n";
                f.Text = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<SpellingStatus>\r\n</SpellingStatus>";
            }
            else
            {
                byte[] raw = File.ReadAllBytes(f.Path);
                f.Bom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
                int start = f.Bom ? 3 : 0;
                f.Text = new UTF8Encoding(false, true).GetString(raw, start, raw.Length - start);
                f.NewLine = f.Text.Contains("\r\n") ? "\r\n" : "\n";
            }
            f.Entries = ReadEntries(f.Text);
            int xmlCount = CountXmlEntries(f.Text);
            if (xmlCount != f.Entries.Count)
                throw new InvalidDataException(string.Format(
                    "{0} has {1} entries, but only {2} are in the usual form. Nothing will be changed.",
                    f.Path, xmlCount, f.Entries.Count));
            return f;
        }

        private static Dictionary<string, Entry> ReadEntries(string text)
        {
            var d = new Dictionary<string, Entry>();
            foreach (Match m in EntryRe.Matches(text))
            {
                string body = m.Groups[3].Value;
                d[Unxml(m.Groups[1].Value)] = new Entry
                {
                    Match = m,
                    Status = new Status(Status.FromCode(m.Groups[2].Value), Child(body, "Correction")),
                    SpecificCase = Child(body, "SpecificCase"),
                };
            }
            return d;
        }

        private static int CountXmlEntries(string text)
        {
            var doc = new XmlDocument();
            doc.LoadXml(text);
            return doc.SelectNodes("/SpellingStatus/Status").Count;
        }

        private static string Child(string body, string tag)
        {
            Match m = Regex.Match(body ?? "", "<" + tag + ">(.*?)</" + tag + ">", RegexOptions.Singleline);
            return m.Success ? Unxml(m.Groups[1].Value) : "";
        }

        private static string Unxml(string s) { return WebUtility.HtmlDecode(s); }

        private static string XmlAttr(string s)
        {
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        private static string XmlText(string s)
        {
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        public Status StatusOf(string lowerWord)
        {
            Entry e;
            return Entries.TryGetValue(lowerWord, out e) ? e.Status : Status.Unknown;
        }

        private string EntryText(string word, Status st, string specific)
        {
            string nl = NewLine;
            var kids = new List<string>();
            if (st.State == Spell.Incorrect && st.Correction.Length > 0)
                kids.Add("    <Correction>" + XmlText(st.Correction) + "</Correction>");
            if (!string.IsNullOrEmpty(specific))
                kids.Add("    <SpecificCase>" + XmlText(specific) + "</SpecificCase>");
            string head = "  <Status Word=\"" + XmlAttr(word) + "\" State=\"" + st.Code + "\"";
            if (kids.Count == 0) return head + " />" + nl;
            return head + ">" + nl + string.Join(nl, kids) + nl + "  </Status>" + nl;
        }

        /// <summary>
        /// Writes the changes. changes: lower-case word -> (status when the program read it, new status).
        /// A word whose entry Paratext changed meanwhile is skipped (SaveResult.Conflicts).
        /// Unknown removes the entry; Correct/Incorrect remove the old entry and add one at the bottom.
        /// The old file is first copied to SpellingStatus.bak (replacing an older one).
        /// </summary>
        public SaveResult Save(IList<KeyValuePair<string, KeyValuePair<Status, Status>>> changes)
        {
            var res = new SaveResult();
            var write = new List<KeyValuePair<string, Status>>();
            foreach (var ch in changes)
            {
                string word = ch.Key;
                Status was = ch.Value.Key, now = ch.Value.Value;
                Status cur = StatusOf(word);
                if (cur.SameAs(now)) continue;              // already so in the file
                if (!cur.SameAs(was)) { res.Conflicts.Add(word); continue; }
                write.Add(new KeyValuePair<string, Status>(word, now));
            }
            if (write.Count == 0) return res;

            string text = Text;
            var drop = write.Where(w => Entries.ContainsKey(w.Key)).Select(w => Entries[w.Key].Match)
                            .OrderByDescending(m => m.Index).ToList();
            foreach (Match m in drop) text = text.Remove(m.Index, m.Length);
            Match empty = Regex.Match(text, @"<SpellingStatus\s*/>");
            if (empty.Success)
                text = text.Remove(empty.Index, empty.Length)
                           .Insert(empty.Index, "<SpellingStatus>" + NewLine + "</SpellingStatus>");
            int end = text.LastIndexOf("</SpellingStatus>", StringComparison.Ordinal);
            if (end < 0) throw new InvalidDataException("No </SpellingStatus> in " + Path + ". Nothing was changed.");
            int lineStart = end == 0 ? 0 : text.LastIndexOf('\n', end - 1) + 1;
            bool ownLine = text.Substring(lineStart, end - lineStart).Trim().Length == 0;
            var add = new StringBuilder();
            foreach (var w in write)
            {
                Entry old;
                Entries.TryGetValue(w.Key, out old);
                if (w.Value.State == Spell.Unknown) { res.Removed++; continue; }
                add.Append(EntryText(w.Key, w.Value, old != null ? old.SpecificCase : ""));
                if (old != null) res.Moved++; else res.Added++;
            }
            if (!ownLine)
            {
                // </SpellingStatus> shares its line with other text: put the entries on lines
                // of their own just before it.
                lineStart = end;
                add.Insert(0, NewLine);
            }
            text = text.Substring(0, lineStart) + add + text.Substring(lineStart);

            // Check the result before writing.
            var after = ReadEntries(text);
            int expected = Entries.Count + res.Added - res.Removed;
            if (CountXmlEntries(text) != after.Count || after.Count != expected)
                throw new InvalidDataException(string.Format(
                    "Check failed ({0} entries, expected {1}). Nothing was changed.", after.Count, expected));
            foreach (var w in write)
            {
                Entry e;
                bool ok = w.Value.State == Spell.Unknown ? !after.ContainsKey(w.Key)
                        : after.TryGetValue(w.Key, out e) && e.Status.SameAs(w.Value);
                if (!ok) throw new InvalidDataException("Check failed for \"" + w.Key + "\". Nothing was changed.");
            }

            if (File.Exists(Path))
            {
                res.Backup = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path), "SpellingStatus.bak");
                File.Copy(Path, res.Backup, true);
            }
            byte[] data = new UTF8Encoding(false).GetBytes(text);
            using (var fs = new FileStream(Path, FileMode.Create, FileAccess.Write))
            {
                if (Bom) fs.Write(new byte[] { 0xEF, 0xBB, 0xBF }, 0, 3);
                fs.Write(data, 0, data.Length);
            }
            Text = text;
            Entries = after;
            return res;
        }
    }
}
