using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace CtlSpellingMarker
{
    internal static class Program
    {
        /// <summary>
        /// CTLSpellingMarker.exe [PROJECT_DIR]                 the window
        /// CTLSpellingMarker.exe --dump OUT.tsv [PROJECT_DIR]  the word list, for tests
        /// CTLSpellingMarker.exe --mark PROJECT_DIR word=R|W[:correction]|U ...   saves, for tests
        /// Test switches (environment): CTLSM_NOPTCHECK=1, CTLSM_SETTINGS=file.
        /// </summary>
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length >= 2 && (args[0] == "--dump" || args[0] == "--mark"))
            {
                // Test modes: UTF-8 output whatever the console's code page.
                var w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
                Console.SetOut(w);
                Console.SetError(w);
            }
            try
            {
                if (args.Length >= 2 && args[0] == "--dump") return Dump(args[1], args.Length > 2 ? args[2] : null);
                if (args.Length >= 2 && args[0] == "--mark") return MarkMode(args);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("ERROR " + ex.Message);
                return 1;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            AppSettings settings = AppSettings.Load();
            string dir = args.Length > 0 ? args[0] : Project.FindDir(settings);
            while (true)
            {
                if (dir == null)
                {
                    dir = AskForFolder();
                    if (dir == null) return 0;
                }
                try
                {
                    Project p = Project.Open(dir);
                    settings.ProjectDir = dir;
                    settings.Save();
                    Application.Run(new MainForm(p, settings));
                    return 0;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, "CTL Spelling Marker", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    dir = null;
                }
            }
        }

        private static string AskForFolder()
        {
            MessageBox.Show("The CTL project was not found.\n\nPlease choose the CTL project folder "
                            + "(the folder inside \"My Paratext 9 Projects\" that holds Settings.xml).",
                            "CTL Spelling Marker", MessageBoxButtons.OK, MessageBoxIcon.Information);
            using (var d = new FolderBrowserDialog { Description = "Choose the CTL project folder", ShowNewFolderButton = false })
            {
                string root = Project.ProjectsDirectory();
                if (root != null) d.SelectedPath = root;
                return d.ShowDialog() == DialogResult.OK ? d.SelectedPath : null;
            }
        }

        private static string FindForTests(string dir)
        {
            return dir ?? Project.FindDir(AppSettings.Load());
        }

        private static int Dump(string outFile, string dir)
        {
            Project p = Project.Open(FindForTests(dir));
            List<WordRow> rows = WordList.Read(p.Dir, new TextConv(p.MapFile), null);
            SpellingFile sf = SpellingFile.Read(p.Dir);
            var sb = new StringBuilder();
            foreach (WordRow r in rows)
            {
                Status st = sf.StatusOf(r.Lower);
                sb.Append(string.Join("\t", r.Key, r.Shown, r.Final, r.Ending, r.Word, r.Count.ToString(),
                                      r.FirstRef, r.Unicode, st.Code, st.Correction)).Append('\n');
            }
            File.WriteAllText(outFile, sb.ToString(), new UTF8Encoding(false));
            Console.WriteLine("rows " + rows.Count);
            return 0;
        }

        private static int MarkMode(string[] args)
        {
            Project p = Project.Open(args[1]);
            if (Project.ParatextRunning())
            {
                Console.WriteLine("REFUSED Paratext is running");
                return 2;
            }
            SpellingFile sf = SpellingFile.Read(p.Dir);
            var changes = new List<KeyValuePair<string, KeyValuePair<Status, Status>>>();
            for (int i = 2; i < args.Length; i++)
            {
                // word=R, word=W, word=W:correction, word=U; word@WAS=... sets the "was" state (conflict tests)
                int eq = args[i].IndexOf('=');
                string word = args[i].Substring(0, eq).ToLowerInvariant();
                string val = args[i].Substring(eq + 1);
                Status was;
                int at = word.IndexOf('@');
                if (at >= 0)
                {
                    was = new Status(Status.FromCode(word.Substring(at + 1).ToUpperInvariant()), "");
                    word = word.Substring(0, at);
                }
                else was = sf.StatusOf(word);
                string code = val.Split(':')[0].ToUpperInvariant();
                string corr = val.Contains(":") ? val.Substring(val.IndexOf(':') + 1) : "";
                var now = new Status(code == "U" ? Spell.Unknown : Status.FromCode(code), corr);
                changes.Add(new KeyValuePair<string, KeyValuePair<Status, Status>>(word,
                    new KeyValuePair<Status, Status>(was, now)));
            }
            SaveResult res = sf.Save(changes);
            Console.WriteLine("added {0} moved {1} removed {2} conflicts {3} backup {4}",
                              res.Added, res.Moved, res.Removed, string.Join(",", res.Conflicts), res.Backup ?? "-");
            return 0;
        }
    }
}
