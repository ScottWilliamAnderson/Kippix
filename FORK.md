# This fork

`main` is the same as [Kipping0/Kippix](https://github.com/Kipping0/Kippix) `main`.

`sax` is what runs on my ROG Xbox Ally X: upstream plus the branches below, merged. Each branch is one change on top of upstream, so it can be dropped as soon as upstream has it.

| Branch | What it does | Upstream |
|---|---|---|
| `fix/switcher-shows-playnite` | The Xbox task switcher shows Playnite's screen, not a white window | not reported yet |
| `fix/switch-to-after-close` | The game page goes back to Play as soon as a game has closed, not 20 s later | not reported yet |
| `fix/x-starts-from-rows` | X starts a game from the rows under the games | not reported yet |
| `feat/browser-own-controls` | Media: the browser can be left to the device's own controls | not reported yet |
| `perf/mosaic-queue-ahead-priority` | Mosaic loads the covers on screen before preparing rows off screen | not reported yet |
| `perf/bg-hidden-fade-gc` | Stops background changes from hitching Playnite | not reported yet |
| `perf/cover-cache-and-ambient` | Uses less memory for covers and stops screensaver logos from pushing covers out of memory | not reported yet |
| `perf/skip-idle-switch-stalls` | Skips hidden background work and stops the home video playing behind Mosaic | not reported yet |
| `feat/cast-screen` | Quick settings: Cast screen opens Windows' wireless display menu | not reported yet |
| `feat/links-addon` | KippixLinks, a separate add-on that puts my own links in the top bar | stays here |
| `perf/10wh-*`, `perf/snappy-*` | Faster startup and search, fewer freezes and network stalls, lower idle power/memory, and instant card glow and logos (PRs #23–#62) | not reported yet |
| `fix/sound-logo-snap-and-glow` | One sound per filter switch, game-page logo sized right away, and card glow follows the game's colour (PR #63) | not reported yet |
| `perf/bg-stage-tile-sync` | Smooth home background fade timed to the card zoom, with no dark dip or wrong-art flash (PR #64) | not reported yet |
| `perf/whole-library-cover-store` | Preloads library covers at startup so scrolling and jumping don't show grey placeholders (PR #65) | not reported yet |
| `feat/game-details-tall-layout` | Full-height game page with fixed logo and Play positions, more description, and Steam promo blurbs skipped (PR #66) | not reported yet |
| `fix/glow-keeps-its-colour` | The card you leave keeps its own glow colour while fading out | not reported yet |
| `fix/rows-change-in-step` | Moving to and from the Apps row updates the background in step with the highlighted tile | not reported yet |
| `fix/library-scrolls-up` | Opening and closing the full library scrolls smoothly without flashing the Apps row | not reported yet |
| `perf/cards-draw-fast` | Removes card-entry stutter when scrolling rows and the library | not reported yet |
| `feat/library-pages-glide` | LT / RT in the library glide smoothly a page at a time, including when held | not reported yet |
| `feat/row-scrolls-smoothly` | The games row slides smoothly with the highlight, keeping a whole card on each side; LT / RT page a screenful | not reported yet |
| `feat/fuller-glow` | Stronger card glow flush against the cover edge, including on app tiles | not reported yet |
| `fix/game-page-facts-in-full` | Shows full platform, developer, publisher and genre text on the game page with a steady second column | not reported yet |
| `fix/long-title-beside-trailer` | Keeps long text-only game titles clear of the game-page trailer, shrinking very long names | not reported yet |
| `fix/next-up-at-100-percent` | Fixes missing achievements and captures cards when a game has a 100%-unlock locked achievement | not reported yet |
| `fix/tap-on-empty-game-page` | Tapping an empty part of the game page no longer breaks controller navigation | not reported yet |
| `feat/library-filter` | LB/RB opens a live library filter menu with counts, removable filter chips, Installed-only default, and faster filter/audio handling | not reported yet |
| `feat/battery-time-and-watts` | Top bar shows battery time left and device watts on battery, unifies bar text size/colour, and adds a corner shade when auto-hidden | not reported yet |
| `feat/press-counter` | Silently logs per-game Xbox-pad button/trigger/stick press counts to `presses.jsonl` while the overlay is on (`"CountPresses": false` disables) | stays here |

When upstream releases a new version: move `main` to it, rebase each branch onto it, drop the ones upstream has taken, merge the rest into `sax` again, then build and deploy.

Kippix's Help page offers to install upstream's next release. That would replace this build with plain upstream, so update through the steps above.

The fork as it was before 28 Nov 2026, built on Kippix 1.0.2 to 1.0.5, is under the tags `scott` and `before-v1.1`.
