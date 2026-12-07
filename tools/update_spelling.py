# -*- coding: utf-8 -*-
"""Write the spelling statuses chosen in the word list into Paratext's
SpellingStatus.xml.

The word list (final_syllable_list.py, with a Status column) is marked in Excel
and saved. This script then, with Paratext CLOSED:
  - takes only the rows whose Status or Correction differ from the status the
    word had when the list was made (the hidden column "Listed status");
  - "? Unknown" writes nothing (an existing entry is left as it is);
  - a word whose entry Paratext changed since the list was made is skipped;
  - every other changed word gets a new entry at the bottom of the file, and
    its old entry (if any) is removed; a <SpecificCase> it had is kept;
  - every other line of the file stays exactly as it was;
  - the old file is first copied to <project>\\SpellingStatus.bak (an older
    SpellingStatus.bak is replaced);
  - besides the drop-down values, Status may hold a typed c, i or u (Correct,
    Incorrect, Unknown), so many cells can be marked at once with Ctrl+Enter

Usage:  python -X utf8 update_spelling.py SHEET.xlsx PROJECT_DIR [--dry-run]
"""
import argparse
import os
import re
import shutil
import subprocess
import sys
import zipfile
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from final_syllable_list import CORRECT, INCORRECT, UNKNOWN, listed_value  # noqa: E402

NS = '{http://schemas.openxmlformats.org/spreadsheetml/2006/main}'
RNS = '{http://schemas.openxmlformats.org/officeDocument/2006/relationships}'
STATE_OF = {CORRECT: 'R', INCORRECT: 'W', UNKNOWN: ''}


def state_of(status):
    """'R', 'W', '' (Unknown) or None (not a status). Besides the drop-down
    values, a typed c / i / u (or correct, incorrect, unknown, any case) is
    taken, so that many cells can be marked at once with Ctrl+Enter."""
    status = status.strip()
    if status in STATE_OF:
        return STATE_OF[status]
    low = status.lower()
    for state, words in (('R', ('c', 'correct')), ('W', ('i', 'incorrect')),
                         ('', ('u', 'unknown', '?'))):
        if low in words:
            return state
    return None


# ---------- reading the saved spreadsheet ----------

def cell_text(c, shared):
    t = c.get('t')
    if t == 's':
        v = c.find(NS + 'v')
        return shared[int(v.text)] if v is not None else u''
    if t == 'inlineStr':
        return u''.join(x.text or u'' for x in c.iter(NS + 't'))
    v = c.find(NS + 'v')
    return v.text if v is not None and v.text is not None else u''


def read_words_sheet(path):
    """-> list of {header: value} for the sheet named Words."""
    with zipfile.ZipFile(path) as z:
        shared = []
        if 'xl/sharedStrings.xml' in z.namelist():
            for si in ET.fromstring(z.read('xl/sharedStrings.xml')).iter(NS + 'si'):
                # the text runs, without phonetic (rPh) runs
                shared.append(u''.join(t.text or u'' for t in si.iter(NS + 't')
                                       if t not in [x for p in si.iter(NS + 'rPh')
                                                    for x in p.iter(NS + 't')]))
        wb = ET.fromstring(z.read('xl/workbook.xml'))
        rels = ET.fromstring(z.read('xl/_rels/workbook.xml.rels'))
        target = None
        for s in wb.iter(NS + 'sheet'):
            if s.get('name') == 'Words':
                rid = s.get(RNS + 'id')
                for r in rels:
                    if r.get('Id') == rid:
                        target = r.get('Target')
        if target is None:
            raise SystemExit('No sheet named "Words" in %s' % path)
        target = target.lstrip('/')
        if not target.startswith('xl/'):
            target = 'xl/' + target
        sheet = ET.fromstring(z.read(target))
    header, out = None, []
    for row in sheet.iter(NS + 'row'):
        cells = {}
        for c in row.iter(NS + 'c'):
            cells[re.match('[A-Z]+', c.get('r')).group()] = cell_text(c, shared)
        if header is None:
            header = dict((v, k) for k, v in cells.items())
            continue
        out.append(dict((h, cells.get(colname, u'')) for h, colname in header.items()))
    need = ['Word', 'Status', 'Correction', 'Listed status']
    missing = [h for h in need if header is None or h not in header]
    if missing:
        raise SystemExit('The sheet has no column %s. Make the list again with the '
                         'spelling status (final_syllable_list.py).' % ', '.join(missing))
    return out


# ---------- SpellingStatus.xml as text ----------

ENTRY = re.compile(r'[ \t]*<Status\s+Word="([^"]*)"\s+State="([^"]*)"\s*'
                   r'(?:/>|>(.*?)</Status>)[ \t]*\r?\n', re.S)


def unxml(s):
    return (s.replace('&lt;', '<').replace('&gt;', '>').replace('&quot;', '"')
             .replace('&apos;', "'").replace('&amp;', '&'))


def xml_attr(s):
    return (s.replace('&', '&amp;').replace('<', '&lt;').replace('>', '&gt;')
             .replace('"', '&quot;'))


def xml_text(s):
    return s.replace('&', '&amp;').replace('<', '&lt;').replace('>', '&gt;')


def child(body, tag):
    m = re.search(r'<%s>(.*?)</%s>' % (tag, tag), body or '', re.S)
    return unxml(m.group(1)) if m else u''


def read_entries(text):
    """word -> (match, state, correction, specific case)."""
    out = {}
    for m in ENTRY.finditer(text):
        out[unxml(m.group(1))] = (m, m.group(2), child(m.group(3), 'Correction'),
                                  child(m.group(3), 'SpecificCase'))
    return out


def entry_text(word, state, correction, specific, nl):
    kids = []
    if state == 'W' and correction:
        kids.append('    <Correction>%s</Correction>' % xml_text(correction))
    if specific:
        kids.append('    <SpecificCase>%s</SpecificCase>' % xml_text(specific))
    head = '  <Status Word="%s" State="%s"' % (xml_attr(word), state)
    if not kids:
        return head + ' />' + nl
    return head + '>' + nl + nl.join(kids) + nl + '  </Status>' + nl


def paratext_running():
    try:
        out = subprocess.check_output(['tasklist', '/FI', 'IMAGENAME eq Paratext.exe', '/NH'],
                                      universal_newlines=True, stderr=subprocess.STDOUT)
    except (OSError, subprocess.CalledProcessError):
        return False
    return 'paratext.exe' in out.lower()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('sheet')
    ap.add_argument('project')
    ap.add_argument('--dry-run', action='store_true', help='report only, write nothing')
    ap.add_argument('--no-paratext-check', action='store_true',
                    help='for tests on scratch copies only')
    a = ap.parse_args()

    path = os.path.join(a.project, 'SpellingStatus.xml')
    if not os.path.exists(path):
        raise SystemExit('Not found: %s' % path)
    if not a.dry_run and not a.no_paratext_check and paratext_running():
        raise SystemExit('Paratext is running. Close Paratext first: it keeps the spelling '
                         'status in memory and would write over this change.\nNothing was changed.')

    rows = read_words_sheet(a.sheet)
    with open(path, 'rb') as fh:
        raw = fh.read()
    bom = raw.startswith(b'\xef\xbb\xbf')
    text = raw.decode('utf-8-sig')
    nl = '\r\n' if '\r\n' in text else '\n'
    entries = read_entries(text)

    added, moved, unknown, conflicts, bad = [], [], [], [], []
    changes = []            # (word, state, correction, specific)
    seen = set()
    for r in rows:
        word = r['Word'].strip().lower()
        if not word or word in seen:
            continue
        status = r['Status'].strip()
        state = state_of(status)
        if state is None:
            if status:
                bad.append((r['Word'], status))
            continue
        listed = r['Listed status']
        lstate, _, lcorr = listed.partition('|')
        corr = r['Correction'].strip() if state == 'W' else u''
        if (state, corr) == (lstate, lcorr if lstate == 'W' else u''):
            continue                       # not changed in the spreadsheet
        seen.add(word)
        if state == '':
            unknown.append(word)           # the user's rule: leave the file alone
            continue
        cur = entries.get(word)
        now = listed_value(cur[1], cur[2]) if cur else listed_value(u'', u'')
        if now != listed:
            conflicts.append((word, now, listed))
            continue
        specific = cur[3] if cur else u''
        changes.append((word, state, corr, specific))
        (moved if cur else added).append(word)

    print('Rows read:            %d' % len(rows))
    print('New entries:          %d' % len(added))
    print('Moved to the bottom:  %d (status or correction changed)' % len(moved))
    if unknown:
        print('Set to Unknown, left as they are in the file: %d' % len(unknown))
        for w in unknown[:20]:
            print('    %s' % w)
    if conflicts:
        print('Skipped, changed in Paratext since the list was made (make a new list): %d'
              % len(conflicts))
        for w, now, was in conflicts[:20]:
            print('    %s  (now %s, list had %s)' % (w, now or '-', was or '-'))
    if bad:
        print('Rows with a Status the tool does not know (use the drop-down, or c, i, u): %d'
              % len(bad))
        for w, s in bad[:20]:
            print('    %s: %s' % (w, s))
    if not changes:
        print('Nothing to write.')
        return
    if a.dry_run:
        print('Dry run: nothing written.')
        return

    # Remove the old entries (from the end, so the offsets stay right), then add.
    for m in sorted((entries[w][0] for w, s, c, sp in changes if w in entries),
                    key=lambda m: -m.start()):
        text = text[:m.start()] + text[m.end():]
    end = text.rfind('</SpellingStatus>')
    if end < 0:
        raise SystemExit('No </SpellingStatus> in %s; nothing was changed.' % path)
    line_start = text.rfind('\n', 0, end) + 1
    new = ''.join(entry_text(w, s, c, sp, nl) for w, s, c, sp in changes)
    text = text[:line_start] + new + text[line_start:]

    # Check the result before writing.
    ET.fromstring(text.encode('utf-8'))
    after = read_entries(text)
    expected = len(entries) + len(added)
    if len(after) != expected or any(
            (after[w][1], after[w][2] if s == 'W' else u'') != (s, c) for w, s, c, sp in changes):
        raise SystemExit('Check failed (%d entries, expected %d); nothing was changed.'
                         % (len(after), expected))

    backup = os.path.join(a.project, 'SpellingStatus.bak')   # replaces an older one
    shutil.copyfile(path, backup)
    data = text.encode('utf-8')
    with open(path, 'wb') as fh:
        fh.write((b'\xef\xbb\xbf' if bom else b'') + data)
    print('Backup:               %s' % backup)
    print('Written:              %s (%d entries)' % (path, len(after)))
    print('Next: open Paratext, do a Send/Receive, and make a new word list.')


if __name__ == '__main__':
    main()
