"""Writes 'CTL Spelling Marker - How to use.rtf' (large print, plain English) beside the exe.
   python tools\\make_guide.py
"""
import os

BULLET = chr(92) + 'u8226?'
MINUS = chr(0x2212)
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, '..', '..', 'CTL Spelling Marker - How to use.rtf')

# (kind, text): h = heading, p = paragraph, n = numbered step, b = bullet, note = boxed note
BODY = [
    ('title', 'CTL Spelling Marker'),
    ('p', 'This program helps you mark the words of the CTL project as Correct, Incorrect or Unknown. '
          'Words that end the same way are shown together, so you can mark many at once.'),
    ('h', 'Every time'),
    ('n', 'Close Paratext.'),
    ('n', 'Double-click CTL Spelling Marker.'),
    ('n', 'On the left, click a word ending (for example "aih").'),
    ('n', 'On the right, click a word. To choose several words, hold Ctrl and click each one. '
          'To choose all of them, click "Select all in this group".'),
    ('n', 'Click the green Correct button, the red Incorrect button, or the blue Unknown button.'),
    ('n', 'When you are finished, click "Save to Paratext" (top right).'),
    ('n', 'Open Paratext again.'),
    ('h', 'Good to know'),
    ('b', 'Words you changed are shown in bold on a yellow background until you save.'),
    ('b', 'To see how a word is used, click it: the box below the word list shows every verse '
          'where it is used, with the word in blue bold. If Paratext is open, double-click a verse '
          'to go to it there. You can drag the bar above that box.'),
    ('b', 'To see only the words still to do, choose "Unknown" in the Show box above the word list.'),
    ('b', 'You can stop at any time. If you close the program without saving, it warns you. '
          'Your marks are kept and come back the next time you open it.'),
    ('b', 'Paratext must be closed when you click "Save to Paratext". If it is open, the program '
          'tells you, and nothing is lost.'),
    ('b', 'Unknown means "not decided yet". Use it if you marked a word by mistake.'),
    ('b', 'If a word is spelled wrong, you can type the right spelling: select the word, then '
          'click "Type correction...". This is optional.'),
    ('b', 'To make the words bigger or smaller, click A+ or A' + MINUS + ' at the top.'),
    ('b', 'To find a word ending quickly, type it in the Find box on the left. '
          'Tick "Only syllables that still have unknown words" to see only what is left to do.'),
    ('b', 'Keys: C = Correct, I = Incorrect, U = Unknown, Ctrl+A = select all words in the group.'),
    ('b', 'Each time you save, the old list is kept as SpellingStatus.bak in the project folder.'),
]


def esc(t):
    out = []
    for ch in t:
        o = ord(ch)
        if ch in '\\{}':
            out.append('\\' + ch)
        elif o > 127:
            out.append('\\u%d?' % (o if o < 32768 else o - 65536))
        else:
            out.append(ch)
    return ''.join(out)


def main():
    r = [r'{\rtf1\ansi\ansicpg1252\deff0{\fonttbl{\f0\fswiss Segoe UI;}}',
         r'{\colortbl;\red31\green95\blue191;\red60\green60\blue60;\red255\green244\blue192;}',
         r'\paperw12240\paperh15840\margl1300\margr1300\margt900\margb800',
         r'\viewkind4\uc1\fs28']
    step = 0
    for kind, text in BODY:
        t = esc(text)
        if kind == 'title':
            r.append(r'\pard\sa240\b\fs44\cf1 ' + t + r'\cf0\b0\fs28\par')
        elif kind == 'h':
            r.append(r'\pard\sb200\sa100\b\fs32\cf1 ' + t + r'\cf0\b0\fs28\par')
        elif kind == 'p':
            r.append(r'\pard\sa120\sl276\slmult1 ' + t + r'\par')
        elif kind == 'n':
            step += 1
            r.append(r'\pard\fi-560\li560\sa80\sl276\slmult1\tx560 \b %d.\b0\tab %s\par' % (step, t))
        elif kind == 'b':
            r.append(r'\pard\fi-400\li400\sa60\sl264\slmult1\tx400\fs26 ' + BULLET + r'\tab ' + t + r'\fs28\par')
        elif kind == 'note':
            r.append(r'\pard\sb200\sa0\box\brdrs\brdrw10\brsp100\cbpat3\fs26\cf2 ' + t + r'\cf0\fs28\par')
    r.append('}')
    with open(OUT, 'w', encoding='ascii', newline='\r\n') as f:
        f.write('\n'.join(r))
    print('wrote', os.path.normpath(OUT))


if __name__ == '__main__':
    main()
