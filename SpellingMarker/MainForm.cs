using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CtlSpellingMarker
{
    /// <summary>One final syllable and its words.</summary>
    public sealed class Group
    {
        public string Key;
        public string Shown;
        public List<WordRow> Words = new List<WordRow>();
    }

    public sealed class MainForm : Form
    {
        private static readonly Color Green = Color.FromArgb(0x1E, 0x8C, 0x1E);
        private static readonly Color Red = Color.FromArgb(0xC0, 0x00, 0x00);
        private static readonly Color Blue = Color.FromArgb(0x1F, 0x5F, 0xBF);
        private static readonly Color ChangedBack = Color.FromArgb(0xFF, 0xF4, 0xC0);
        private const string SymbolFont = "Segoe UI Symbol";

        private readonly Project project;
        private readonly AppSettings settings;
        private List<WordRow> rows;
        private List<Group> groups;
        private SpellingFile spelling;
        private readonly Pending pending;
        private Group shownGroup;

        private Label lblTitle, lblPath, lblParatext, lblGroup, lblStatus;
        private Button btnSave, btnSmaller, btnBigger, btnCorrect, btnIncorrect, btnUnknown, btnAll, btnCorrection;
        private TextBox txtFind;
        private CheckBox chkUnknownOnly;
        private ComboBox cboShow;
        private string emptyNote;
        private string goToNote;    // shown in the status line after a verse is sent to Paratext   // shown in the status line when the filter leaves no words
        private static readonly string[] FilterKeys = { "all", "unknown", "correct", "incorrect" };
        private ListView lvGroups, lvWords;
        private SplitContainer split, wordSplit;
        private ListBox lbConc;
        private Label lblConc, lblConcWord;
        private Timer concTimer;
        private TextConv tx;
        private List<Verse> verses;
        private WordRow concRow;
        private string concId;
        private Font uiListFont;
        private Timer paratextTimer;
        private Font listFont, listBold, symbolFont, symbolBold;

        public MainForm(Project project, AppSettings settings)
        {
            this.project = project;
            this.settings = settings;
            pending = new Pending(project.Dir);
            Text = "CTL Spelling Marker - " + project.Name;
            Font = new Font("Segoe UI", 11f);
            WindowState = FormWindowState.Maximized;
            MinimumSize = new Size(900, 600);
            KeyPreview = true;
            BuildControls();
            if (settings.ListSize < 10) settings.ListSize = project.FontSize;
            ApplyFonts();
        }

        // ---------------------------------------------------------------- layout

        private void BuildControls()
        {
            var main = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(8) };
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            main.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(main);

            // Top: title, path, text size, Save.
            var top = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, RowCount = 2 };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            lblTitle = new Label { AutoSize = true, Font = new Font("Segoe UI", 16f, FontStyle.Bold),
                                   Text = "Words of " + project.Name + " by final syllable" };
            lblPath = new Label { AutoSize = true, ForeColor = Color.DimGray, Text = project.Dir };
            var sizeLabel = new Label { AutoSize = true, Text = "Text size:", Anchor = AnchorStyles.Right,
                                        Margin = new Padding(20, 12, 4, 0) };
            btnSmaller = SmallButton("A \u2212", "Smaller text");
            btnBigger = SmallButton("A +", "Larger text");
            var sizes = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            sizes.Controls.Add(sizeLabel);
            sizes.Controls.Add(btnSmaller);
            sizes.Controls.Add(btnBigger);
            btnSave = new Button
            {
                Text = "Save to Paratext", AutoSize = true, Font = new Font("Segoe UI", 15f, FontStyle.Bold),
                Padding = new Padding(16, 6, 16, 6), Margin = new Padding(24, 4, 0, 4),
                BackColor = Color.FromArgb(0x2B, 0x2B, 0x2B), ForeColor = Color.White, FlatStyle = FlatStyle.Flat,
                Name = "SaveToParatext",
            };
            btnSave.Click += delegate { DoSave(); };
            top.Controls.Add(lblTitle, 0, 0);
            top.Controls.Add(lblPath, 0, 1);
            top.Controls.Add(sizes, 1, 0);
            top.SetRowSpan(sizes, 2);
            top.Controls.Add(btnSave, 3, 0);
            top.SetRowSpan(btnSave, 2);
            main.Controls.Add(top, 0, 0);

            lblParatext = new Label
            {
                AutoSize = true, Visible = false, Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                BackColor = Color.FromArgb(0xFF, 0xE0, 0xB0), Padding = new Padding(8, 4, 8, 4),
                Margin = new Padding(0, 4, 0, 4),
                Text = "Paratext is open. You can mark words now, but close Paratext before you click \"Save to Paratext\".",
            };
            main.Controls.Add(lblParatext, 0, 1);

            split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, SplitterWidth = 8 };
            main.Controls.Add(split, 0, 2);

            // Left: final syllables.
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4 };
            left.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var lblLeft = new Label { AutoSize = true, Text = "1. Choose a final syllable",
                                      Font = new Font("Segoe UI", 13f, FontStyle.Bold), Margin = new Padding(3, 3, 3, 6) };
            left.Controls.Add(lblLeft, 0, 0);
            left.SetColumnSpan(lblLeft, 2);
            left.Controls.Add(new Label { AutoSize = true, Text = "Find:", Anchor = AnchorStyles.Left }, 0, 1);
            txtFind = new TextBox { Dock = DockStyle.Fill, Name = "Find" };
            txtFind.TextChanged += delegate { FillGroups(); };
            left.Controls.Add(txtFind, 1, 1);
            chkUnknownOnly = new CheckBox { AutoSize = true, Text = "Only syllables that still have unknown words",
                                            Name = "UnknownOnly" };
            chkUnknownOnly.CheckedChanged += delegate { FillGroups(); };
            left.Controls.Add(chkUnknownOnly, 0, 2);
            left.SetColumnSpan(chkUnknownOnly, 2);
            lvGroups = new ListView
            {
                Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false,
                HideSelection = false, GridLines = true, Name = "Syllables",
            };
            lvGroups.Columns.Add("Syllable");
            lvGroups.Columns.Add("Words", -2, HorizontalAlignment.Right);
            lvGroups.Columns.Add("Unknown", -2, HorizontalAlignment.Right);
            lvGroups.SelectedIndexChanged += delegate { ShowSelectedGroup(); };
            left.Controls.Add(lvGroups, 0, 3);
            left.SetColumnSpan(lvGroups, 2);
            split.Panel1.Controls.Add(left);

            // Right: the group's words and the buttons.
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            // The words, buttons and hint on top; the concordance of the clicked word below.
            wordSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal,
                                             SplitterWidth = 8, FixedPanel = FixedPanel.Panel2, Name = "WordSplit" };
            var wordsTop = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            wordsTop.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            wordsTop.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            wordsTop.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            lblGroup = new Label { AutoSize = true, Font = new Font("Segoe UI", 13f, FontStyle.Bold),
                                   Margin = new Padding(3, 3, 3, 6), Text = "2. Select words" };
            var showLabel = new Label { AutoSize = true, Text = "Show:", Font = new Font("Segoe UI", 12f),
                                        Margin = new Padding(24, 6, 3, 0) };
            cboShow = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Name = "ShowFilter",
                                     Font = new Font("Segoe UI", 12f), Width = 170, Margin = new Padding(3, 0, 3, 6) };
            cboShow.Items.AddRange(new object[] { "All words", "Unknown", "Correct", "Incorrect" });
            int fi = Array.IndexOf(FilterKeys, settings.WordFilter);
            cboShow.SelectedIndex = fi < 0 ? 0 : fi;
            cboShow.SelectedIndexChanged += delegate
            {
                settings.WordFilter = FilterKeys[Math.Max(0, cboShow.SelectedIndex)];
                settings.Save();
                ShowSelectedGroup();
            };
            var groupRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Fill,
                                                 Margin = new Padding(0) };
            groupRow.Controls.AddRange(new Control[] { lblGroup, showLabel, cboShow });
            right.Controls.Add(groupRow, 0, 0);
            lvWords = new ListView
            {
                Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = true,
                HideSelection = false, GridLines = true, Name = "Words",
            };
            lvWords.Columns.Add("Status");
            lvWords.Columns.Add("Word");
            lvWords.Columns.Add("After the syllable");
            lvWords.Columns.Add("Times", -2, HorizontalAlignment.Right);
            lvWords.Columns.Add("First place");
            lvWords.Columns.Add("Correction");
            lvWords.SelectedIndexChanged += delegate { UpdateButtons(); concTimer.Stop(); concTimer.Start(); };
            lvWords.Resize += delegate { if (symbolBold != null && lvWords.Columns.Count == 6) SizeColumns(); };
            lvWords.KeyDown += WordsKeyDown;
            var menu = new ContextMenuStrip();
            menu.Items.Add("Correct", null, delegate { Mark(Spell.Correct); });
            menu.Items.Add("Incorrect", null, delegate { Mark(Spell.Incorrect); });
            menu.Items.Add("Unknown", null, delegate { Mark(Spell.Unknown); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Type correction...", null, delegate { TypeCorrection(); });
            lvWords.ContextMenuStrip = menu;
            wordsTop.Controls.Add(lvWords, 0, 0);

            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true,
                                                Margin = new Padding(0, 8, 0, 0) };
            btnCorrect = BigButton("\u2713  Correct", Green, "MarkCorrect");
            btnIncorrect = BigButton("\u2717  Incorrect", Red, "MarkIncorrect");
            btnUnknown = BigButton("?  Unknown", Blue, "MarkUnknown");
            btnCorrect.Click += delegate { Mark(Spell.Correct); };
            btnIncorrect.Click += delegate { Mark(Spell.Incorrect); };
            btnUnknown.Click += delegate { Mark(Spell.Unknown); };
            btnAll = new Button { Text = "Select all in this group", AutoSize = true, Name = "SelectAll",
                                  Font = new Font("Segoe UI", 12f), Padding = new Padding(8, 6, 8, 6),
                                  Margin = new Padding(24, 6, 6, 6) };
            btnAll.Click += delegate { SelectAllWords(); };
            btnCorrection = new Button { Text = "Type correction...", AutoSize = true, Name = "TypeCorrection",
                                         Font = new Font("Segoe UI", 12f), Padding = new Padding(8, 6, 8, 6),
                                         Margin = new Padding(6) };
            btnCorrection.Click += delegate { TypeCorrection(); };
            buttons.Controls.AddRange(new Control[] { btnCorrect, btnIncorrect, btnUnknown, btnAll, btnCorrection });
            wordsTop.Controls.Add(buttons, 0, 1);
            wordsTop.Controls.Add(new Label
            {
                AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 4, 3, 0),
                Text = "3. Click Correct, Incorrect or Unknown. Hold Ctrl and click to select several words. "
                     + "Changed words are shown in bold on a yellow background until you save.",
            }, 0, 2);
            wordSplit.Panel1.Controls.Add(wordsTop);

            var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
            bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            bottom.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            lblConc = new Label { AutoSize = true, Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                                  Margin = new Padding(3, 6, 3, 4), Name = "ConcordanceTitle",
                                  Text = "Click a word above to see the verses where it is used." };
            lblConcWord = new Label { AutoSize = true, Margin = new Padding(3, 2, 3, 4), Name = "ConcordanceWord" };
            var concRowPanel = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Fill,
                                                     Margin = new Padding(0) };
            concRowPanel.Controls.AddRange(new Control[] { lblConc, lblConcWord });
            bottom.Controls.Add(concRowPanel, 0, 0);
            lbConc = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, Name = "Concordance",
                                   IntegralHeight = false, HorizontalScrollbar = false };
            lbConc.DrawItem += DrawConcLine;
            lbConc.MouseDoubleClick += (o, e) =>
            {
                // Only when the double-click is on a line, not on the empty space below the last one.
                int i = lbConc.IndexFromPoint(e.Location);
                if (i >= 0 && i == lbConc.SelectedIndex) GoToVerse(((ConcLine)lbConc.Items[i]).Verse);
            };
            lbConc.KeyDown += (o, e) =>
            {
                if (e.KeyCode != Keys.Enter || lbConc.SelectedIndex < 0) return;
                e.Handled = e.SuppressKeyPress = true;
                GoToVerse(((ConcLine)lbConc.Items[lbConc.SelectedIndex]).Verse);
            };
            lbConc.Resize += delegate { lbConc.Invalidate(); };
            bottom.Controls.Add(lbConc, 0, 1);
            wordSplit.Panel2.Controls.Add(bottom);
            right.Controls.Add(wordSplit, 0, 1);
            split.Panel2.Controls.Add(right);
            concTimer = new Timer { Interval = 150 };
            concTimer.Tick += delegate { concTimer.Stop(); ShowConcordance(); };

            lblStatus = new Label { AutoSize = true, Font = new Font("Segoe UI", 12f), Margin = new Padding(3, 8, 3, 0),
                                    Name = "Status" };
            main.Controls.Add(lblStatus, 0, 3);

            paratextTimer = new Timer { Interval = 3000 };
            paratextTimer.Tick += delegate { UpdateParatextBanner(); };
        }

        private Button SmallButton(string text, string tip)
        {
            var b = new Button { Text = text, AutoSize = true, Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                                 Margin = new Padding(4, 4, 0, 4), Name = tip.Replace(" ", "") };
            new ToolTip().SetToolTip(b, tip);
            b.Click += delegate
            {
                float step = b == btnBigger ? 2 : -2;
                settings.ListSize = Math.Max(10, Math.Min(40, settings.ListSize + step));
                settings.Save();
                ApplyFonts();
            };
            return b;
        }

        private static Button BigButton(string text, Color color, string name)
        {
            return new Button
            {
                Text = text, Name = name, BackColor = color, ForeColor = Color.White, FlatStyle = FlatStyle.Flat,
                Font = new Font(SymbolFont, 16f, FontStyle.Bold), AutoSize = true,
                Padding = new Padding(14, 8, 14, 8), Margin = new Padding(0, 6, 12, 6),
            };
        }

        private void ApplyFonts()
        {
            float size = settings.ListSize;
            listFont = new Font(project.FontName, size);
            listBold = new Font(project.FontName, size, FontStyle.Bold);
            symbolFont = new Font(SymbolFont, size * 0.8f);
            symbolBold = new Font(SymbolFont, size * 0.8f, FontStyle.Bold);
            lvGroups.Font = listFont;
            lvWords.Font = listFont;
            lblConcWord.Font = listBold;
            uiListFont = new Font("Segoe UI", Math.Max(10f, size * 0.75f));
            lbConc.Font = listFont;
            lbConc.ItemHeight = Math.Max(listBold.Height, uiListFont.Height) + 6;
            lbConc.Invalidate();
            txtFind.Font = new Font(project.FontName, Math.Max(12, size * 0.8f));
            if (groups != null)
            {
                FillGroups();
                ShowSelectedGroup();
            }
        }

        private void SizeColumns()
        {
            // Each column as wide as its header and its widest text (in bold, as changed words are
            // shown), measured in the list's own font; Correction takes what is left.
            if (groups != null)
            {
                Fit(lvGroups, 0, groups.Select(g => g.Shown));
                Fit(lvGroups, 1, new[] { "99999" });
                Fit(lvGroups, 2, new[] { "99999" });
            }
            IEnumerable<WordRow> shown = shownGroup != null ? shownGroup.Words : new List<WordRow>();
            Fit(lvWords, 0, new[] { StatusText(Spell.Correct), StatusText(Spell.Incorrect), StatusText(Spell.Unknown) }, symbolBold);
            Fit(lvWords, 1, shown.Select(w => w.Word));
            Fit(lvWords, 2, shown.Select(w => w.Ending));
            Fit(lvWords, 3, new[] { "9999" });
            Fit(lvWords, 4, shown.Select(w => w.FirstRef));
            int used = 0;
            for (int i = 0; i < 5; i++) used += lvWords.Columns[i].Width;
            int rest = lvWords.ClientSize.Width - used - 4;
            Fit(lvWords, 5, shown.Select(w => Current(w.Lower).Correction));
            if (rest > lvWords.Columns[5].Width) lvWords.Columns[5].Width = rest;
        }

        private static void Fit(ListView lv, int col, IEnumerable<string> texts)
        {
            using (var bold = new Font(lv.Font, FontStyle.Bold)) Fit(lv, col, texts, bold);
        }

        private static void Fit(ListView lv, int col, IEnumerable<string> texts, Font bold)
        {
            {
                var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
                int w = TextRenderer.MeasureText(lv.Columns[col].Text, lv.Font, Size.Empty, flags).Width;
                foreach (string t in texts.Distinct())
                    if (!string.IsNullOrEmpty(t))
                        w = Math.Max(w, TextRenderer.MeasureText(t, bold, Size.Empty, flags).Width);
                lv.Columns[col].Width = w + (int)(lv.Font.Size * 1.6f);
            }
        }

        // ---------------------------------------------------------------- loading

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            LoadAll();
            UpdateParatextBanner();
            paratextTimer.Start();
            if (pending.Count > 0)
                MessageBox.Show(this, string.Format(
                    "You have {0} mark(s) from last time that are not yet saved to Paratext.\n\n"
                    + "They are shown in bold on a yellow background. Click \"Save to Paratext\" when you are ready.",
                    pending.Count), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void LoadAll()
        {
            UseWaitCursor = true;
            try
            {
                tx = new TextConv(project.MapFile);
                rows = WordList.Read(project.Dir, tx, name =>
                {
                    lblStatus.Text = "Reading " + name + "...";
                    lblStatus.Refresh();
                }, out verses);
                groups = new List<Group>();
                var byKey = new Dictionary<string, Group>();
                foreach (WordRow r in rows)
                {
                    Group g;
                    if (!byKey.TryGetValue(r.Key, out g))
                    {
                        g = new Group { Key = r.Key };
                        byKey[r.Key] = g;
                        groups.Add(g);
                    }
                    g.Words.Add(r);
                }
                foreach (Group g in groups)
                {
                    // The spelling of the syllable most words of the group use.
                    g.Shown = g.Words.GroupBy(w => w.Shown).OrderByDescending(x => x.Sum(w => w.Count))
                                     .First().Key;
                }
                spelling = SpellingFile.Read(project.Dir);
                pending.Load();
            }
            catch (Exception ex)
            {
                UseWaitCursor = false;
                MessageBox.Show(this, "The project could not be read:\n\n" + ex.Message, Text,
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
                Close();
                return;
            }
            UseWaitCursor = false;
            FillGroups();
            int need = lvGroups.Columns[0].Width + lvGroups.Columns[1].Width + lvGroups.Columns[2].Width
                     + SystemInformation.VerticalScrollBarWidth + 30;
            int at = settings.SplitterAt > 0 ? settings.SplitterAt : need;
            if (at > 100 && at < split.Width - 300) split.SplitterDistance = at;
            int conc = settings.ConcordanceAt > 0 ? settings.ConcordanceAt : wordSplit.Height / 3;
            int dist = wordSplit.Height - wordSplit.SplitterWidth - conc;
            if (conc >= 80 && dist >= 150) wordSplit.SplitterDistance = dist;
            if (lvGroups.Items.Count > 0) lvGroups.Items[0].Selected = true;
            UpdateStatus();
        }

        // ---------------------------------------------------------------- statuses

        private Status Current(string lower)
        {
            KeyValuePair<Status, Status> m;
            return pending.Marks.TryGetValue(lower, out m) ? m.Value : spelling.StatusOf(lower);
        }

        private bool Changed(string lower) { return pending.Marks.ContainsKey(lower); }

        private int UnknownCount(Group g)
        {
            return g.Words.Count(w => Current(w.Lower).State == Spell.Unknown);
        }

        private static string StatusText(Spell s)
        {
            return s == Spell.Correct ? "\u2713 Correct" : s == Spell.Incorrect ? "\u2717 Incorrect" : "? Unknown";
        }

        private static Color StatusColor(Spell s)
        {
            return s == Spell.Correct ? Green : s == Spell.Incorrect ? Red : Blue;
        }

        // ---------------------------------------------------------------- lists

        private void FillGroups()
        {
            if (groups == null) return;
            string find = txtFind.Text.Trim().ToLowerInvariant();
            Group keep = shownGroup;
            lvGroups.BeginUpdate();
            lvGroups.Items.Clear();
            ListViewItem select = null;
            foreach (Group g in groups)
            {
                int unknown = UnknownCount(g);
                if (chkUnknownOnly.Checked && unknown == 0) continue;
                if (find.Length > 0 && g.Shown.IndexOf(find, StringComparison.Ordinal) < 0
                    && !g.Words.Any(w => w.Lower.StartsWith(find, StringComparison.Ordinal)))
                    continue;
                var it = new ListViewItem(new[] { g.Shown, g.Words.Count.ToString(), unknown.ToString() }) { Tag = g };
                lvGroups.Items.Add(it);
                if (keep != null && g.Key == keep.Key) select = it;
            }
            SizeColumns();
            lvGroups.EndUpdate();
            if (select != null)
            {
                select.Selected = true;
                select.EnsureVisible();
            }
            else if (lvGroups.Items.Count > 0 && find.Length > 0)
                lvGroups.Items[0].Selected = true;
        }

        private void ShowSelectedGroup()
        {
            if (lvGroups.SelectedItems.Count == 0) return;
            shownGroup = (Group)lvGroups.SelectedItems[0].Tag;
            int filter = cboShow.SelectedIndex;   // 0 all, 1 unknown, 2 correct, 3 incorrect
            Spell want = filter == 2 ? Spell.Correct : filter == 3 ? Spell.Incorrect : Spell.Unknown;
            List<WordRow> words = filter <= 0 ? shownGroup.Words
                                              : shownGroup.Words.Where(w => Current(w.Lower).State == want).ToList();
            int all = shownGroup.Words.Count;
            lblGroup.Text = filter <= 0
                ? string.Format("2. Select words ending in  -{0}  ({1} word{2})", shownGroup.Shown, all, all == 1 ? "" : "s")
                : string.Format("2. Select words ending in  -{0}  ({1} of {2} word{3} shown)",
                                shownGroup.Shown, words.Count, all, all == 1 ? "" : "s");
            emptyNote = words.Count == 0 && filter > 0
                ? string.Format("No {0} words in this group. Choose \"All words\" in the Show box to see them all.",
                                cboShow.Text.ToLowerInvariant())
                : null;
            lvWords.BeginUpdate();
            lvWords.Items.Clear();
            foreach (WordRow w in words)
            {
                var it = new ListViewItem(new[] { "", w.Word, w.Ending, w.Count.ToString(), w.FirstRef, "" })
                {
                    Tag = w, UseItemStyleForSubItems = false,
                };
                lvWords.Items.Add(it);
                PaintItem(it);
            }
            SizeColumns();
            lvWords.EndUpdate();
            UpdateButtons();
            UpdateStatus();
            concTimer.Stop();
            ShowConcordance();
        }

        // ---------------------------------------------------------------- concordance

        /// <summary>One line of the concordance; its text (reference, tab, verse) is what other
        /// programs read with LB_GETTEXT.</summary>
        private sealed class ConcLine
        {
            public Verse Verse;
            public override string ToString() { return Verse.Ref + "\t" + Verse.Text; }
        }

        /// <summary>The verses of the word clicked last (the focused one when several are selected).</summary>
        private void ShowConcordance()
        {
            WordRow w = null;
            if (lvWords.FocusedItem != null && lvWords.FocusedItem.Selected) w = (WordRow)lvWords.FocusedItem.Tag;
            else if (lvWords.SelectedItems.Count > 0) w = (WordRow)lvWords.SelectedItems[0].Tag;
            if (w == concRow && (w == null || lbConc.Items.Count > 0)) return;
            concRow = w;
            if (goToNote != null)
            {
                goToNote = null;
                if (rows != null) UpdateStatus();
            }
            lbConc.BeginUpdate();
            lbConc.Items.Clear();
            if (w == null || verses == null)
            {
                concId = null;
                lblConc.Text = "Click a word above to see the verses where it is used.";
                lblConcWord.Text = "";
            }
            else
            {
                concId = WordList.IdOf(w.Word, tx);
                var lines = new object[w.Places.Count];
                for (int i = 0; i < lines.Length; i++) lines[i] = new ConcLine { Verse = verses[w.Places[i]] };
                lbConc.Items.AddRange(lines);
                lblConc.Text = string.Format("{0} verse{1} where this word is used (double-click a verse to see it in Paratext):",
                                             lines.Length, lines.Length == 1 ? "" : "s");
                lblConcWord.Text = w.Word;
            }
            lbConc.EndUpdate();
        }

        // ---------------------------------------------------------------- go to in Paratext

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

        private static readonly Regex RefRe = new Regex(@"^([A-Z0-9]{3}) ([0-9]+):([0-9]+)");

        /// <summary>The reference Paratext is sent for a verse: a bridge's first verse; an
        /// introduction (chapter 0) as the start of chapter 1.</summary>
        public static string PlainRef(string vref)
        {
            Match m = RefRe.Match(vref);
            if (!m.Success) return null;
            int c = int.Parse(m.Groups[2].Value), v = int.Parse(m.Groups[3].Value);
            if (c == 0) { c = 1; v = 0; }
            return m.Groups[1].Value + " " + c + ":" + v;
        }

        /// <summary>Moves Paratext to the verse through SantaFe focus sharing, as the CMS reports'
        /// ptxgoto links do (CMS\ptx_goto\ParatextGoTo): the reference goes to
        /// HKCU\Software\SantaFe\Focus\ScriptureReference, then "SantaFeFocus" is broadcast.</summary>
        private void GoToVerse(Verse v)
        {
            string r = PlainRef(v.Ref);
            if (r == null) return;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\SantaFe\Focus\ScriptureReference"))
                    k.SetValue("", r);
                uint msg = RegisterWindowMessage("SantaFeFocus");
                if (msg != 0) PostMessage(new IntPtr(0xffff), msg, new IntPtr(1), IntPtr.Zero);
                goToNote = Project.ParatextRunning()
                    ? "Sent " + r + " to Paratext."
                    : "Paratext is not open. Open Paratext to see " + r + " there.";
            }
            catch (Exception ex)
            {
                goToNote = "Could not send " + r + " to Paratext: " + ex.Message;
            }
            UpdateStatus();
        }

        private const TextFormatFlags ConcFlags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine
            | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsClipping;

        /// <summary>The verse's text split into pieces: (text, is the word).</summary>
        private List<KeyValuePair<string, bool>> Pieces(string text)
        {
            var list = new List<KeyValuePair<string, bool>>();
            int at = 0;
            foreach (System.Text.RegularExpressions.Match m in tx.WordRe.Matches(text))
            {
                if (WordList.IdOf(m.Value, tx) != concId) continue;
                if (m.Index > at) list.Add(new KeyValuePair<string, bool>(text.Substring(at, m.Index - at), false));
                list.Add(new KeyValuePair<string, bool>(m.Value, true));
                at = m.Index + m.Length;
            }
            if (at < text.Length) list.Add(new KeyValuePair<string, bool>(text.Substring(at), false));
            return list;
        }

        private int TextWidth(Graphics g, string s, Font f)
        {
            if (s.Length == 0) return 0;
            return TextRenderer.MeasureText(g, s, f, new Size(int.MaxValue, int.MaxValue), ConcFlags).Width;
        }

        /// <summary>Paratext's Wordlist style: the reference, then the verse with the word's first
        /// place at the middle and every place of the word in bold.</summary>
        private void DrawConcLine(object sender, DrawItemEventArgs e)
        {
            e.DrawBackground();
            if (e.Index < 0 || e.Index >= lbConc.Items.Count) return;
            var line = (ConcLine)lbConc.Items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            Color fore = sel ? SystemColors.HighlightText : lbConc.ForeColor;
            Color wordColor = sel ? SystemColors.HighlightText : Blue;
            Rectangle r = e.Bounds;
            Graphics g = e.Graphics;
            int refWidth = TextWidth(g, "MMM 000:000", uiListFont) + 16;
            TextRenderer.DrawText(g, line.Verse.Ref, uiListFont, new Rectangle(r.X + 6, r.Y, refWidth, r.Height),
                                  sel ? fore : Color.DimGray, ConcFlags);
            int x0 = r.X + 6 + refWidth;
            int centre = x0 + (r.Right - x0) * 2 / 5;
            g.SetClip(new Rectangle(x0, r.Y, r.Right - x0, r.Height));
            try
            {
                List<KeyValuePair<string, bool>> pieces = Pieces(line.Verse.Text);
                int first = pieces.FindIndex(p => p.Value);
                if (first < 0) first = 0;
                // Left of the first place: keep only as much as fits before the middle.
                var left = new List<KeyValuePair<string, bool>>();
                int leftWidth = 0;
                for (int i = first - 1; i >= 0; i--)
                {
                    KeyValuePair<string, bool> p = pieces[i];
                    int w = TextWidth(g, p.Key, p.Value ? listBold : listFont);
                    if (leftWidth + w > centre - x0 && !p.Value)
                    {
                        // Cut from the start of this piece, a word at a time, so it fits.
                        string t = p.Key;
                        while (t.Length > 0 && leftWidth + TextWidth(g, t, listFont) > centre - x0)
                        {
                            int sp = t.IndexOf(' ', 1);
                            t = sp < 0 ? "" : t.Substring(sp);
                        }
                        if (t.Length > 0)
                        {
                            left.Insert(0, new KeyValuePair<string, bool>(t, false));
                            leftWidth += TextWidth(g, t, listFont);
                        }
                        break;
                    }
                    left.Insert(0, p);
                    leftWidth += w;
                    if (leftWidth > centre - x0) break;
                }
                int x = centre - leftWidth;
                var draw = new List<KeyValuePair<string, bool>>(left);
                for (int i = first; i < pieces.Count; i++) draw.Add(pieces[i]);
                foreach (KeyValuePair<string, bool> p in draw)
                {
                    if (x > r.Right) break;
                    Font f = p.Value ? listBold : listFont;
                    int w = TextWidth(g, p.Key, f);
                    TextRenderer.DrawText(g, p.Key, f, new Rectangle(x, r.Y, w + 2, r.Height),
                                          p.Value ? wordColor : fore, ConcFlags);
                    x += w;
                }
            }
            finally { g.ResetClip(); }
            e.DrawFocusRectangle();
        }

        private void PaintItem(ListViewItem it)
        {
            var w = (WordRow)it.Tag;
            Status st = Current(w.Lower);
            bool changed = Changed(w.Lower);
            Color back = changed ? ChangedBack : lvWords.BackColor;
            it.SubItems[0].Text = StatusText(st.State);
            it.SubItems[0].ForeColor = StatusColor(st.State);
            it.SubItems[0].Font = changed ? symbolBold : symbolFont;
            it.SubItems[1].Font = changed ? listBold : listFont;
            it.SubItems[2].Font = listFont;
            it.SubItems[5].Text = st.State == Spell.Incorrect ? st.Correction : "";
            it.SubItems[5].Font = listFont;
            foreach (ListViewItem.ListViewSubItem s in it.SubItems) s.BackColor = back;
        }

        private void UpdateButtons()
        {
            bool any = lvWords.SelectedItems.Count > 0;
            btnCorrect.Enabled = btnIncorrect.Enabled = btnUnknown.Enabled = any;
            btnCorrection.Enabled = lvWords.SelectedItems.Count == 1;
        }

        private void SelectAllWords()
        {
            lvWords.BeginUpdate();
            foreach (ListViewItem it in lvWords.Items) it.Selected = true;
            lvWords.EndUpdate();
            lvWords.Focus();
        }

        private void WordsKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.A) { SelectAllWords(); e.Handled = true; }
            else if (!e.Control && !e.Alt && e.KeyCode == Keys.C) { Mark(Spell.Correct); e.Handled = true; }
            else if (!e.Control && !e.Alt && e.KeyCode == Keys.I) { Mark(Spell.Incorrect); e.Handled = true; }
            else if (!e.Control && !e.Alt && e.KeyCode == Keys.U) { Mark(Spell.Unknown); e.Handled = true; }
        }

        // ---------------------------------------------------------------- marking

        private void Mark(Spell state)
        {
            if (lvWords.SelectedItems.Count == 0) return;
            foreach (ListViewItem it in lvWords.SelectedItems)
            {
                var w = (WordRow)it.Tag;
                Status cur = Current(w.Lower);
                string corr = cur.State == Spell.Incorrect ? cur.Correction : spelling.StatusOf(w.Lower).Correction;
                SetMark(w.Lower, new Status(state, corr));
                PaintItem(it);
            }
            AfterMarks();
        }

        private void SetMark(string lower, Status now)
        {
            KeyValuePair<Status, Status> m;
            Status was = pending.Marks.TryGetValue(lower, out m) ? m.Key : spelling.StatusOf(lower);
            if (was.SameAs(now)) pending.Remove(lower);
            else pending.Set(lower, was, now);
        }

        private void AfterMarks()
        {
            try { pending.Write(); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Your marks could not be kept on disk:\n\n" + ex.Message, Text,
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            if (lvGroups.SelectedItems.Count > 0)
                lvGroups.SelectedItems[0].SubItems[2].Text = UnknownCount(shownGroup).ToString();
            UpdateStatus();
            lvWords.Focus();
        }

        private void TypeCorrection()
        {
            if (lvWords.SelectedItems.Count != 1) return;
            ListViewItem it = lvWords.SelectedItems[0];
            var w = (WordRow)it.Tag;
            Status cur = Current(w.Lower);
            string start = cur.State == Spell.Incorrect && cur.Correction.Length > 0 ? cur.Correction : w.Word;
            string typed = CorrectionForm.Ask(this, w.Word, start, project.FontName, Math.Max(14, settings.ListSize));
            if (typed == null) return;
            SetMark(w.Lower, new Status(Spell.Incorrect, typed.Trim()));
            PaintItem(it);
            AfterMarks();
        }

        private void UpdateStatus()
        {
            int n = pending.Count;
            lblStatus.ForeColor = n > 0 ? Color.FromArgb(0xB0, 0x40, 0x00) : Color.DimGray;
            lblStatus.Text = n == 0
                ? string.Format("{0} words, {1} syllables. Nothing waiting to be saved.", rows.Count, groups.Count)
                : string.Format("{0} change{1} not saved yet. Close Paratext, then click \"Save to Paratext\".",
                                n, n == 1 ? "" : "s");
            if (emptyNote != null) lblStatus.Text = emptyNote + "   " + lblStatus.Text;
            if (goToNote != null) lblStatus.Text = goToNote + "   " + lblStatus.Text;
        }

        private void UpdateParatextBanner()
        {
            bool running = Project.ParatextRunning();
            if (lblParatext.Visible != running) lblParatext.Visible = running;
        }

        // ---------------------------------------------------------------- saving

        /// <summary>Saves the marks; false when nothing could be saved (Paratext open, error).</summary>
        private bool DoSave()
        {
            if (pending.Count == 0)
            {
                MessageBox.Show(this, "There is nothing to save. Mark some words first.", Text,
                                MessageBoxButtons.OK, MessageBoxIcon.Information);
                return true;
            }
            if (Project.ParatextRunning())
            {
                UpdateParatextBanner();
                MessageBox.Show(this, "Paratext is open.\n\nPlease close Paratext, then click \"Save to Paratext\" again.\n\n"
                                + "Your marks are kept.", Text, MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
                return false;
            }
            SaveResult res;
            try
            {
                spelling = SpellingFile.Read(project.Dir);        // what is on disk now
                res = spelling.Save(pending.InOrder());
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Nothing was saved:\n\n" + ex.Message + "\n\nYour marks are kept.", Text,
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            pending.Marks.Clear();
            pending.Order.Clear();
            try { pending.Write(); } catch (Exception) { }
            FillGroups();
            ShowSelectedGroup();
            UpdateStatus();

            string msg = string.Format("Saved to Paratext.\n\n{0} word(s) marked Correct or Incorrect, {1} set back to Unknown.",
                                       res.Added + res.Moved, res.Removed);
            if (res.Backup != null) msg += "\n\nThe old list was kept as SpellingStatus.bak.";
            if (res.Conflicts.Count > 0)
                msg += "\n\nThese words were changed in Paratext after you marked them, so they were not saved:\n    "
                     + string.Join("\n    ", res.Conflicts.Take(15)) + (res.Conflicts.Count > 15 ? "\n    ..." : "")
                     + "\nThey now show what Paratext has. Mark them again if needed.";
            msg += "\n\nYou can open Paratext now.";
            MessageBox.Show(this, msg, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return true;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // A warning only: closing never saves (the user's rule). Unsaved marks stay in pending.txt.
            if (pending.Count > 0 && (e.CloseReason == CloseReason.UserClosing || e.CloseReason == CloseReason.None))
            {
                int n = pending.Count;
                DialogResult r = MessageBox.Show(this, string.Format(
                    "Warning: {0} change{1} {2} not been saved to Paratext.\n\n"
                    + "To save, click No, then click \"Save to Paratext\".\n\n"
                    + "Do you want to close the program anyway?\n"
                    + "(Your changes will still be here the next time you open this program.)",
                    n, n == 1 ? "" : "s", n == 1 ? "has" : "have"),
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (r != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
            }
            if (groups != null)
            {
                settings.SplitterAt = split.SplitterDistance;
                settings.ConcordanceAt = wordSplit.Panel2.Height;
                settings.Save();
            }
            paratextTimer.Stop();
            base.OnFormClosing(e);
        }
    }

    /// <summary>A small window asking for the correct spelling of one word.</summary>
    public sealed class CorrectionForm : Form
    {
        private readonly TextBox box;

        private CorrectionForm(string word, string start, string fontName, float size)
        {
            Text = "Type correction";
            Font = new Font("Segoe UI", 12f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var t = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(12) };
            t.Controls.Add(new Label { AutoSize = true, Text = "How should this word be written?" });
            t.Controls.Add(new Label { AutoSize = true, Text = word, Font = new Font(fontName, size, FontStyle.Bold) });
            t.Controls.Add(new Label { AutoSize = true, Text = "Correct spelling:", Margin = new Padding(3, 12, 3, 0) });
            box = new TextBox { Text = start, Font = new Font(fontName, size), Width = 420, Name = "CorrectionBox" };
            t.Controls.Add(box);
            var b = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
            var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            var ok = new Button { Text = "OK (mark as Incorrect)", AutoSize = true, DialogResult = DialogResult.OK };
            b.Controls.Add(cancel);
            b.Controls.Add(ok);
            t.Controls.Add(b);
            Controls.Add(t);
            AcceptButton = ok;
            CancelButton = cancel;
        }

        public static string Ask(IWin32Window owner, string word, string start, string fontName, float size)
        {
            using (var f = new CorrectionForm(word, start, fontName, size))
                return f.ShowDialog(owner) == DialogResult.OK ? f.box.Text : null;
        }
    }
}
