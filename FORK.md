# This fork

`main` is the same as [Kipping0/Kippix](https://github.com/Kipping0/Kippix) `main`.

`sax` is what runs on my ROG Xbox Ally X: upstream plus the branches below, merged. Each branch is one change on top of upstream, so it can be dropped as soon as upstream has it.

| Branch | What it does | Upstream |
|---|---|---|
| `fix/switcher-shows-playnite` | The Xbox task switcher shows Playnite's screen, not a white window | not reported yet |
| `fix/play-sleep-other-game-running` | Playnite's screen stays hidden while another game still runs | not reported yet |
| `fix/x-starts-from-rows` | X starts a game from the rows under the games | not reported yet |
| `feat/browser-own-controls` | Media: the browser can be left to the device's own controls | not reported yet |
| `perf/tile-corners-cached` | Covers are kept as pictures, so moving around stays smooth in the handheld's low-power mode | [issue 86](https://github.com/Kipping0/Kippix/issues/86) |
| `fix/picture-cache-by-size` | The picture cache has a size limit, so Playnite doesn't run out of memory after days | [issue 87](https://github.com/Kipping0/Kippix/issues/87) |
| `feat/links-addon` | KippixLinks, a separate add-on that puts my own links in the top bar | stays here |

When upstream releases a new version: move `main` to it, rebase each branch onto it, drop the ones upstream has taken, merge the rest into `sax` again, then build and deploy.

Kippix's Help page offers to install upstream's next release. That would replace this build with plain upstream, so update through the steps above.

The fork as it was before 28 Nov 2026, built on Kippix 1.0.2 to 1.0.5, is under the tags `scott` and `before-v1.1`.
