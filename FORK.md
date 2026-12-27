# This fork

`main` is the same as [Kipping0/Kippix](https://github.com/Kipping0/Kippix) `main`.

`sax` is what runs on my ROG Xbox Ally X: upstream plus the branches below, merged. Each branch is one change on top of upstream, so it can be dropped as soon as upstream has it.

| Branch | What it does | Upstream |
|---|---|---|
| `fix/switcher-shows-playnite` | The Xbox task switcher shows Playnite's screen, not a white window | not reported yet |
| `fix/switch-to-after-close` | The game page goes back to Play as soon as a game has closed, not 20 s later | not reported yet |
| `fix/x-starts-from-rows` | X starts a game from the rows under the games | not reported yet |
| `feat/browser-own-controls` | Media: the browser can be left to the device's own controls | not reported yet |
| `perf/mosaic-queue-ahead-priority` | Mosaic builds off-screen buffer rows at ApplicationIdle so visible covers bind first | not reported yet |
| `perf/bg-hidden-fade-gc` | Stops background FadeImages from forcing UI-thread GC pauses (keeping smooth crossfades) and debounces background preload | not reported yet |
| `perf/cover-cache-and-ambient` | Decodes shuffled covers at physical screen width, binds cached covers before frame 1, keeps screensaver logos out of cache | not reported yet |
| `perf/skip-idle-switch-stalls` | Skips unneeded extra-row rebuilds, closed game-page blank scans, and hidden home video behind Mosaic | not reported yet |
| `feat/cast-screen` | Quick settings: Cast screen row opens the Windows wireless display flyout in Xbox FSE | not reported yet |
| `feat/links-addon` | KippixLinks, a separate add-on that puts my own links in the top bar | stays here |
| `perf/10wh-*`, `perf/snappy-*` | 40 performance and responsiveness branches covering UI stalls, startup/scan caches, idle CPU, HTTP timeouts/gzip, memory caps, async KippixLinks saves, and home-screen cover/background/logo/glow responsiveness (PRs #23–#62) | not reported yet |
| `fix/sound-logo-snap-and-glow` | One sound per filter switch, game-page logo sized on first frame, and Kippix outer glow follows game accent (PR #63) | not reported yet |
| `perf/bg-stage-tile-sync` | Unified home background stage (`KX_BgStage`) synced to tile expansion with 0% dark dip and neighbor pre-decode (PR #64) | not reported yet |
| `perf/whole-library-cover-store` | Whole-library 300 px cover store with LRU cap and occluded `PART_ImageCover` removed when helper is active (PR #65) | not reported yet |
| `feat/game-details-tall-layout` | Full-height Game Details layout (`DetTall`) with fixed logo/Play baseline and Steam promo-blurb skip on preview (PR #66) | not reported yet |

Upstream v1.2.0 took `perf/tile-corners-cached` ([issue 86](https://github.com/Kipping0/Kippix/issues/86)), `fix/picture-cache-by-size` ([issue 87](https://github.com/Kipping0/Kippix/issues/87)) and `fix/play-sleep-other-game-running`, so those three are dropped from `sax`. Upstream's `v1.2.0` commit (`5b40411`) accidentally nested the files under `Source/Source/`, so `v1.2.0-unpacked` restores them to the repo root until upstream fixes the tree.

When upstream releases a new version: move `main` to it, rebase each branch onto it, drop the ones upstream has taken, merge the rest into `sax` again, then build and deploy.

Kippix's Help page offers to install upstream's next release. That would replace this build with plain upstream, so update through the steps above.

The fork as it was before 28 Nov 2026, built on Kippix 1.0.2 to 1.0.5, is under the tags `scott` and `before-v1.1`.
