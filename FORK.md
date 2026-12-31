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
| `feat/library-filter` | LB or RB on the games opens a filter menu over the full library: genre, mood, players, platform, year, rating, installed, played and more, each with the number of games it leaves, and Sort by at the top. A ticks, X leaves out, Y searches the tags. The covers beside the menu change with every press; right goes into them, B closes the menu | not reported yet |
| `feat/library-filter` | The library's top line shows how many games there are, what is chosen as labels you can take off one by one or all at once, and the highlighted game. View goes to the labels; View and Menu together still go home. The buttons are named along the bottom, so the covers end a little higher and are about 4% smaller | not reported yet |
| `feat/library-filter` | Installed only is now what the filter starts with: Installed is ticked after a start and can be taken off like any other label, on the home row's games too. Saved filters are still on a click of the left stick, and choosing one there puts the menu's filters aside until LB or RB is pressed. Settings › Controller buttons can give LB and RB back to the saved filters; the menu isn't there in Board and Folders | not reported yet |
| `feat/library-filter` | The first press after 45 quiet seconds no longer hitches: Playnite opened the sound device again for a sound that is silent in Kippix | not reported yet |
| `feat/library-filter` | Changing the filter in the full library no longer lays all its covers out an extra time | not reported yet |
| `feat/battery-time-and-watts` | On battery, the top bar shows the time left and the watts the whole device is using, after the battery: "63%  4h 30m  12W". The time follows the last few minutes of use, games included, so it is lower after a game and climbs back in the menus. Both appear after about a minute on battery; after waking, or unplugging again, usually sooner. They are not there on the charger, with the shortcuts down the side, or while the open bar has no room for them (in the full library with many shortcuts, or while Playnite updates the library). Settings › Top bar › Beside the battery: both, one of them, or nothing | not reported yet |
| `feat/battery-time-and-watts` | The battery, the clock, your name and the library's line now have one text size and colour, and follow Accessibility › Text size; at normal text size the clock and your name are a little smaller than before. The small notes at the left, such as Installed only, stay as they were. The battery is drawn a little bigger to match, its charging bolt is white and on the left, and there is more space between the battery and the clock | not reported yet |
| `feat/battery-time-and-watts` | While the top bar is hidden, a soft shade in the corner keeps the battery, the clock and any icon you keep there readable over bright art. Not in Row's Full Screen design | not reported yet |
| `feat/press-counter` | While the in-game overlay is on, Kippix counts how often each button, trigger and stick is used in a game, to find out which games are quiet to play. It sees the device's own controls and any pad Windows shows as an Xbox pad, not a PlayStation pad, touch or the device's own desktop mode. Nothing shows on screen: the numbers go into `presses.jsonl` in the overlay's data folder and stay on the device. `"CountPresses": false` in the overlay's `config.json` turns it off | stays here |

When upstream releases a new version: move `main` to it, rebase each branch onto it, drop the ones upstream has taken, merge the rest into `sax` again, then build and deploy.

Kippix's Help page offers to install upstream's next release. That would replace this build with plain upstream, so update through the steps above.

The fork as it was before 28 Nov 2026, built on Kippix 1.0.2 to 1.0.5, is under the tags `scott` and `before-v1.1`.
