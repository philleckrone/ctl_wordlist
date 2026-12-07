# -*- coding: utf-8 -*-
r"""Turns non-ASCII characters in the .cs files into \uXXXX escapes, because the
Framework compiler reads a file without a BOM in the system code page."""
import glob, io, os
here = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
for p in glob.glob(os.path.join(here, '*.cs')):
    s = io.open(p, encoding='utf-8-sig').read()
    t = ''.join(c if ord(c) < 128 else chr(92) + 'u%04X' % ord(c) for c in s)
    if t != s:
        io.open(p, 'w', encoding='utf-8', newline='').write(t)
        print('asciified', os.path.basename(p))
