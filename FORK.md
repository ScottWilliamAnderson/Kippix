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
| `perf/10wh-*`, `perf/snappy-*` | Faster startup and search, fewer freezes and network stalls, lower idle battery/CPU and memory use, and instant card glow and logos (PRs #23–#62) | not reported yet |
| `fix/sound-logo-snap-and-glow` | One sound per filter switch, game-page logo sized right away, and card glow follows the game's colour (PR #63) | not reported yet |
| `perf/bg-stage-tile-sync` | Smooth home background fade timed to the card zoom, with no dark dip or wrong-art flash (PR #64) | not reported yet |
| `perf/whole-library-cover-store` | Preloads library covers at startup so scrolling and jumping don't show grey placeholders (PR #65) | not reported yet |
| `feat/game-details-tall-layout` | Full-height game page with fixed logo and Play positions, much more description, and Steam promo blurbs skipped (PR #66) | not reported yet |
| `fix/glow-keeps-its-colour` | The card you leave keeps its own glow colour until the glow has faded out | not reported yet |
| `fix/rows-change-in-step` | Going down to the Apps row and back up changes the background together with the highlighted tile, as left and right do | not reported yet |
| `fix/library-scrolls-up` | The full library comes up as one smooth scroll; closing it no longer flashes the Apps row in the middle of the screen | not reported yet |
| `perf/cards-draw-fast` | Cards coming into view no longer stutter, so the library and the rows scroll smoothly | not reported yet |
| `feat/library-pages-glide` | LT / RT in the library glide a page instead of jumping, also when held | not reported yet |
| `feat/row-scrolls-smoothly` | The games row slides along with the highlight, which always keeps a whole card on either side; LT / RT take it a screenful along | not reported yet |
| `feat/fuller-glow` | The highlighted card glows more and its coloured edge touches the cover, with no line in between; app tiles glow the same way | not reported yet |
| `fix/game-page-facts-in-full` | Platform, developer, publisher and genres on the game page are shown in full when there's room, and the second column stays in place from game to game | not reported yet |
| `fix/long-title-beside-trailer` | On the game page, the name of a game without a logo stops before the trailer instead of running behind it; very long names use smaller type | not reported yet |
| `fix/next-up-at-100-percent` | The achievements and captures cards on the game page fill in for games with a locked achievement that every player has | not reported yet |
| `fix/tap-on-empty-game-page` | Tapping an empty part of the game page no longer stops the controller's left and right | not reported yet |

When upstream releases a new version: move `main` to it, rebase each branch onto it, drop the ones upstream has taken, merge the rest into `sax` again, then build and deploy.

Kippix's Help page offers to install upstream's next release. That would replace this build with plain upstream, so update through the steps above.

The fork as it was before 28 Nov 2026, built on Kippix 1.0.2 to 1.0.5, is under the tags `scott` and `before-v1.1`.
