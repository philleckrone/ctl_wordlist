using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using Microsoft.Win32;

namespace CtlSpellingMarker
{
    /// <summary>The project folder and what the program needs from its Settings.xml.</summary>
    public sealed class Project
    {
        public const string DefaultName = "CTL";

        public string Dir;
        public string Name;
        public string FontName = "Charis SIL";
        public float FontSize = 18;
        public string MapFile;        // null for a Unicode project; TextConv.BuiltIn = the built-in Chnctln table

        public static Project Open(string dir)
        {
            string settings = Path.Combine(dir, "Settings.xml");
            if (!File.Exists(settings))
                throw new FileNotFoundException("This folder is not a Paratext project (no Settings.xml):\n" + dir);
            var doc = new XmlDocument();
            doc.Load(settings);
            var p = new Project { Dir = dir, Name = Path.GetFileName(dir.TrimEnd('\\')) };
            string v = Value(doc, "Name");
            if (v.Length > 0) p.Name = v;
            v = Value(doc, "DefaultFont");
            if (v.Length > 0) p.FontName = v;
            float size;
            if (float.TryParse(Value(doc, "DefaultFontSize"), System.Globalization.NumberStyles.Float,
                               System.Globalization.CultureInfo.InvariantCulture, out size) && size >= 8)
                p.FontSize = size;
            string enc = Value(doc, "Encoding");
            if (enc.Length > 0 && enc != "65001")
            {
                string mapDir = Path.Combine(dir, "local", "encoding_converter");
                string[] maps = Directory.Exists(mapDir) ? Directory.GetFiles(mapDir, "*.map") : new string[0];
                // Paratext needs no converter for an ANSI project, and the program uses the map only to
                // know the Chnctln font's letters and tone marks: without one, the built-in table is used.
                if (maps.Length == 0) p.MapFile = TextConv.BuiltIn;
                else
                {
                    Array.Sort(maps, string.CompareOrdinal);
                    p.MapFile = maps[0];
                }
            }
            return p;
        }

        private static string Value(XmlDocument doc, string name)
        {
            XmlNode n = doc.SelectSingleNode("/ScriptureText/" + name);
            return n == null ? "" : n.InnerText.Trim();
        }

        /// <summary>The Paratext projects folder from the registry (as the Paratext plugins find it).</summary>
        public static string ProjectsDirectory()
        {
            foreach (RegistryView view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                string dir = ReadSettingsDirectory(RegistryHive.LocalMachine, view);
                if (dir != null) return dir;
            }
            return ReadSettingsDirectory(RegistryHive.CurrentUser, RegistryView.Default);
        }

        private static string ReadSettingsDirectory(RegistryHive hive, RegistryView view)
        {
            try
            {
                using (RegistryKey root = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey key = root.OpenSubKey(@"SOFTWARE\Paratext\8"))
                {
                    if (key == null) return null;
                    string dir = key.GetValue("Settings_Directory") as string;
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) return dir.TrimEnd('\\');
                }
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>Where the project is: the remembered folder, else Paratext's projects folder + CTL.</summary>
        public static string FindDir(AppSettings s)
        {
            if (!string.IsNullOrEmpty(s.ProjectDir) && File.Exists(Path.Combine(s.ProjectDir, "Settings.xml")))
                return s.ProjectDir;
            string root = ProjectsDirectory();
            if (root != null)
            {
                string dir = Path.Combine(root, DefaultName);
                if (File.Exists(Path.Combine(dir, "Settings.xml"))) return dir;
            }
            return null;
        }

        public static bool ParatextRunning()
        {
            if (Environment.GetEnvironmentVariable("CTLSM_NOPTCHECK") == "1") return false;
            Process[] ps = Process.GetProcessesByName("Paratext");
            foreach (Process p in ps) p.Dispose();
            return ps.Length > 0;
        }
    }

    /// <summary>%APPDATA%\CTLSpellingMarker\settings.txt: name=value lines.</summary>
    public sealed class AppSettings
    {
        public string ProjectDir = "";
        public float ListSize = 0;     // 0 = the project's font size
        public int SplitterAt = 0;
        public int ConcordanceAt = 0;       // height of the concordance pane (0 = a third of the window)
        public string WordFilter = "all";   // all / unknown / correct / incorrect (the Show box)

        public static string FilePath
        {
            get
            {
                string over = Environment.GetEnvironmentVariable("CTLSM_SETTINGS");
                if (!string.IsNullOrEmpty(over)) return over;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                    "CTLSpellingMarker", "settings.txt");
            }
        }

        public static AppSettings Load()
        {
            var s = new AppSettings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    float f;
                    int i;
                    if (k == "project") s.ProjectDir = v;
                    else if (k == "size" && float.TryParse(v, System.Globalization.NumberStyles.Float,
                             System.Globalization.CultureInfo.InvariantCulture, out f)) s.ListSize = f;
                    else if (k == "splitter" && int.TryParse(v, out i)) s.SplitterAt = i;
                    else if (k == "filter") s.WordFilter = v;
                    else if (k == "concordance" && int.TryParse(v, out i)) s.ConcordanceAt = i;
                }
            }
            catch (Exception) { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, new[]
                {
                    "project=" + ProjectDir,
                    "size=" + ListSize.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "splitter=" + SplitterAt,
                    "filter=" + WordFilter,
                    "concordance=" + ConcordanceAt,
                }, new UTF8Encoding(false));
            }
            catch (Exception) { }
        }
    }

    /// <summary>
    /// Marks not yet saved to Paratext, kept in &lt;project&gt;\local\SpellingMarker\pending.txt
    /// after every click: word TAB new state TAB new correction TAB state when read TAB correction when read.
    /// </summary>
    public sealed class Pending
    {
        public readonly string Path;
        // lower-case word -> (status when the program read the file, new status)
        public readonly Dictionary<string, KeyValuePair<Status, Status>> Marks =
            new Dictionary<string, KeyValuePair<Status, Status>>();
        public readonly List<string> Order = new List<string>();

        public Pending(string projectDir)
        {
            Path = System.IO.Path.Combine(projectDir, "local", "SpellingMarker", "pending.txt");
        }

        public int Count { get { return Marks.Count; } }

        public void Load()
        {
            Marks.Clear();
            Order.Clear();
            if (!File.Exists(Path)) return;
            foreach (string line in File.ReadAllLines(Path, Encoding.UTF8))
            {
                string[] f = line.Split('\t');
                if (f.Length < 5 || f[0].Length == 0) continue;
                Set(f[0], new Status(Status.FromCode(f[3]), f[4]), new Status(Status.FromCode(f[1]), f[2]));
            }
        }

        public void Set(string word, Status was, Status now)
        {
            if (!Marks.ContainsKey(word)) Order.Add(word);
            Marks[word] = new KeyValuePair<Status, Status>(was, now);
        }

        public void Remove(string word)
        {
            if (Marks.Remove(word)) Order.Remove(word);
        }

        public List<KeyValuePair<string, KeyValuePair<Status, Status>>> InOrder()
        {
            return Order.Select(w => new KeyValuePair<string, KeyValuePair<Status, Status>>(w, Marks[w])).ToList();
        }

        public void Write()
        {
            if (Marks.Count == 0)
            {
                if (File.Exists(Path)) File.Delete(Path);
                return;
            }
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
            var lines = Order.Select(w =>
            {
                var m = Marks[w];
                return string.Join("\t", w, m.Value.Code, Clean(m.Value.Correction), m.Key.Code, Clean(m.Key.Correction));
            });
            string tmp = Path + ".tmp";
            File.WriteAllLines(tmp, lines, new UTF8Encoding(false));
            if (File.Exists(Path)) File.Delete(Path);
            File.Move(tmp, Path);
        }

        private static string Clean(string s) { return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '); }
    }
}
