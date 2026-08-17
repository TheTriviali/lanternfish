# tools/

Small generators kept in the repo so the art they produce is reproducible rather than being a
set of PNGs nobody can regenerate. Both are plain Python 3 + Pillow (`pip install pillow`),
run directly, no build integration — deliberately **not** wired into MSBuild, since the app's
icon should change when someone decides it should, not on every build.

Both use `C:\Windows\Fonts\` and the app's own palette from `XboxMusicPlayer/Styles/Palette.xaml`
(`#07100C` background, `#EAF2ED` ink, `#5FB981` accent). A shipped PNG can't read the live
`SystemAccentColor`, so the fixed accent is the same stand-in the static mockups already use.

## `make_app_icon.py`

Regenerates **every manifest-referenced app icon** into `XboxMusicPlayer/Assets/` — the
`Square44x44Logo` (plus its 24px unplated variant), `Square150x150Logo`, `Wide310x150Logo`,
`StoreLogo`, `LockScreenLogo`, and `SplashScreen`.

The mark is blocky **"LF"** letterforms with a glowing lantern bulb on the L's stem. The letters
are drawn as plain rectangles rather than set in a font on purpose — it keeps the 24px taskbar
glyph legible and avoids font-rendering differences between machines.

⚠ **This overwrites the shipped assets.** It currently reproduces them exactly; if you change the
mark, rebuild both configurations afterwards so the new PNGs are packaged, and check the 24px
output specifically — that size is where a logo change usually falls apart.

## `make_store_art.py`

Generates **Partner Center listing images** into `tools/store-art/` (gitignored — regenerate on
demand): a 9:16 poster (1440×2160) with the full "Lanternfish" wordmark, and 1:1 box art
(2160×2160) reusing the app-icon mark.

⚠ The wordmark is set with **U+0131 LATIN SMALL LETTER DOTLESS I**, so the lantern bulb *replaces*
the dot of the "i". The first version drew a normal "i" and erased its dot with an opaque
background-colored rectangle — which also painted over the ambient glow behind the text and read
as a hard black box around the lantern. **Erasing is the bug; don't reintroduce it.** Layer order
is background → ambient glow → text → bulb glow → bulb, so nothing opaque ever lands on the glow.

These are explicitly **temporary placeholder art**, not a design pass.
