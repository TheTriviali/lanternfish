# Lanternfish

**Your music. Your Xbox. Front and center — even behind your game.**

Lanternfish is a free, open-source music player for Xbox Series S|X, built for people who
source their own music instead of renting it. Plug in a USB drive full of FLAC or point it at
your Jellyfin, Emby, or Subsonic/OpenSubsonic server (or a friend's) and listen while you
play — playback keeps running in the background while a game owns the screen, just like
the big players' apps.

---

## What it does

- **Background playback** — music keeps playing while you game. Guide-heavy, glanceable, controller-first.
- **GPU music visualizer** — 35 HLSL scenes rendered on the console's GPU, from plasma vortices to cymatic patterns. Full-screen or behind the player.
- **Equalizer** — multi-band parametric EQ with preamp and presets, applied to everything you play.
- **Jellyfin, Emby, Subsonic & OpenSubsonic** — connect to self-hosted servers on your network or over the internet. Quick Connect supported where the server offers it.
- **USB & local files** — plug in an exFAT drive and go; no copying to console storage required.
- **Synchronized lyrics** — timed, line-by-line lyrics from your server (Jellyfin 10.9+ lyrics plugin, OpenSubsonic `getLyrics`), with an optional LRCLIB lookup when your server has none.
- **Playlists, Likes, and Queue** — multi-source playlists mixing local files and streams, a Liked Songs library, and a full playback queue with Play Next / Add to Queue.
- **A real library experience** — albums, artists, songs, and search merged across every source into one library, not one folder per origin.
- **Stream quality reporting** — see what a source actually sends (codec, direct stream vs. server transcode) per track.

## Getting your music in

**USB (simplest):** Put music on a USB drive (exFAT recommended) and plug it into the
console. If Xbox offers to format the drive "for games and apps," **decline** — that wipes
it. Supported formats: MP3, FLAC, M4A/AAC, OGG Vorbis, Opus, WAV.

**From a server (best experience):** Run Jellyfin, Emby, Navidrome, or any
Subsonic/OpenSubsonic-compatible server on a PC or NAS, hand Lanternfish the address and a
login, and your whole library appears — art, lyrics, and all. No server? A friend's works
too; sources and saved logins are kept separate per console profile.

## Why not DLNA, or the built-in player?

DLNA exposes *files*; Lanternfish manages a *library*. Your music is the same experience
whether it's on a drive or three servers at once — one search, one queue, likes and
playlists that span sources, lyrics, EQ, and a visualizer. And unlike a general-purpose
media player app, Lanternfish is music-first: every screen is built around albums, artists,
and songs rather than a file browser that also plays video.

## Status: alpha — 0.7.0

Lanternfish is on the Microsoft Store now, free and ad-free. As of August 2026 the heavy
feature work is winding down: the library, player, visualizer, EQ, and lyrics are all built,
and the effort is shifting from *adding* to *proving* — a lot of what's here works but hasn't
yet been through a full pass on real hardware against real libraries.

That's what the alpha label is for, and it stays until the quality bar is genuinely met.
Expect bugs, expect change, and **run it and break it** — reports are how it gets good.

**Versioning:** `0.7.x` is alpha, `0.8.x` beta, `0.9.x` release candidate, `1.0.0` release.
Patch releases within a stage are `0.7.1`, `0.7.2`, and so on.

**When reporting issues**, say clearly whether you were on an **Xbox or a PC**, and which
kind of source (USB, Jellyfin, Emby, Subsonic/OpenSubsonic). The Xbox is the priority
platform; PC reports are welcome but get triaged second.

## For developers

Lanternfish is C# / UWP (.NET Native), MIT-licensed. The audio DSP core and library logic
live in portable, unit-tested assemblies; the visualizer renderer is a native D3D11 DLL
with HLSL scenes compiled at build time. See [`AGENTS.md`](AGENTS.md) for architecture,
conventions, and build instructions.

- Source: https://github.com/TheTriviali/lanternfish
- Privacy policy: https://gist.github.com/TheTriviali/a17ed7ab742b24b5e707d7504e487108
- License: [MIT](LICENSE) · [third-party notices](LICENSE-THIRD-PARTY.md)
