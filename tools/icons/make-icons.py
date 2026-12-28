"""Draws the toolkit's buff and debuff icons: a frame in each kind's colour with a glowing emblem.

usage: python3 -I tools/icons/make-icons.py
Writes assets/buffs/{gold,cyan,green}/*.png and assets/debuffs/*.png (96 px). Needs rsvg-convert
and Pillow. Every shape here is the toolkit's own; nothing comes from the game.
"""
import os, subprocess, tempfile
import numpy as np
from PIL import Image, ImageFilter

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
PANEL_OPACITY = 0.4   # the dark inside of the frame lets the game show through
EDGE_OPACITY = 0.35

FRAME = '''<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 120 120" width="280" height="280">
<defs>
<linearGradient id="rim" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{light}"/><stop offset="0.5" stop-color="{mid}"/><stop offset="1" stop-color="{dark}"/></linearGradient>
<linearGradient id="panel" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{p1}"/><stop offset="1" stop-color="{p2}"/></linearGradient>
<linearGradient id="metal" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#E6ECF0"/><stop offset="1" stop-color="#6B7780"/></linearGradient>
</defs>
<path d="M22 6 L98 6 L114 22 L114 98 L98 114 L22 114 L6 98 L6 22 Z" fill="#05060A" fill-opacity="{edge}" stroke="#000" stroke-opacity="0.6" stroke-width="2"/>
<path d="M23 10 L97 10 L110 23 L110 97 L97 110 L23 110 L10 97 L10 23 Z" fill="url(#rim)"/>
<path d="M26 16 L94 16 L104 26 L104 94 L94 104 L26 104 L16 94 L16 26 Z" fill="#000" fill-opacity="1"/>
<path d="M26 16 L94 16 L104 26 L104 94 L94 104 L26 104 L16 94 L16 26 Z" fill="url(#panel)" stroke="{ps}" stroke-width="1.5"/>
<path d="M27 19 L93 19 L101 27 L101 93 L93 101 L27 101 L19 93 L19 27 Z" fill="none" stroke="{acc}" stroke-opacity="0.35" stroke-width="1"/>
<path d="M44 10 L60 4 L76 10 Z M44 110 L60 116 L76 110 Z" fill="url(#rim)" stroke="#000" stroke-width="1"/>
<g fill="url(#metal)" stroke="#000" stroke-width="1"><circle cx="17" cy="17" r="5"/><circle cx="103" cy="17" r="5"/><circle cx="17" cy="103" r="5"/><circle cx="103" cy="103" r="5"/></g>
<g fill="{acc}" opacity="0.8"><circle cx="16" cy="16" r="1.6"/><circle cx="102" cy="16" r="1.6"/><circle cx="16" cy="102" r="1.6"/><circle cx="102" cy="102" r="1.6"/></g>
</svg>'''

# light, mid, dark rim; panel top, bottom; panel edge; accent; glow and core of the emblem
KINDS = {
    'red':   ('#FF7A7A', '#D23A3A', '#7A1418', '#2A0C10', '#14060A', '#3A0C10', '#FF8A8A', (235, 60, 60), (255, 150, 140)),
    'gold':  ('#FFE2A0', '#F0C36A', '#7A5418', '#2E2410', '#140E06', '#4A3608', '#FFD68A', (230, 170, 60), (255, 228, 170)),
    'cyan':  ('#9AF5F2', '#3ADCD8', '#0E5A5C', '#0C2A2C', '#06141A', '#0C3A3C', '#7AEEEA', (40, 200, 196), (190, 250, 248)),
    'green': ('#A6F5C0', '#4ADE80', '#14602E', '#10281A', '#06140C', '#0E3A1C', '#8AF0AE', (60, 200, 110), (200, 250, 215)),
}

W = 'fill="#fff"'
S = 'fill="none" stroke="#fff" stroke-linecap="round" stroke-linejoin="round"'


def drop(x, y, s):
    return f'<path transform="translate({x} {y}) scale({s})" d="M0 -20 C 6 -10 13 -2 13 6 A 13 13 0 0 1 -13 6 C -13 -2 -6 -10 0 -20 Z" {W}/>'


def star(x, y, s):
    return f'<path transform="translate({x} {y}) scale({s})" d="M0 -10 L3 -3 L10 0 L3 3 L0 10 L-3 3 L-10 0 L-3 -3 Z" {W}/>'


def up(x, y):
    return f'<path d="M{x} {y + 16} L{x} {y - 14} M{x - 10} {y - 4} L{x} {y - 14} L{x + 10} {y - 4}" {S} stroke-width="8"/>'


def down(x, y):
    return f'<path d="M{x} {y - 14} L{x} {y + 16} M{x - 10} {y + 6} L{x} {y + 16} L{x + 10} {y + 6}" {S} stroke-width="8"/>'


def chain(r):
    out = ''
    for i, t in enumerate([-30, -10, 10, 30]):
        rx, ry = (12, 7.5) if i % 2 == 0 else (11, 4)
        out += f'<ellipse transform="rotate({r} 50 50) translate(50 {50 + t}) rotate(90)" rx="{rx}" ry="{ry}" {S} stroke-width="{9 if i % 2 == 0 else 8}"/>'
    return out


SWORD = f'<path d="M24 76 L62 24 L74 16 L70 30 L32 82 Z" {W}/><path d="M18 68 L38 88 M22 84 L12 94" {S} stroke-width="8"/>'
SHIELD = '<path d="M44 12 L72 20 L72 46 C 72 64 58 76 44 84 C 30 76 16 64 16 46 L16 20 Z" fill="#fff"/>'

BUFFS = {
    'attack-up': SWORD + up(80, 62),
    'crit': f'<circle cx="50" cy="50" r="30" {S} stroke-width="8"/><circle cx="50" cy="50" r="13" {S} stroke-width="8"/><path d="M50 6 L50 26 M50 74 L50 94 M6 50 L26 50 M74 50 L94 50" {S} stroke-width="8"/><circle cx="50" cy="50" r="4" {W}/>',
    'attack-speed': f'<path d="M14 26 L40 50 L14 74 M38 26 L64 50 L38 74 M62 26 L88 50 L62 74" {S} stroke-width="10"/>',
    'run-speed': f'<path d="M40 16 L56 16 L56 52 L80 62 C 86 64 88 70 86 76 L86 84 L30 84 L30 66 L40 58 Z" {W}/><path d="M8 50 L28 50 M4 64 L24 64 M12 78 L24 78" {S} stroke-width="8"/>',
    'cast-speed': f'<path d="M18 84 L58 44" {S} stroke-width="10"/>' + star(66, 34, 2.2) + star(30, 26, 0.9) + star(84, 74, 0.8),
    'defence-up': SHIELD + '<path d="M44 24 L44 72" stroke="#000" stroke-width="4"/>' + up(84, 58),
    'hp-up': f'<path d="M50 84 C 20 64 10 48 10 34 C 10 20 20 12 32 12 C 40 12 46 16 50 24 C 54 16 60 12 68 12 C 80 12 90 20 90 34 C 90 48 80 64 50 84 Z" {W}/><path d="M50 32 L50 60 M36 46 L64 46" stroke="#000" stroke-width="8" stroke-linecap="round"/>',
    'mana-up': f'<circle cx="46" cy="54" r="28" {W}/><path d="M34 46 A14 14 0 0 1 46 34" stroke="#000" stroke-width="5" fill="none" stroke-linecap="round"/>' + star(80, 20, 1.3) + star(84, 46, 0.7),
    'food': '<ellipse transform="rotate(-45 60 40)" cx="60" cy="40" rx="30" ry="22" fill="#fff"/><path d="M44 56 L26 74" stroke="#fff" stroke-width="10" stroke-linecap="round"/><circle cx="16" cy="76" r="8" fill="#fff"/><circle cx="24" cy="86" r="8" fill="#fff"/><path d="M52 30 C 60 26 68 28 72 34" stroke="#000" stroke-width="4" fill="none" stroke-linecap="round"/>',
    'potion': f'<path d="M40 10 L60 10 M43 10 L43 34 C 26 40 18 54 22 68 C 26 82 38 90 50 90 C 62 90 74 82 78 68 C 82 54 74 40 57 34 L57 10" {S} stroke-width="8"/><path d="M26 62 C 38 56 62 68 74 60 C 76 76 64 86 50 86 C 36 86 26 78 26 62 Z" {W}/>',
    'elixir': f'<path d="M24 14 L76 14 C 76 40 66 54 50 56 C 34 54 24 40 24 14 Z" {W}/><path d="M50 56 L50 78 M32 86 L68 86" {S} stroke-width="9"/>',
    'exp-up': star(44, 52, 3.6) + up(82, 40),
}

DEBUFFS = {
    'attack-down': SWORD + down(80, 60),
    'bleed': drop(40, 44, 1.75) + drop(76, 40, 0.85) + drop(70, 78, 0.7),
    'blind': f'<path d="M10 50 C 26 26 74 26 90 50 C 74 74 26 74 10 50 Z" {S} stroke-width="7"/><circle cx="50" cy="50" r="11" {W}/><path d="M16 84 L84 16" {S} stroke-width="10"/>',
    'burn': f'<path d="M50 10 C 56 26 74 34 74 58 A24 24 0 0 1 26 58 C 26 46 32 40 36 32 C 38 42 42 46 46 46 C 42 34 44 22 50 10 Z" {W}/><path d="M50 52 C 54 60 60 62 60 70 A10 10 0 0 1 40 70 C 40 64 46 60 50 52 Z" fill="#000"/>',
    'defence-down': SHIELD + '<path d="M44 14 L40 32 L50 42 L38 58 L46 82" stroke="#000" stroke-width="5" fill="none" stroke-linejoin="round"/>' + down(84, 60),
    'freeze': f'<path d="M50 8 L62 40 L56 88 L44 88 L38 40 Z" {W}/><path d="M24 34 L36 56 L36 88 L24 88 L16 58 Z" {W}/><path d="M76 34 L84 58 L76 88 L64 88 L64 56 Z" {W}/><path d="M50 8 L50 88 M24 34 L28 88 M76 34 L72 88" stroke="#000" stroke-width="2.5"/>',
    'poison': f'<path d="M50 16 C 30 16 22 30 22 44 C 22 54 28 60 34 62 L34 72 L66 72 L66 62 C 72 60 78 54 78 44 C 78 30 70 16 50 16 Z" {W}/><circle cx="38" cy="44" r="8" fill="#000"/><circle cx="62" cy="44" r="8" fill="#000"/><path d="M50 52 L45 60 L55 60 Z" fill="#000"/><path d="M42 72 L42 64 M50 72 L50 64 M58 72 L58 64" stroke="#000" stroke-width="3"/>' + drop(50, 88, 0.35),
    'root': chain(45) + chain(-45),
    'silence': f'<path d="M20 26 L80 26 A6 6 0 0 1 86 32 L86 62 A6 6 0 0 1 80 68 L46 68 L30 82 L32 68 L20 68 A6 6 0 0 1 14 62 L14 32 A6 6 0 0 1 20 26 Z" {S} stroke-width="7"/><path d="M14 86 L86 14" {S} stroke-width="10"/>',
    'sleep': ''.join(f'<path transform="translate({x} {y}) scale({s})" d="M-10 -10 L10 -10 L-10 10 L10 10" {S} stroke-width="{8 / s:.1f}"/>' for x, y, s in [(36, 64, 1.6), (62, 40, 1.15), (80, 20, 0.8)]) + f'<path d="M18 86 A 30 30 0 0 0 50 82" {S} stroke-width="7"/>',
    'slow': f'<path d="M30 14 L70 14 M30 86 L70 86" {S} stroke-width="8"/><path d="M34 14 C 34 36 50 40 50 50 C 50 60 34 64 34 86 M66 14 C 66 36 50 40 50 50 C 50 60 66 64 66 86" {S} stroke-width="7"/><path d="M40 80 C 42 70 48 66 50 60 C 52 66 58 70 60 80 Z" {W}/><path d="M43 30 L57 30 C 55 36 51 39 50 42 C 49 39 45 36 43 30 Z" {W}/>',
    'stun': f'<path d="M50 50 m0 -4 a4 4 0 1 1 -4 4 a10 10 0 0 1 10 -10 a16 16 0 0 1 16 16 a22 22 0 0 1 -22 22 a28 28 0 0 1 -28 -28" {S} stroke-width="8"/>' + ''.join(star(x, y, s) for x, y, s in [(78, 22, 1.1), (22, 26, 0.8), (80, 78, 0.7)]),
}


def render(svg, size, tmp):
    src, dst = os.path.join(tmp, 'in.svg'), os.path.join(tmp, 'out.png')
    open(src, 'w').write(svg)
    subprocess.run(['rsvg-convert', '-w', str(size), '-h', str(size), src, '-o', dst], check=True)
    return Image.open(dst).convert('RGBA')


def frame(kind, tmp):
    light, mid, dark, p1, p2, ps, acc, _, _ = KINDS[kind]
    svg = FRAME.format(light=light, mid=mid, dark=dark, p1=p1, p2=p2, ps=ps, acc=acc, edge=EDGE_OPACITY)
    # The black underlay keeps the panel see-through by PANEL_OPACITY without the rim showing through.
    svg = svg.replace('fill="#000" fill-opacity="1"', f'fill="#000" fill-opacity="{PANEL_OPACITY * 0.6}"').replace('fill="url(#panel)"', f'fill="url(#panel)" fill-opacity="{PANEL_OPACITY}"')
    return np.asarray(render(svg, 280, tmp)).astype(float)


def compose(kind, emblem, tmp):
    f = frame(kind, tmp)
    rgb, alpha = f[..., :3], f[..., 3] / 255
    h, w = alpha.shape
    size, cx, cy = 150, w // 2, h // 2
    e = np.asarray(render(f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100">{emblem}</svg>', size, tmp)).astype(float)
    mark = e[..., 3] / 255 * (e[..., :3].mean(axis=2) / 255)
    canvas = np.zeros((h, w))
    canvas[cy - size // 2:cy - size // 2 + size, cx - size // 2:cx - size // 2 + size] = mark
    glow = np.asarray(Image.fromarray((canvas * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(9))).astype(float) / 255
    g = np.clip(glow * 2.0, 0, 1)[..., None]
    glow_colour, core = np.array(KINDS[kind][7]), np.array(KINDS[kind][8])
    # Over a see-through panel, the glow and emblem add their own cover.
    lit = rgb * (1 - g * 0.7) + glow_colour * g * 0.7
    c = canvas[..., None]
    lit = lit * (1 - c) + core * c
    a = np.maximum(alpha, np.clip(canvas + glow * 0.8, 0, 1))
    image = Image.fromarray(np.dstack([np.clip(lit, 0, 255), a * 255]).astype(np.uint8), 'RGBA')
    return image.resize((96, 96), Image.LANCZOS)


def main():
    with tempfile.TemporaryDirectory() as tmp:
        for name, emblem in DEBUFFS.items():
            out = os.path.join(ROOT, 'assets', 'debuffs')
            os.makedirs(out, exist_ok=True)
            compose('red', emblem, tmp).save(os.path.join(out, name + '.png'))
        for kind in ('gold', 'cyan', 'green'):
            out = os.path.join(ROOT, 'assets', 'buffs', kind)
            os.makedirs(out, exist_ok=True)
            for name, emblem in BUFFS.items():
                compose(kind, emblem, tmp).save(os.path.join(out, name + '.png'))
    print(f'{len(DEBUFFS)} debuffs, {3 * len(BUFFS)} buffs')


if __name__ == '__main__':
    main()
