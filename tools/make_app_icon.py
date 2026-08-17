"""
Lanternfish app icon, v2 (Noah: "ditch that icon and just do LF and add the
little lantern bulb to the top of the L"). Two blocky letterforms, drawn as
plain rectangles (no font dependency, no font-rendering quirks at 24px), with
a small glowing bulb sitting on top of the L's vertical stroke.

Same palette as v1 - background #07100C, ink #EAF2ED, accent #5FB981 (the
mockups' fixed stand-in for the live SystemAccentColor, since a shipped PNG
can't be theme-reactive).
"""
from PIL import Image, ImageDraw, ImageFilter
import os

BG = (7, 16, 12, 255)
INK = (234, 242, 237, 255)
GLOW = (140, 240, 180, 255)
GLOW_EDGE = (95, 185, 129, 255)


def draw_mark(size):
    S = size * 4
    img = Image.new("RGBA", (S, S), BG)

    # Letterform grid: L and F as blocky rectangles, monospace-ish, centred
    # as a pair. Stroke thickness and letter proportions are tuned by eye to
    # stay readable at 24px, not modeled on a real typeface.
    stroke = S * 0.115
    letter_h = S * 0.46
    gap = S * 0.09
    l_w = S * 0.20
    f_w = S * 0.20

    total_w = l_w + gap + f_w
    x0 = (S - total_w) / 2
    y0 = S * 0.50 - letter_h / 2 + S * 0.03  # nudged down to leave room for the bulb above

    d = ImageDraw.Draw(img)

    # --- L ---
    lx = x0
    d.rectangle([lx, y0, lx + stroke, y0 + letter_h], fill=INK)
    d.rectangle([lx, y0 + letter_h - stroke, lx + l_w, y0 + letter_h], fill=INK)

    # --- F ---
    fx = x0 + l_w + gap
    d.rectangle([fx, y0, fx + stroke, y0 + letter_h], fill=INK)
    d.rectangle([fx, y0, fx + f_w, y0 + stroke], fill=INK)
    mid_y = y0 + letter_h * 0.42
    d.rectangle([fx, mid_y, fx + f_w * 0.82, mid_y + stroke], fill=INK)

    # --- lantern bulb on top of the L's vertical stroke ---
    bulb_cx = lx + stroke / 2
    bulb_cy = y0 - S * 0.075
    bulb_r = S * 0.075

    # short stalk connecting the bulb down to the letter
    d.rectangle([bulb_cx - stroke * 0.22, bulb_cy + bulb_r * 0.35, bulb_cx + stroke * 0.22, y0],
                fill=GLOW_EDGE)

    glow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gd.ellipse([bulb_cx - bulb_r * 2.3, bulb_cy - bulb_r * 2.3,
                bulb_cx + bulb_r * 2.3, bulb_cy + bulb_r * 2.3], fill=(*GLOW[:3], 140))
    glow = glow.filter(ImageFilter.GaussianBlur(S * 0.035))
    img = Image.alpha_composite(img, glow)

    d = ImageDraw.Draw(img)
    d.ellipse([bulb_cx - bulb_r, bulb_cy - bulb_r, bulb_cx + bulb_r, bulb_cy + bulb_r], fill=GLOW)
    core_r = bulb_r * 0.42
    d.ellipse([bulb_cx - core_r, bulb_cy - core_r, bulb_cx + core_r, bulb_cy + core_r],
               fill=(255, 255, 255, 255))

    return img.resize((size, size), Image.LANCZOS)


def save_square(path, size, pad_frac=0.0, transparent_bg=False):
    mark = draw_mark(int(size * (1 - pad_frac * 2)))
    canvas = Image.new("RGBA", (size, size), (0, 0, 0, 0) if transparent_bg else BG)
    off = (size - mark.width) // 2
    canvas.alpha_composite(mark, (off, off))
    canvas.save(path)
    print("wrote", path, canvas.size)


def save_wide(path, w, h):
    canvas = Image.new("RGBA", (w, h), BG)
    mark = draw_mark(int(h * 0.82))
    off_y = (h - mark.height) // 2
    off_x = (w - h) // 2 + (h - mark.width) // 2
    canvas.alpha_composite(mark, (off_x, off_y))
    canvas.save(path)
    print("wrote", path, canvas.size)


# Repo-relative so this runs on any checkout: tools/ -> repo root -> the app's Assets folder.
OUT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))),
                   "Lanternfish", "Assets")

save_square(os.path.join(OUT, "Square44x44Logo.scale-200.png"), 88, pad_frac=0.06)
save_square(os.path.join(OUT, "Square44x44Logo.targetsize-24_altform-unplated.png"), 24, pad_frac=0.02, transparent_bg=True)
save_square(os.path.join(OUT, "Square150x150Logo.scale-200.png"), 300, pad_frac=0.06)
save_square(os.path.join(OUT, "StoreLogo.png"), 50, pad_frac=0.05)
save_square(os.path.join(OUT, "LockScreenLogo.scale-200.png"), 48, pad_frac=0.08, transparent_bg=True)
save_wide(os.path.join(OUT, "Wide310x150Logo.scale-200.png"), 620, 300)

splash = Image.new("RGBA", (1240, 600), BG)
mark = draw_mark(340)
splash.alpha_composite(mark, ((1240 - mark.width) // 2, (600 - mark.height) // 2 - 10))
splash.save(os.path.join(OUT, "SplashScreen.scale-200.png"))
print("wrote SplashScreen.scale-200.png", splash.size)
