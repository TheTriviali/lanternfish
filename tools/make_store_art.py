"""
Temporary Store marketing art: a 9:16 poster with the full "Lanternfish"
wordmark (lantern bulb replacing the dot of the "i"), and a re-export of the
existing LF+bulb app icon as 1:1 box art at high resolution.

Not app assets (nothing here touches XboxMusicPlayer/Assets or the manifest) -
these are Partner Center store-listing images, generated to a scratch folder.

⚠ The wordmark is set with U+0131 LATIN SMALL LETTER DOTLESS I, verified present
in Segoe UI Bold, so the bulb REPLACES the dot instead of being drawn over it.
The first version drew the normal "i" and then erased its dot with an opaque
background-colored rectangle - which also painted over the ambient glow behind
the text and read as a hard black box around the lantern. Erasing is the bug;
never reintroduce it. Layer order below is background -> ambient glow -> text ->
bulb glow -> bulb, so nothing opaque ever lands on top of the glow.
"""
from PIL import Image, ImageDraw, ImageFont, ImageFilter
import os

BG = (7, 16, 12, 255)            # #07100C, the app's own background
INK = (234, 242, 237, 255)       # #EAF2ED
GLOW = (140, 240, 180, 255)      # bright lure core
GLOW_EDGE = (95, 185, 129, 255)  # #5FB981 accent

FONT_PATH = r"C:\Windows\Fonts\segoeuib.ttf"  # Segoe UI Bold - matches the platform's own type
DOTLESS_I = "\u0131"


def draw_lf_mark(size):
    """The existing LF + lantern-bulb app icon (make_icon2.py), redrawn at `size`."""
    S = size * 4
    img = Image.new("RGBA", (S, S), BG)

    stroke = S * 0.115
    letter_h = S * 0.46
    gap = S * 0.09
    l_w = S * 0.20
    f_w = S * 0.20

    total_w = l_w + gap + f_w
    x0 = (S - total_w) / 2
    y0 = S * 0.50 - letter_h / 2 + S * 0.03

    d = ImageDraw.Draw(img)

    lx = x0
    d.rectangle([lx, y0, lx + stroke, y0 + letter_h], fill=INK)
    d.rectangle([lx, y0 + letter_h - stroke, lx + l_w, y0 + letter_h], fill=INK)

    fx = x0 + l_w + gap
    d.rectangle([fx, y0, fx + stroke, y0 + letter_h], fill=INK)
    d.rectangle([fx, y0, fx + f_w, y0 + stroke], fill=INK)
    mid_y = y0 + letter_h * 0.42
    d.rectangle([fx, mid_y, fx + f_w * 0.82, mid_y + stroke], fill=INK)

    bulb_cx = lx + stroke / 2
    bulb_cy = y0 - S * 0.075
    bulb_r = S * 0.075

    d.rectangle([bulb_cx - stroke * 0.22, bulb_cy + bulb_r * 0.35, bulb_cx + stroke * 0.22, y0],
                fill=GLOW_EDGE)

    # Two-pass glow: a wide soft halo plus a tighter brighter bloom. One pass
    # reads flat; this is the "glow up" pass and it costs nothing.
    glow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gd.ellipse([bulb_cx - bulb_r * 2.6, bulb_cy - bulb_r * 2.6,
                bulb_cx + bulb_r * 2.6, bulb_cy + bulb_r * 2.6], fill=(*GLOW[:3], 90))
    glow = glow.filter(ImageFilter.GaussianBlur(S * 0.045))
    img = Image.alpha_composite(img, glow)

    glow2 = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    g2 = ImageDraw.Draw(glow2)
    g2.ellipse([bulb_cx - bulb_r * 1.45, bulb_cy - bulb_r * 1.45,
                bulb_cx + bulb_r * 1.45, bulb_cy + bulb_r * 1.45], fill=(*GLOW[:3], 150))
    glow2 = glow2.filter(ImageFilter.GaussianBlur(S * 0.018))
    img = Image.alpha_composite(img, glow2)

    d = ImageDraw.Draw(img)
    d.ellipse([bulb_cx - bulb_r, bulb_cy - bulb_r, bulb_cx + bulb_r, bulb_cy + bulb_r], fill=GLOW)
    core_r = bulb_r * 0.42
    d.ellipse([bulb_cx - core_r, bulb_cy - core_r, bulb_cx + core_r, bulb_cy + core_r],
              fill=(255, 255, 255, 255))

    return img.resize((size, size), Image.LANCZOS)


def make_box_art(path, size):
    mark = draw_lf_mark(int(size * 0.82))
    canvas = Image.new("RGB", (size, size), BG[:3])
    off = (size - mark.width) // 2
    canvas.paste(mark, (off, off), mark)
    canvas.save(path, "PNG")
    print("wrote", path, canvas.size, f"{os.path.getsize(path)/1024:.0f} KB")


def make_poster(path, w, h):
    """
    9:16 poster: the full "Lanternfish" wordmark centered, lantern bulb standing
    in for the dot of the "i". Supersampled 2x then downsampled so the type edges
    and the glow ramps are both clean at export size.
    """
    SS = 2
    W, H = w * SS, h * SS
    word = "Lanternf" + DOTLESS_I + "sh"
    i_index = word.index(DOTLESS_I)

    canvas = Image.new("RGBA", (W, H), BG)
    probe = ImageDraw.Draw(canvas)

    # Size the type to fill ~80% of the poster width.
    target_w = W * 0.80
    size_px = 40
    font = ImageFont.truetype(FONT_PATH, size_px)
    while size_px < 4000:
        bbox = probe.textbbox((0, 0), word, font=font)
        if bbox[2] - bbox[0] >= target_w:
            break
        size_px += 4
        font = ImageFont.truetype(FONT_PATH, size_px)

    bbox = probe.textbbox((0, 0), word, font=font)
    tw, th = bbox[2] - bbox[0], bbox[3] - bbox[1]
    x0 = (W - tw) / 2 - bbox[0]
    y0 = (H - th) / 2 - bbox[1]

    # Where the dot would have been: horizontally centered on the dotless-i's
    # advance, vertically between the dotted "i"'s ascender top and the x-height.
    i_start = probe.textlength(word[:i_index], font=font)
    i_end = probe.textlength(word[:i_index + 1], font=font)
    i_cx = x0 + (i_start + i_end) / 2
    i_adv = i_end - i_start

    top_dotted = probe.textbbox((0, 0), "i", font=font)[1]      # includes the dot
    top_xheight = probe.textbbox((0, 0), DOTLESS_I, font=font)[1]  # stem only
    dot_cy = y0 + (top_dotted + top_xheight) / 2

    bulb_r = i_adv * 0.58
    stalk_w = i_adv * 0.17
    stem_top = y0 + top_xheight

    # --- ambient: lantern light spilling behind the wordmark, under the text ---
    ambient = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    ad = ImageDraw.Draw(ambient)
    amb_r = th * 1.9
    ad.ellipse([i_cx - amb_r, dot_cy - amb_r, i_cx + amb_r, dot_cy + amb_r],
               fill=(*GLOW[:3], 34))
    ambient = ambient.filter(ImageFilter.GaussianBlur(amb_r * 0.42))
    canvas = Image.alpha_composite(canvas, ambient)

    # --- the wordmark itself, on its own layer ---
    text_layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    ImageDraw.Draw(text_layer).text((x0, y0), word, font=font, fill=INK)
    canvas = Image.alpha_composite(canvas, text_layer)

    # --- bulb glow (two passes, wide then tight) ---
    glow = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gd.ellipse([i_cx - bulb_r * 3.0, dot_cy - bulb_r * 3.0,
                i_cx + bulb_r * 3.0, dot_cy + bulb_r * 3.0], fill=(*GLOW[:3], 78))
    glow = glow.filter(ImageFilter.GaussianBlur(bulb_r * 0.95))
    canvas = Image.alpha_composite(canvas, glow)

    glow2 = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    g2 = ImageDraw.Draw(glow2)
    g2.ellipse([i_cx - bulb_r * 1.6, dot_cy - bulb_r * 1.6,
                i_cx + bulb_r * 1.6, dot_cy + bulb_r * 1.6], fill=(*GLOW[:3], 150))
    glow2 = glow2.filter(ImageFilter.GaussianBlur(bulb_r * 0.3))
    canvas = Image.alpha_composite(canvas, glow2)

    # --- stalk + bulb + hot core ---
    top = ImageDraw.Draw(canvas)
    top.rectangle([i_cx - stalk_w / 2, dot_cy, i_cx + stalk_w / 2, stem_top + i_adv * 0.1],
                  fill=GLOW_EDGE)
    top.ellipse([i_cx - bulb_r, dot_cy - bulb_r, i_cx + bulb_r, dot_cy + bulb_r], fill=GLOW)
    core_r = bulb_r * 0.40
    top.ellipse([i_cx - core_r, dot_cy - core_r, i_cx + core_r, dot_cy + core_r],
                fill=(255, 255, 255, 255))

    out = canvas.convert("RGB").resize((w, h), Image.LANCZOS)
    out.save(path, "PNG")
    print("wrote", path, (w, h), f"{os.path.getsize(path)/1024:.0f} KB")


# Repo-relative: writes into tools/store-art/, which is gitignored - these are
# listing images regenerated on demand, not build assets.
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "store-art")
os.makedirs(OUT, exist_ok=True)

make_poster(os.path.join(OUT, "lanternfish-poster-9x16.png"), 1440, 2160)
make_box_art(os.path.join(OUT, "lanternfish-boxart-1x1.png"), 2160)
