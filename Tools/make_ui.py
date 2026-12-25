"""
Creates the interface art: English/Hindi strings, pre-shaped Hindi text images, button icons
and the printable alignment marker.

Unity's built-in UI text cannot join Devanagari letters correctly, so every Hindi string is
drawn here with proper shaping (Pillow + libraqm, font Noto Sans Devanagari, SIL OFL 1.1).

  python3 Tools/make_ui.py <project root>
"""
import json, math, os, random, re, shutil, sys
from PIL import Image, ImageDraw, ImageFont, features

ROOT = sys.argv[1]
RES = os.path.join(ROOT, "Assets/Resources")
FONT = "/usr/share/fonts/truetype/noto/NotoSansDevanagari-Bold.ttf"
LATIN_FONT = "/usr/share/fonts/truetype/noto/NotoSans-Bold.ttf"
assert features.check("raqm"), "Pillow needs libraqm to shape Hindi"


def strings():
    rows = []
    with open(os.path.join(ROOT, "Tools/strings.tsv"), encoding="utf-8") as f:
        for line in f:
            if line.strip():
                key, en, hi = line.rstrip("\n").split("\t")
                rows.append((key, en, hi))
    return rows


LATIN = re.compile(r"([A-Za-z0-9_]+(?:[.\-'][A-Za-z0-9_]+)*)")


class Mixed:
    """The Devanagari font has no Latin letters, so English words inside Hindi use Noto Sans."""

    def __init__(self, size):
        self.hi = ImageFont.truetype(FONT, size, layout_engine=ImageFont.Layout.RAQM)
        self.latin = ImageFont.truetype(LATIN_FONT, size, layout_engine=ImageFont.Layout.RAQM)

    def runs(self, text):
        return [(part, self.latin if i % 2 else self.hi) for i, part in enumerate(LATIN.split(text)) if part]

    def length(self, draw, text):
        return sum(draw.textlength(part, font=font) for part, font in self.runs(text))

    def draw(self, draw, centre, baseline, text, fill):
        x = centre - self.length(draw, text) / 2
        for part, font in self.runs(text):
            draw.text((x, baseline), part, font=font, fill=fill, anchor="ls")
            x += draw.textlength(part, font=font)


def wrap(draw, text, font, width):
    lines, current = [], ""
    for word in text.split():
        trial = (current + " " + word).strip()
        if current and font.length(draw, trial) > width:
            lines.append(current)
            current = word
        else:
            current = trial
    return lines + [current]


def hindi():
    out = os.path.join(RES, "Loc/hi")
    shutil.rmtree(out, ignore_errors=True)
    os.makedirs(out)
    font = Mixed(64)
    probe = ImageDraw.Draw(Image.new("RGBA", (1, 1)))
    line_height = 100                              # text size 64 -> one line is 100 px tall
    for key, _, hi in strings():
        lines = wrap(probe, hi, font, 1500)
        width = int(max(font.length(probe, s) for s in lines)) + 24
        image = Image.new("RGBA", (width, line_height * len(lines)), (255, 255, 255, 0))
        draw = ImageDraw.Draw(image)
        for i, s in enumerate(lines):
            font.draw(draw, width / 2, i * line_height + 70, s, (255, 255, 255, 255))
        image.save(os.path.join(out, key + ".png"), optimize=True)


def english():
    data = {"items": [{"k": k, "en": en} for k, en, _ in strings()]}
    with open(os.path.join(RES, "Loc/strings.json"), "w", encoding="utf-8") as f:
        json.dump(data, f, ensure_ascii=False, indent=0)


# ------------------------------------------------------------------ icons (white, drawn here)

S = 512


def canvas():
    image = Image.new("RGBA", (S, S), (255, 255, 255, 0))
    return image, ImageDraw.Draw(image)


W = (255, 255, 255, 255)
CLEAR = (255, 255, 255, 0)


def poly(d, pts, fill=W):
    d.polygon([(x * S, y * S) for x, y in pts], fill=fill)


def line(d, pts, width, fill=W):
    p = [(x * S, y * S) for x, y in pts]
    d.line(p, fill=fill, width=int(width * S), joint="curve")
    r = width * S / 2
    for x, y in (p[0], p[-1]):
        d.ellipse([x - r, y - r, x + r, y + r], fill=fill)


def disc(d, x, y, r, fill=W):
    d.ellipse([(x - r) * S, (y - r) * S, (x + r) * S, (y + r) * S], fill=fill)


def ring(d, x, y, r, width, fill=W):
    d.ellipse([(x - r) * S, (y - r) * S, (x + r) * S, (y + r) * S], outline=fill, width=int(width * S))


def rounded(d, x0, y0, x1, y1, r, fill=W):
    d.rounded_rectangle([x0 * S, y0 * S, x1 * S, y1 * S], radius=r * S, fill=fill)


def star(d, x, y, outer, inner, points, fill=W, turn=0.0):
    pts = []
    for i in range(points * 2):
        a = math.pi * i / points - math.pi / 2 + turn
        r = outer if i % 2 == 0 else inner
        pts.append((x + math.cos(a) * r, y + math.sin(a) * r))
    poly(d, pts, fill)


def chevrons(d, up, count=2):
    for i in range(count):
        y = 0.3 + i * 0.26
        if up:
            line(d, [(.22, y + .18), (.5, y - .06), (.78, y + .18)], .11)
        else:
            line(d, [(.22, y - .04), (.5, y + .2), (.78, y - .04)], .11)


def punch(d):
    for i, x in enumerate((.22, .37, .52, .67)):
        rounded(d, x, .2, x + .13, .5, .065)
    rounded(d, .22, .43, .8, .72, .1)
    rounded(d, .18, .5, .55, .62, .06, CLEAR)
    rounded(d, .15, .52, .53, .60, .04)
    rounded(d, .34, .74, .68, .86, .03)


def kick(d):
    line(d, [(.24, .18), (.45, .52)], .17)
    line(d, [(.45, .52), (.72, .66)], .14)
    poly(d, [(.66, .55), (.9, .5), (.92, .66), (.72, .76)])
    for y in (.3, .44):
        line(d, [(.68, y), (.86, y - .06)], .04)


def shield_shape(d, fill=True):
    pts = [(.5, .1), (.82, .22), (.78, .6), (.5, .9), (.22, .6), (.18, .22)]
    if fill:
        poly(d, pts)
    else:
        line(d, pts + pts[:1], .07)


def block(d):
    shield_shape(d)
    line(d, [(.5, .24), (.5, .74)], .07, CLEAR)


def shield(d):
    shield_shape(d, False)
    star(d, .5, .46, .2, .08, 4)


def dodge(d):
    for i, x in enumerate((.18, .34)):
        ring(d, x + .14, .5, .18, .035, (255, 255, 255, 90 + 60 * i))
    disc(d, .68, .5, .18)


def boost(d):
    poly(d, [(.56, .06), (.22, .56), (.45, .56), (.38, .94), (.78, .4), (.54, .4)])


def dash(d):
    poly(d, [(.5, .2), (.88, .5), (.5, .8), (.5, .62), (.34, .62), (.34, .38), (.5, .38)])
    for y in (.34, .5, .66):
        line(d, [(.08, y), (.24, y)], .055)


def fly(d):
    poly(d, [(.5, .34), (.96, .16), (.84, .44), (.9, .44), (.74, .62), (.8, .62), (.5, .7)])
    poly(d, [(.5, .34), (.04, .16), (.16, .44), (.1, .44), (.26, .62), (.2, .62), (.5, .7)])
    disc(d, .5, .3, .09)


def land(d):
    line(d, [(.5, .12), (.5, .56)], .12)
    poly(d, [(.26, .46), (.74, .46), (.5, .72)])
    line(d, [(.18, .86), (.82, .86)], .09)


def ball(d):
    disc(d, .58, .46, .26)
    disc(d, .52, .4, .09, (255, 255, 255, 120))
    for y, x in ((.34, .06), (.5, .02), (.66, .1)):
        line(d, [(x + .02, y + .08), (x + .22, y)], .05)


def blast(d):
    star(d, .5, .5, .46, .24, 8)
    disc(d, .5, .5, .13, CLEAR)
    disc(d, .5, .5, .08)


def beam(d):
    disc(d, .24, .5, .18)
    poly(d, [(.24, .36), (.96, .28), (.96, .72), (.24, .64)])
    line(d, [(.3, .5), (.94, .5)], .07, CLEAR)


def wave(d):
    for i, r in enumerate((.2, .36, .52)):
        d.arc([(.1 - r) * S, (.5 - r) * S, (.1 + r + .25) * S, (.5 + r) * S], -60, 60, fill=W, width=int(.08 * S))


def shock(d):
    disc(d, .5, .5, .12)
    ring(d, .5, .5, .28, .05)
    for i in range(8):
        a = i * math.pi / 4
        line(d, [(.5 + .34 * math.cos(a), .5 + .34 * math.sin(a)), (.5 + .46 * math.cos(a), .5 + .46 * math.sin(a))], .06)


def ultimate(d):
    star(d, .5, .52, .47, .2, 5)
    disc(d, .5, .53, .1, CLEAR)
    star(d, .5, .53, .09, .04, 5)


def aura(d):
    disc(d, .5, .34, .11)
    poly(d, [(.32, .9), (.38, .52), (.62, .52), (.68, .9)])
    for s in (-1, 1):
        line(d, [(.5 + s * .36, .86), (.5 + s * .28, .6), (.5 + s * .38, .42), (.5 + s * .22, .14)], .055)


def charge(d):
    ring(d, .5, .5, .42, .06)
    poly(d, [(.56, .16), (.32, .54), (.47, .54), (.43, .84), (.69, .44), (.53, .44)])


def powers(d):
    for x, y in ((.3, .3), (.7, .3), (.3, .7), (.7, .7)):
        star(d, x, y, .19, .07, 4)


def pause(d):
    rounded(d, .26, .18, .42, .82, .04)
    rounded(d, .58, .18, .74, .82, .04)


def arrow(d):
    poly(d, [(.5, .06), (.9, .66), (.5, .5), (.1, .66)])


ICONS = dict(punch=punch, kick=kick, block=block, shield=shield, dodge=dodge, boost=boost, dash=dash, fly=fly, land=land,
             up=lambda d: chevrons(d, True), down=lambda d: chevrons(d, False), ball=ball, blast=blast, beam=beam,
             wave=wave, shock=shock, ultimate=ultimate, aura=aura, charge=charge, powers=powers, pause=pause, arrow=arrow)


def icons():
    out = os.path.join(RES, "Icons")
    os.makedirs(out, exist_ok=True)
    for name, draw in ICONS.items():
        image, d = canvas()
        draw(d)
        image.resize((128, 128), Image.LANCZOS).save(os.path.join(out, name + ".png"), optimize=True)


# ------------------------------------------------------------------ alignment marker

def marker():
    """A busy, non repeating pattern that ARCore can recognise. Print it about 20 cm wide."""
    rng = random.Random(20261224)
    size = 1024
    image = Image.new("RGB", (size, size), (255, 255, 255))
    d = ImageDraw.Draw(image)
    for _ in range(520):
        x, y = rng.uniform(40, size - 40), rng.uniform(40, size - 40)
        r = rng.uniform(10, 46)
        shade = rng.choice([0, 0, 40, 90, 160])
        colour = (shade, shade, shade)
        kind = rng.randrange(3)
        if kind == 0:
            d.polygon([(x + rng.uniform(-r, r), y + rng.uniform(-r, r)) for _ in range(3)], fill=colour)
        elif kind == 1:
            d.rectangle([x - r / 2, y - r / 3, x + r / 2, y + r / 3], fill=colour)
        else:
            d.line([x - r, y - rng.uniform(-r, r), x + r, y + rng.uniform(-r, r)], fill=colour, width=rng.randint(3, 9))
    d.rectangle([0, 0, size - 1, size - 1], outline=(0, 0, 0), width=28)
    d.polygon([(450, 60), (574, 60), (512, 8)], fill=(200, 0, 0))     # this edge faces away from the host
    os.makedirs(os.path.join(RES, "Marker"), exist_ok=True)
    image.save(os.path.join(RES, "Marker/arena_marker.png"), optimize=True)
    os.makedirs(os.path.join(ROOT, "Documentation"), exist_ok=True)
    image.save(os.path.join(ROOT, "Documentation/PRINT_arena_marker_20cm.png"), dpi=(130, 130), optimize=True)


english()
hindi()
icons()
marker()
print(len(strings()), "strings,", len(ICONS), "icons")
