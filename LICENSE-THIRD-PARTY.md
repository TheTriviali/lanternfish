# Third-party assets

Per `CLAUDE.md`/`design/player-vnext-spec.md` §2.2: record the origin/license of every
moved or adapted SVG before public distribution. This file is that record.

## Visualizer wand hero (Player, `NowPlayingPage.xaml`, `VisualizerButton`)

- **Original work:** "Magic Wand with Sparkles" icon
- **Set:** Stash Icons
- **Author:** Pingback LLC
- **Source:** https://github.com/stash-ui/icons (distributed via https://iconify.design)
- **License:** MIT — https://github.com/stash-ui/icons/blob/master/LICENSE
- **Use in Lanternfish:** the shipped glyph is **not** the original SVG. It is a redraw of
  the same composition (a diagonal wand with three sparkle stars in the same relative
  positions) as solid filled masses instead of outline strokes, sized for the app's 48 epx
  ribbon-hero geometry. The outline original read as a different, thinner icon style than
  its solid Play/Aa neighbors once measured at real size — see `ROADMAP.md` N2 and
  `CHANGELOG.md`'s 2026-08-14 N2 entry for the render tests that led to the redraw.
- **MIT permits this modification.** This notice satisfies the license's attribution
  requirement for the derived composition.

```
MIT License

Copyright (c) Pingback LLC

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
