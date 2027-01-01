<div align="center">

<img src="docs/img/icon transparent.png" width="96" alt="Alive">

# Alive

**A fast, portable catalog for your Ableton Live projects, plugins and samples.**

On Windows: one `.exe`. No installer, no external DLLs, no runtime to download.

![version](https://img.shields.io/badge/version-1.4.0-2ea043)
![platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078d4)
![framework](https://img.shields.io/badge/.NET%20Framework-4.7%2B-512BD4)
![license](https://img.shields.io/badge/license-MIT-blue)

[**Download for Windows**](../../releases) · [**Download for macOS (unofficial port)**](https://github.com/bassmicrobe/alive-for-mac/releases)

[Features](#features) · [Shortcuts](#keyboard-shortcuts) · [Build](#building-from-source) · [Русский](README.ru.md)

<img src="docs/img/home.png" alt="Alive — home view">

</div>

---

## Why

A few years of Live leave you with hundreds of `.als` files in dozens of folders, each project with
its own pile of backups. Explorer shows names and dates, and that's it. Alive opens the sets
themselves and shows what's inside: tempo, key, plugins, samples, and which version is the latest.

## Features

### Home

Every project is a tile with a picture of its arrangement, so you know a track by its shape before
you read the name. A star keeps a project at the front; the play button plays the render next to
the set.

Above the tiles is your year in Live: the days you worked, your current streak and your record, the
hour you usually start, and how much the whole library weighs. Click a day to see which projects
you saved on it.

Next to it is where to go on from, in three tabs. **Continue** is the project you worked on last,
with its open to-dos and a button into Live. **To do** gathers the open to-dos of every
project, to add, change and tick right there. **Renders** plays the latest renders; drag one into Live to use
it. The block needs a window about 900 pixels wide.

### Sets

<img src="docs/img/sets.png" alt="Sets list with the project panel">

- **Everything about a set at a glance:** tempo, key, Live version, tracks, plugins, files, and the
  size of the whole project folder.
- **One row per project.** `v1`, `final` and `final 2` fold into one line; the counter at the end
  unfolds it.
- **Filters** (`F`): date, tempo, Live version, key, number of tracks and plugins, missing files,
  renders. What is on shows as pills above the list; keep a set of filters as a collection to get back
  to it in one click. **Search** with `Ctrl F`. Pick the columns you want.
- **Search everything** (`Ctrl K`): projects, plugins, samples and commands in one place.
- **Tags and notes** (`Ctrl T`). They belong to the project folder, so they survive the day
  `final 3.als` appears. Select several sets, in the list or among the tiles, with
  `Ctrl`/`Shift`+click or `Ctrl A`, and `Ctrl T` adds or removes tags on all of them at once. Rename or merge a tag across the whole
  library from the row menu; hide projects by tag (`done`, `archive`) in Filters.
- **To-dos**: click `Add a to-do` in the details panel, in the overview or in the tags window, type,
  press `Enter`. The box ticks one, a click on its text changes it, a right click deletes it. The
  To-do column shows `2/5`.
- **Undo** (`Ctrl Z`) for tags, notes, to-dos and stars.
- Drag a project's latest render from its tile or row straight into Live.
- Right-click Alive on the taskbar for the projects you worked on last; a click opens one in Live, even
  with Alive closed.
- New sets show up on their own, no rescan needed.

<img src="docs/img/filters.png" alt="Filters" width="560">

### Plugins

<img src="docs/img/plugins.png" alt="Plugin library">

All your plugins in one list (`Ctrl 3`): who makes each one, how many sets use it, and whether it's
still installed. The list comes from Live's own plugin database, or from your VST2/VST3 folders if
you prefer.

### Samples

<img src="docs/img/samples.png" alt="Sample library: the folder tree and one pack's usage">

Which packs you actually use, and which you downloaded and never touched (`Ctrl 4`). Add your sample
folders, or take the ones Live already knows about.

- Usage is counted **by projects**: ten versions of one track count once.
- **Never used**: the biggest folders you never took a single sound from.
- **Most used**: your go-to sounds.
- **Duplicates**: the same file sitting in several places, biggest waste first.
- Click a sample to hear it, like in Live's browser, and drag it straight into Live. `→` plays the
  selected one, a click on empty space stops it, and the slider under its wave sets how loud.
- A set's panel on the Sets tab lists the sample folders it uses; a click opens that folder here.

<img src="docs/img/samples-never.png" alt="Never used: the heaviest folders nothing was ever taken from">

Alive never moves or deletes samples: that would break every set that uses them. It shows you what's
safe to clean up, and you do the cleaning in Explorer.

### Rescue

<img src="docs/img/rescue.png" alt="Rescue — testing a set plugin by plugin" width="560">

A set won't open? Alive reads Live's log and names the plugin it crashed on. If the log says
nothing, Alive finds the culprit itself by switching plugins off in a copy of the set until it
opens. The original set is never touched.

### Export

<img src="docs/img/export.png" alt="Export dialog" width="560">

Gather everything a set needs (your samples, files from other projects, User Library, packs) into
one folder or `.zip`, like Live's *Collect All and Save*. Before you start, you see how many files
and gigabytes each group adds. The original set stays as it is.

### Preview and player

<img src="docs/img/preview.png" alt="Arrangement preview">

`Ctrl Space` shows the whole arrangement as one picture, in Live's clip colours, with the track
names. It moves as Live's arrangement does: the wheel scrolls the tracks, `Shift` + wheel the time,
`Ctrl` + wheel zooms, `Alt` + wheel sets the track height, and the middle button drags. `Space`
plays the render lying next to the set; you can pick which file counts as the main one.

<img src="docs/img/player.png" alt="Player: the render's waveform and the set's renders" width="560">

### Stat

<img src="docs/img/stat.png" alt="Stat — the whole library as a point cloud">

Your whole library as a cloud of dots, one per set. You choose what the axes, the dot size and
the colour show: tempo, number of tracks, year, and so on.

### Settings

<img src="docs/img/settings.png" alt="Settings" width="560">

`Ctrl ,` or the gear: the theme (light, dark or as in Windows), the interface scale (75, 100 or 125% on
top of the Windows one), smooth scrolling, transparency and the update check (all
three start off), hints under the cursor (on), and where the plugin list comes from. Everything applies at once.

**Updates.** Alive goes online only when you ask: press **Check for updates**, or turn on the daily
check and a dot on the gear will tell you about a new version. Nothing about you or your library is
sent.

The same window links to this repo and to the developer's Telegram channel,
[t.me/RueBlose](https://t.me/RueBlose), and opens the [data folder](#data-folder).

---

## Download

### Windows

Grab the archive from [Releases](../../releases).

1. Unpack it.
2. Run `Alive.exe`.
3. Point it at your Ableton project folders and press **Scan**.

Needs **.NET Framework 4.7+**, which comes with Windows 11 and with Windows 10 since version 1703.

### macOS (unofficial port)

[**Download Alive for Mac**](https://github.com/bassmicrobe/alive-for-mac/releases) for macOS 14+ (Apple Silicon and Intel). The port is independently maintained by [bassmicrobe](https://github.com/bassmicrobe/alive-for-mac).

---

## Keyboard shortcuts

| | | | |
|---|---|---|---|
| `F1` | Help | `Enter` | Open set in Live |
| `Ctrl 1` … `Ctrl 4` | Home / Sets / Plugins / Samples | `Shift Enter` | Show in Explorer |
| `F` | Filters | `Space` | Play render or sample |
| `Shift F` | Scan folders | `Ctrl Space` | Arrangement preview |
| `Ctrl F` | Search | `Q` | Add to favourites |
| `Ctrl K` | Search everything | `Ctrl T` | Tags and notes |
| `Ctrl ,` | Settings | `Ctrl Z` / `Ctrl Shift Z` | Undo / redo |
| `F11` / `Ctrl M` | Maximize / minimize | `Ctrl R` | Rescue a set |
| `Ctrl Q` | Quit | `Ctrl E` | Export a set |
| | | `F5` | Rescan |
| | | `Ctrl N` | Launch Live |

---

## If something goes wrong

1. **"Windows protected your PC".** The app isn't code-signed, so SmartScreen warns about it. Click
   **More info → Run anyway**.
2. **Your antivirus flags it.** Alive copies files and writes archives, and some scanners find that
   suspicious. It's a false positive: every line of the code is in this repo and builds with one
   command. Add the folder to the exclusions.
3. **It closes right after starting.** If you downloaded it or got it in a messenger, right-click
   `Alive.exe` → **Properties** → tick **Unblock** → OK.
4. **No plugins, or only some.** Live must have run at least once, since the list comes from its
   database. Still empty? In Live, go to **Preferences → Plug-Ins → Rescan**, or tell Alive to scan
   your VST folders in Settings.
5. **Anything else.** Send `%APPDATA%\Alive\alive.log`: it says what happened during the last run.

---

## Data folder

Everything Alive remembers lives in `%APPDATA%\Alive` (**Settings → Data folder**). It writes
nothing anywhere else, not even to the registry, so deleting the folder resets it completely. Save
`activity.cache` and `notes.cfg` first: they can't be rebuilt.

| File | What's inside | If you delete it |
|---|---|---|
| `settings.cfg` | Settings: folders, columns, window size and position | Back to defaults |
| `index.cache` | What Alive read from your sets, so it doesn't reread every `.als` | Rebuilt by the next scan |
| `samples.cache` | Your sample library | Rebuilt in a minute or two |
| `activity.cache` | Your year of work shown on Home | **Gone for good** |
| `notes.cfg` | Your tags and notes | **Gone for good** |
| `home.cfg` | Starred projects | The stars are gone |
| `previews.cfg` | Which render plays for each project | Picked automatically again |
| `nebula.cfg` | Stat settings | Back to defaults |
| `thumbs\` | Arrangement pictures for the Home tiles | Drawn again when needed |
| `alive.log` | What happened during the last run | Nothing |
| `probes.txt` | Rescue's temporary copies, so they get cleaned up after a crash | Leftover `*.alive-probe.als` files stay behind |
| `*.cfg.bak` | The previous version of each `.cfg`, kept by every save. If a file gets damaged, rename its `.bak` back | Nothing |

Want to keep all this somewhere else, like next to a portable copy? Set the `ALIVE_HOME` environment
variable to a folder before you start Alive.

---

## Building from source

No IDE needed: Alive builds with the C# compiler that comes with .NET Framework 4.x, which is
already on your machine.

```cmd
build.cmd
```

You get `bin\Alive.exe`.

---

## Documentation

[FORMAT.md](FORMAT.md): how the `.als` format works, as far as 427 real sets showed. It's why Alive
can read a set without opening Live.

---

## License

[MIT](LICENSE).
