# -*- coding: utf-8 -*-
"""List the words of a Paratext project sorted by their final syllable.

Written for the Tlacoatzintepec Chinantec projects CTL_UTF8 (Unicode) and CTL
(ANSI, font Chnctln SILCharis), where the tone of each syllable is written
after it with one of  ¯ " ˍ ˋ ꞌ  (the " sometimes with U+0331 COMBINING MACRON
BELOW under it).

  final syllable = the letters after the next-to-last tone, up to and including
                   the last tone (a one-syllable word is its own final syllable)
  a word ending in tone + s, pa or pas, or in a one-letter syllable (hꞌ, a¯):
                   that ending is set aside, so the tone before it does not
                   start a syllable
  grouping ignores tone (guéin¯ and guéinˍ are one group)

An ANSI project is read through its TECkit map (--map): the syllables are found
on the Unicode the map gives, and the words are shown as the project writes
them, in the project's font (--font), with a Unicode column added.

Each word's Paratext spelling status comes from SpellingStatus.xml (--spelling;
in ANSI mode the project's own file by default): Status (a drop-down, green
Correct / red Incorrect / blue Unknown), Correction, Always written, and a
hidden "Listed status" column. To mark many words at once, select their
Status cells, type c, i or u and press Ctrl+Enter. Mark words in Excel, save, close Paratext and
run update_spelling.py to write the changes into SpellingStatus.xml.

Usage:
  python -X utf8 final_syllable_list.py [PROJECT_DIR] [OUT.xlsx]
  python -X utf8 final_syllable_list.py ..\\CTL ..\\CTL_ANSI_final_syllables.xlsx
         --map ..\\CTL\\local\\encoding_converter\\CHNCTLN.map --font "Chnctln SILCharis"
Nothing is written into the project.
"""
import argparse
import collections
import glob
import os
import re
import unicodedata
import zipfile
from xml.sax.saxutils import escape

HERE = os.path.dirname(os.path.abspath(__file__))
UI_FONT = 'Charis SIL'

TONES = u'\u00AF"\u02CD\u02CB\uA78C'      # ¯ " ˍ ˋ ꞌ
UNDER = u'\u0331'                          # combining macron below (under a tone)
CGJ = u'\u034F'                            # combining grapheme joiner
ENDINGS = ('s', 'pa', 'pas')

SKIP_LINE = re.compile(r'^\\(id|rem|toc\d*|h|ide|sts|restore)\b')
REMOVE = [re.compile(r'\\x .*?\\x\*', re.S),          # cross-references
          re.compile(r'\\fig .*?\\fig\*', re.S),      # figures
          re.compile(r'\\(fr|xo) [^\\]*'),            # note origin refs
          re.compile(r'\|[^\\]*(?=\\w\*)')]           # \w word|lemma attributes
MARKER = re.compile(r'\\[A-Za-z0-9+]+\*?')


class Text(object):
    """How the project's characters are read: UNI maps a character as written
    to its Unicode (identity for a Unicode project)."""

    def __init__(self, map_file=None):
        self.ansi = map_file is not None
        self.table = {}
        if self.ansi:
            for b, u in read_teckit_map(map_file).items():
                self.table[byte_char(b)] = u
        chars = (self.table.keys() if self.ansi else None)
        self.word_re = self._word_re(chars)

    def uni(self, s):
        if not self.ansi:
            return s
        return u''.join(self.table.get(c, c) for c in s)

    def decode(self, data):
        if not self.ansi:
            return data.decode('utf-8-sig')
        return u''.join(byte_char(b) for b in bytearray(data))

    def _word_re(self, chars):
        if chars is None:
            # Letters, combining marks and tone marks; a " only after something else.
            wch = u'(?:[^\\W\\d_]|[\u0300-\u036F\u00AF\u02CD\u02CB\uA78C\u200C\u200D])'
            return re.compile(wch + u'(?:' + wch + u'|")*', re.UNICODE)
        start, cont = [], []
        for c in sorted(chars):
            u = self.table[c]
            if not u or ord(c) < 0x30 and c not in u'"':
                continue
            f = u[0]
            if f == u'"':
                cont.append(c)
            elif (f.isalpha() or unicodedata.category(f).startswith('M')
                  or f in TONES or f in u'\u200C\u200D'):
                start.append(c)
        s = u'[' + u''.join(re.escape(c) for c in start) + u']'
        sc = u'[' + u''.join(re.escape(c) for c in start + cont) + u']'
        return re.compile(s + sc + u'*', re.UNICODE)


def byte_char(b):
    """The character Windows-1252 shows for byte b (Latin-1 where 1252 has none)."""
    try:
        return bytes(bytearray([b])).decode('cp1252')
    except UnicodeDecodeError:
        return bytes(bytearray([b])).decode('latin-1')


def read_teckit_map(path):
    """byte -> Unicode text, from the one-byte rules of a TECkit .map file."""
    table = {b: byte_char(b) for b in range(256)}
    rule = re.compile(r'^\s*0x([0-9A-Fa-f]{2})\s*(?:<>|>)\s*((?:U\+[0-9A-Fa-f]{4,6}\s*)+)')
    with open(path, encoding='utf-8-sig', errors='replace') as fh:
        for line in fh:
            m = rule.match(line.split(';')[0])
            if m:
                table[int(m.group(1), 16)] = u''.join(
                    chr(int(x, 16)) for x in re.findall(r'U\+([0-9A-Fa-f]+)', m.group(2)))
    return table


def nfc(s):
    return unicodedata.normalize('NFC', s)


def base(s):
    """Letters without accents, lower case: the first sort level."""
    d = unicodedata.normalize('NFD', s.lower())
    return u''.join(c for c in d if not unicodedata.category(c).startswith('M'))


def no_tone(s):
    return nfc(u''.join(c for c in s if c not in TONES + UNDER + CGJ)).lower()


def letters(u):
    return sum(1 for c in u
               if c not in TONES and unicodedata.category(c).startswith('L'))


def split_word(w, tx):
    """-> (syllables before the final one, final syllable, ending), as written."""
    pieces, cur, i = [], u'', 0
    while i < len(w):
        cur += w[i]
        u = tx.uni(w[i])
        i += 1
        if u and u[0] in TONES:
            while i < len(w) and tx.uni(w[i]) == UNDER:
                cur += w[i]
                i += 1
            pieces.append(cur)
            cur = u''
    tail, ending = cur, u''
    if tail:
        if pieces and tx.uni(tail).lower() in ENDINGS:
            ending = tail
        else:
            pieces.append(tail)        # no tone after it (names such as Siria)
    if not pieces:
        return [], w, ending
    # The final syllable has 2 or more letters: one-letter pieces after it
    # (kionh"hꞌ, guiáhꞌa¯) join the ending, like s and pa.
    for i in range(len(pieces) - 1, -1, -1):
        if letters(tx.uni(pieces[i])) >= 2:
            return pieces[:i], pieces[i], u''.join(pieces[i + 1:]) + ending
    return [], u''.join(pieces), ending   # no piece has 2 letters: whole word


def shown_key(final, tx):
    """The final syllable as written, without its tone, lower case."""
    keep = u''.join(c for c in final
                    if not (tx.uni(c)[:1] in TONES or tx.uni(c) in (UNDER, CGJ)))
    return (keep if tx.ansi else nfc(keep)).lower()


def read_project(folder, tx):
    counts = collections.Counter()   # identity -> count
    forms = collections.defaultdict(collections.Counter)
    first = {}
    files = sorted(f for f in glob.glob(os.path.join(folder, '*.SFM'))
                   if not f.lower().endswith('.bak'))
    for path in files:
        with open(path, 'rb') as fh:
            text = tx.decode(fh.read())
        book, chap, verse = os.path.basename(path)[2:5], '0', '0'
        for raw in text.split('\n'):
            line = raw.strip()
            m = re.match(r'\\id (\S+)', line)
            if m:
                book = m.group(1)
                continue
            m = re.match(r'\\c (\S+)', line)
            if m:
                chap, verse = m.group(1), '0'
                continue
            if SKIP_LINE.match(line):
                continue
            for part in re.split(r'(?=\\v \S+)', line):
                m = re.match(r'\\v (\S+)', part)
                if m:
                    verse = m.group(1)
                    part = part[m.end():]
                for rx in REMOVE:
                    part = rx.sub(u' ', part)
                part = MARKER.sub(u' ', part)
                for w in tx.word_re.findall(part):
                    if not tx.ansi:
                        w = nfc(w)
                    ident = nfc(tx.uni(w)).lower()
                    counts[ident] += 1
                    forms[ident][w] += 1
                    if ident not in first:
                        first[ident] = u'%s %s:%s' % (book, chap, verse)
    rows = []
    for ident, n in counts.items():
        word = forms[ident].most_common(1)[0][0]
        before, final, ending = split_word(word, tx)
        key = no_tone(tx.uni(final))
        sortkey = (base(key), key,
                   [base(no_tone(tx.uni(p))) for p in reversed(before)],
                   base(tx.uni(word)), tx.uni(word))
        rows.append((sortkey, key, shown_key(final, tx), final, ending, word, n,
                     first[ident], nfc(tx.uni(word))))
    rows.sort(key=lambda r: r[0])
    return [r[1:] for r in rows], sum(counts.values()), len(files)


# ---------- a minimal .xlsx writer ----------
# Styles: 0 = the project's font, 1 = bold heading, 2 = Unicode text (UI_FONT).

def col(i):
    s = ''
    i += 1
    while i:
        i, r = divmod(i - 1, 26)
        s = chr(65 + r) + s
    return s


def cell(r, c, v, style=0):
    ref = '%s%d' % (col(c), r)
    st = ' s="%d"' % style if style else ''
    if isinstance(v, int):
        return '<c r="%s"%s><v>%d</v></c>' % (ref, st, v)
    v = re.sub(u'[\x00-\x08\x0b\x0c\x0e-\x1f]', '', v)
    return '<c r="%s"%s t="inlineStr"><is><t xml:space="preserve">%s</t></is></c>' % (
        ref, st, escape(v))


def sheet_xml(header, rows, widths, styles, hidden=(), after_filter=None):
    """after_filter(last_row) -> XML placed after <autoFilter> (conditional
    formatting, data validation)."""
    out = ['<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
           '<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">'
           '<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" '
           'activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>'
           '<sheetFormatPr defaultRowHeight="18"/><cols>']
    for i, w in enumerate(widths):
        out.append('<col min="%d" max="%d" width="%s" customWidth="1"%s/>'
                   % (i + 1, i + 1, w, ' hidden="1"' if i in hidden else ''))
    out.append('</cols><sheetData>')
    out.append('<row r="1">' + ''.join(cell(1, c, h, 1) for c, h in enumerate(header)) + '</row>')
    for r, row in enumerate(rows, 2):
        out.append('<row r="%d">' % r
                   + ''.join(cell(r, c, v, styles[c]) for c, v in enumerate(row)) + '</row>')
    last = '%s%d' % (col(len(header) - 1), len(rows) + 1)
    out.append('</sheetData><autoFilter ref="A1:%s"/>' % last)
    if after_filter:
        out.append(after_filter(len(rows) + 1))
    out.append('</worksheet>')
    return ''.join(out), last


# ---------- spelling status (Paratext's SpellingStatus.xml) ----------

CORRECT, INCORRECT, UNKNOWN = u'✓ Correct', u'✗ Incorrect', u'? Unknown'
STATUS_TEXT = {'R': CORRECT, 'W': INCORRECT, '': UNKNOWN}
STATUS_FONT = 'Segoe UI Symbol'


def read_spelling(path):
    """lower-case word -> (state 'R'/'W', correction, specific case)."""
    import xml.etree.ElementTree as ET
    out = {}
    for s in ET.parse(path).getroot().iter('Status'):
        out[s.get('Word', u'')] = (s.get('State', u''), s.findtext('Correction') or u'',
                                   s.findtext('SpecificCase') or u'')
    return out


def listed_value(state, correction):
    """The hidden 'Listed status' cell: the status when the list was made."""
    return u'%s|%s' % (state, correction)


def status_rules(column):
    """Drop-down list and green/red/blue text for the Status column.

    The list does not refuse other values, so many cells can be marked at once:
    select them, type c, i or u and press Ctrl+Enter (update_spelling.py reads
    those letters as Correct, Incorrect, Unknown)."""
    def xml(last):
        rng = '%s2:%s%d' % (column, column, max(last, 2))
        rules = ''.join(
            '<cfRule type="expression" dxfId="%d" priority="%d"><formula>'
            'OR(LEFT(%s2,1)="%s",LOWER(LEFT(TRIM(%s2),1))="%s")</formula></cfRule>'
            % (i, i + 1, column, escape(t[0]), column, code)
            for i, (t, code) in enumerate(((CORRECT, 'c'), (INCORRECT, 'i'), (UNKNOWN, 'u'))))
        return ('<conditionalFormatting sqref="%s">%s</conditionalFormatting>'
                '<dataValidations count="1"><dataValidation type="list" allowBlank="1" '
                'showErrorMessage="0" sqref="%s"><formula1>"%s"</formula1></dataValidation>'
                '</dataValidations>' % (rng, rules, rng,
                                        escape(u','.join((CORRECT, INCORRECT, UNKNOWN)))))
    return xml


def write_xlsx(path, sheets, font):
    names = [s[0] for s in sheets]
    with zipfile.ZipFile(path, 'w', zipfile.ZIP_DEFLATED) as z:
        z.writestr('[Content_Types].xml',
                   '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
                   '<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">'
                   '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>'
                   '<Default Extension="xml" ContentType="application/xml"/>'
                   '<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>'
                   '<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>'
                   + ''.join('<Override PartName="/xl/worksheets/sheet%d.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>' % (i + 1)
                             for i in range(len(sheets))) + '</Types>')
        z.writestr('_rels/.rels',
                   '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
                   '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
                   '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>'
                   '</Relationships>')
        defined = []
        for i, sheet in enumerate(sheets):
            name, header, rows, widths, styles = sheet[:5]
            opts = sheet[5] if len(sheet) > 5 else {}
            xml, last = sheet_xml(header, rows, widths, styles, **opts)
            z.writestr('xl/worksheets/sheet%d.xml' % (i + 1), xml.encode('utf-8'))
            letters_ = re.match('[A-Z]+', last).group()
            defined.append('<definedName name="_xlnm._FilterDatabase" localSheetId="%d" hidden="1">'
                           "'%s'!$A$1:$%s$%s</definedName>"
                           % (i, name, letters_, last[len(letters_):]))
        z.writestr('xl/workbook.xml',
                   '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
                   '<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" '
                   'xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets>'
                   + ''.join('<sheet name="%s" sheetId="%d" r:id="rId%d"/>' % (escape(n), i + 1, i + 1)
                             for i, n in enumerate(names))
                   + '</sheets><definedNames>' + ''.join(defined) + '</definedNames></workbook>')
        z.writestr('xl/_rels/workbook.xml.rels',
                   '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
                   '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
                   + ''.join('<Relationship Id="rId%d" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet%d.xml"/>' % (i + 1, i + 1)
                             for i in range(len(sheets)))
                   + '<Relationship Id="rId%d" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>' % (len(sheets) + 1)
                   + '</Relationships>')
        z.writestr('xl/styles.xml',
                   '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
                   '<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">'
                   '<fonts count="4"><font><sz val="12"/><name val="%s"/></font>'
                   '<font><b/><sz val="12"/><name val="%s"/></font>'
                   '<font><sz val="12"/><name val="%s"/></font>'
                   '<font><sz val="12"/><name val="%s"/></font></fonts>'
                   '<fills count="2"><fill><patternFill patternType="none"/></fill>'
                   '<fill><patternFill patternType="gray125"/></fill></fills>'
                   '<borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>'
                   '<cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>'
                   '<cellXfs count="4"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>'
                   '<xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/>'
                   '<xf numFmtId="0" fontId="2" fillId="0" borderId="0" xfId="0" applyFont="1"/>'
                   '<xf numFmtId="0" fontId="3" fillId="0" borderId="0" xfId="0" applyFont="1"/></cellXfs>'
                   # conditional-format colours: Correct green, Incorrect red, Unknown blue
                   '<dxfs count="3"><dxf><font><b/><color rgb="FF1E8C1E"/></font></dxf>'
                   '<dxf><font><b/><color rgb="FFC00000"/></font></dxf>'
                   '<dxf><font><b/><color rgb="FF1F5FBF"/></font></dxf></dxfs>'
                   '</styleSheet>' % (escape(font), UI_FONT, UI_FONT, STATUS_FONT))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('project', nargs='?', default=os.path.join(HERE, '..', 'CTL_UTF8'))
    ap.add_argument('out', nargs='?', default=os.path.join(HERE, '..', 'CTL_final_syllables.xlsx'))
    ap.add_argument('--map', help='TECkit .map of an ANSI project')
    ap.add_argument('--font', default=UI_FONT, help="the project's font")
    ap.add_argument('--spelling', help="Paratext's SpellingStatus.xml (default: the "
                    "project's, for an ANSI project read with --map)")
    a = ap.parse_args()
    tx = Text(a.map)
    spelling_file = a.spelling
    if spelling_file is None and tx.ansi:
        p = os.path.join(a.project, 'SpellingStatus.xml')
        spelling_file = p if os.path.exists(p) else None
    spelling = read_spelling(spelling_file) if spelling_file else None

    rows, tokens, nfiles = read_project(a.project, tx)
    groups = collections.OrderedDict()
    for key, shown, final, ending, word, n, ref, uword in rows:
        g = groups.setdefault(key, [shown, 0, 0])
        g[1] += 1
        g[2] += n
    header = ['Final syllable (no tone)', 'Final syllable (as written)',
              'After the final syllable', 'Word']
    widths = [16, 16, 10, 28]
    styles = [0, 0, 0, 0]
    words = [list(r[1:5]) for r in rows]
    status_count = collections.Counter()
    if spelling is not None:         # Paratext's spelling status, editable
        header += ['Status', 'Correction', 'Always written']
        widths += [14, 24, 20]
        styles += [3, 0, 0]
        for w, r in zip(words, rows):
            state, corr, case = spelling.get(r[4].lower(), (u'', u'', u''))
            status_count[state] += 1
            w += [STATUS_TEXT.get(state, UNKNOWN), corr, case]
    header += ['Count', 'First reference']
    widths += [8, 16]
    styles += [2, 2]
    for w, r in zip(words, rows):
        w += [r[5], r[6]]
    if tx.ansi:                      # also show each word in Unicode
        header.append('Word (Unicode)')
        widths.append(28)
        styles.append(2)
        for w, r in zip(words, rows):
            w.append(r[7])
    opts = {}
    if spelling is not None:         # hidden: the status when the list was made
        header.append('Listed status')
        widths.append(12)
        styles.append(2)
        for w, r in zip(words, rows):
            state, corr, case = spelling.get(r[4].lower(), (u'', u'', u''))
            w.append(listed_value(state, corr))
        opts = {'hidden': (len(header) - 1,),
                'after_filter': status_rules(col(header.index('Status')))}
    summary = [[v[0], v[1], v[2]] for v in groups.values()]
    write_xlsx(a.out, [
        ('Words', header, words, widths, styles, opts),
        ('Syllables', ['Final syllable (no tone)', 'Words', 'Occurrences'],
         summary, [16, 10, 12], [0, 2, 2]),
    ], a.font)
    assert sum(r[5] for r in rows) == tokens
    print('Books read:        %d' % nfiles)
    print('Word tokens:       %d' % tokens)
    print('Distinct words:    %d' % len(rows))
    print('Final syllables:   %d' % len(groups))
    print('With an ending:    %d' % sum(1 for r in rows if r[3]))
    print('No tone at all:    %d' % sum(1 for r in rows
                                         if not any(c in TONES for c in r[7])))
    if spelling is not None:
        print('Spelling status:   %d correct, %d incorrect, %d unknown  (%s)'
              % (status_count['R'], status_count['W'], status_count[''],
                 os.path.abspath(spelling_file)))
    print('Written:           %s' % os.path.abspath(a.out))


if __name__ == '__main__':
    main()
