# -*- coding: utf-8 -*-
r"""Checks that CTLSpellingMarker.exe builds exactly the word list (and spelling
statuses) that ..\tools\final_syllable_list.py builds.

Usage: python -X utf8 compare_list.py [PROJECT_DIR]   (default: ..\..\CTL)
"""
import glob, os, subprocess, sys, tempfile
HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, os.path.join(os.path.dirname(ROOT), 'tools'))
import final_syllable_list as fsl  # noqa: E402

project = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, '..', 'CTL'))
maps = sorted(glob.glob(os.path.join(project, 'local', 'encoding_converter', '*.map')))
tx = fsl.Text(maps[0] if maps else None)
rows, _, _ = fsl.read_project(project, tx)
sp = os.path.join(project, 'SpellingStatus.xml')
spell = fsl.read_spelling(sp) if os.path.exists(sp) else {}
py = []
for key, shown, final, ending, word, n, ref, uword in rows:
    st, corr, _ = spell.get(word.lower(), (u'', u'', u''))
    py.append(u'\t'.join([key, shown, final, ending, word, str(n), ref, uword, st,
                          corr if st == 'W' else u'']))

out = os.path.join(tempfile.mkdtemp(), 'dump.tsv')
exe = os.path.join(ROOT, 'bin', 'Release', 'CTLSpellingMarker.exe')
subprocess.check_call([exe, '--dump', out, project])
with open(out, encoding='utf-8') as fh:
    cs = fh.read().split('\n')[:-1]
print('python rows %d, program rows %d' % (len(py), len(cs)))
bad = [(i, a, b) for i, (a, b) in enumerate(zip(py, cs)) if a != b]
for i, a, b in bad[:10]:
    print('row %d\n  py: %r\n  cs: %r' % (i, a, b))
ok = not bad and len(py) == len(cs)
print('SAME' if ok else 'DIFFERENT (%d rows)' % len(bad))
sys.exit(0 if ok else 1)
