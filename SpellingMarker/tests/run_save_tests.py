# -*- coding: utf-8 -*-
r"""Save tests for CTLSpellingMarker.exe on a scratch copy of a project's
SpellingStatus.xml + Settings.xml. The expected file is built with the functions
of ..\tools\update_spelling.py, so both tools write the same bytes.

Usage: python -X utf8 run_save_tests.py [PROJECT_DIR]   (default: ..\..\CTL)
"""
import os, shutil, subprocess, sys, tempfile
HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, os.path.join(os.path.dirname(ROOT), 'tools'))
import update_spelling as us  # noqa: E402

EXE = os.path.join(ROOT, 'bin', 'Release', 'CTLSpellingMarker.exe')
project = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, '..', 'CTL'))
fails = []


def check(name, ok, detail=''):
    print('%s  %s%s' % ('ok  ' if ok else 'FAIL', name, ('  ' + detail) if detail and not ok else ''))
    if not ok:
        fails.append(name)


def scratch(with_spelling=True):
    d = os.path.join(tempfile.mkdtemp(), 'CTL')
    os.makedirs(d)
    shutil.copy(os.path.join(project, 'Settings.xml'), d)
    if with_spelling:
        shutil.copy(os.path.join(project, 'SpellingStatus.xml'), d)
    # No local\encoding_converter: like the real project, the program uses its built-in table.
    return d


def run(d, *marks, env_extra=None):
    env = dict(os.environ, CTLSM_NOPTCHECK='1')
    if env_extra is not None:
        env = dict(os.environ, **env_extra)
    p = subprocess.run([EXE, '--mark', d] + list(marks), stdout=subprocess.PIPE,
                       stderr=subprocess.PIPE, env=env)
    return p.returncode, p.stdout.decode('utf-8', 'replace').strip()


def read(path):
    with open(path, 'rb') as fh:
        return fh.read()


# ---- pick test words from the real file
orig_bytes = read(os.path.join(project, 'SpellingStatus.xml'))
text = orig_bytes.decode('utf-8-sig')
nl = '\r\n' if '\r\n' in text else '\n'
entries = us.read_entries(text)
plain_r = [w for w, e in entries.items() if e[1] == 'R' and not e[2] and not e[3]]
w_corr = [w for w, e in entries.items() if e[1] == 'W' and e[2]]
specific = [w for w, e in entries.items() if e[1] == 'R' and e[3]]
r_to_w, w_to_u, sc_to_w, conflict, also_r = plain_r[0], w_corr[0], specific[0], plain_r[1], plain_r[2]
new_word = u'zzqtest' + u'\u00e3'           # not in the file

d = scratch()
code, out = run(d, r_to_w + '=W:' + r_to_w + 'x', new_word + '=R', w_to_u + '=U', sc_to_w + '=W',
                conflict + '@W=U', also_r + '=R')
print(out)
check('mark runs', code == 0, out)
check('counts', out.startswith('added 1 moved 2 removed 1 conflicts ' + conflict), out)

# expected text: python's functions, Unknown = removed
exp = text
for w in sorted([r_to_w, w_to_u, sc_to_w], key=lambda w: -entries[w][0].start()):
    m = entries[w][0]
    exp = exp[:m.start()] + exp[m.end():]
end = exp.rfind('</SpellingStatus>')
ls = exp.rfind('\n', 0, end) + 1
new = (us.entry_text(r_to_w, 'W', r_to_w + 'x', '', nl) + us.entry_text(new_word, 'R', '', '', nl)
       + us.entry_text(sc_to_w, 'W', '', entries[sc_to_w][3], nl))
exp = exp[:ls] + new + exp[ls:]
got = read(os.path.join(d, 'SpellingStatus.xml'))
check('file = expected bytes (update_spelling.py functions)',
      got == (b'\xef\xbb\xbf' if orig_bytes.startswith(b'\xef\xbb\xbf') else b'') + exp.encode('utf-8'))
check('SpellingStatus.bak = original', read(os.path.join(d, 'SpellingStatus.bak')) == orig_bytes)
after = us.read_entries(got.decode('utf-8-sig'))
check('Unknown removed the entry', w_to_u not in after)
check('SpecificCase kept', after[sc_to_w][3] == entries[sc_to_w][3])
check('conflict left alone', after[conflict][1] == 'R')

# second run: nothing to do, .bak not replaced by an unchanged write
bak1 = read(os.path.join(d, 'SpellingStatus.bak'))
code, out = run(d, r_to_w + '=W:' + r_to_w + 'x')
check('second run writes nothing', out.startswith('added 0 moved 0 removed 0') and
      read(os.path.join(d, 'SpellingStatus.xml')) == got, out)

# an older .bak is replaced
code, out = run(d, also_r + '=W')
check('older .bak replaced', read(os.path.join(d, 'SpellingStatus.bak')) == got)

# no SpellingStatus.xml: the file is created
d2 = scratch(with_spelling=False)
code, out = run(d2, new_word + '=R', u'otra=W:otro')
created = read(os.path.join(d2, 'SpellingStatus.xml')).decode('utf-8-sig')
e2 = us.read_entries(created)
check('new file created', code == 0 and set(e2) == {new_word, u'otra'} and e2[u'otra'][2] == u'otro', out)

# Paratext running: refused (only when Paratext is open now)
running = 'paratext.exe' in subprocess.run(['tasklist', '/FI', 'IMAGENAME eq Paratext.exe', '/NH'],
                                           stdout=subprocess.PIPE, universal_newlines=True).stdout.lower()
fake = None
if not running:
    # A stand-in: ping.exe copied as Paratext.exe (the program looks at the process name only).
    fdir = tempfile.mkdtemp()
    shutil.copy(os.path.join(os.environ['SystemRoot'], 'System32', 'PING.EXE'), os.path.join(fdir, 'Paratext.exe'))
    fake = subprocess.Popen([os.path.join(fdir, 'Paratext.exe'), '-n', '60', '127.0.0.1'],
                            stdout=subprocess.DEVNULL)
    running = True
if running:
    before = read(os.path.join(d, 'SpellingStatus.xml'))
    env = {k: v for k, v in os.environ.items() if k != 'CTLSM_NOPTCHECK'}
    p = subprocess.run([EXE, '--mark', d, new_word + '=U'], stdout=subprocess.PIPE, env=env)
    check('refused while Paratext runs', p.returncode == 2 and read(os.path.join(d, 'SpellingStatus.xml')) == before)
if fake:
    fake.kill()

print('ALL PASSED' if not fails else '%d FAILED' % len(fails))
sys.exit(1 if fails else 0)
