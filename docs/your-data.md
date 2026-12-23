<p align="center">
  <a href="https://strongthium.com" title="Strongthium Labs"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/banner-2200x440.png" alt="Strongthium Labs: Take back control of your internet."></a>
</p>

[CD Keeper](../README.md) › [Manual](README.md) › Your data

# Your data

What CD Keeper reads, what it keeps, what it changes, and what it sends. In short: it reads your CDs, writes your
albums to the music folder, keeps its settings and a list of the discs it has kept, and asks three servers about each
disc: your own music-id, CTDB and the Cover Art Archive.

## What it reads

| | |
|---|---|
| The drives | each CD drive's letter, model and serial number, whether it's virtual, and whether it gives C2 error bits |
| Each disc | its table of contents, CD-Text, sub-channel (the catalog number, ISRCs and index points) and audio. Only discs in drives that are switched on |
| Kept albums | the tags of a disc's files, to begin [Manual](which-album-is-this.md#manual) with, and the files themselves when they're tagged again, or checked again against CTDB. A picture, when you pick one as a cover |

## What it keeps

| | |
|---|---|
| `%AppData%\cd-keeper\settings.json` | the [Settings](settings.md), each drive's switch and read offset among them, and, while that's being learned, the disc IDs of the discs it's learned from. The music-id key is kept protected with Windows' own data protection, for your Windows account on this PC only |
| `%LocalAppData%\cd-keeper\library.json` | every disc kept: its disc ID, its tracks, its catalog number and ISRCs, how it was read and checked, its title and artist, the MusicBrainz release it was tagged as and what's published of it, and its files. It's what [Kept](kept.md) and [Needs tags](needs-tags.md) list, how a disc put in again is known, and what tagging later works from |
| `%LocalAppData%\cd-keeper\cache\ctdb` | CTDB's answer for each disc, and its repair data for one that needed it, so it's asked once. A disc CTDB didn't have is asked about again after a day |
| `%LocalAppData%\cd-keeper\cache\covers` | each cover fetched, so tagging a disc again downloads nothing |
| `%LocalAppData%\cd-keeper\instance.lock` | held while CD Keeper runs, so only one runs |
| The music folder | the albums: see [The files](the-files.md). While a disc is read, its audio is in a work file in the music folder's `.cd-keeper` folder, deleted once the disc is written (or stopped), and the folder with it once it's empty |

With `--data folder`, everything kept in `%AppData%\cd-keeper` and `%LocalAppData%\cd-keeper` is kept in that folder
instead. Deleting `library.json` doesn't delete any album: CD Keeper only forgets which discs it has kept, and a disc
put in again is read and kept again, beside the one there (in a folder `… (copy 2)`).

To remove CD Keeper, quit it from the tray and delete `cd-keeper.exe`, then the two `cd-keeper` folders if you like.

## What it changes

| | |
|---|---|
| The music folder | the albums it writes, and tags and names again when a disc is tagged later or by hand. It deletes a disc's files only when you [remove it](kept.md#removing-a-disc), to the Recycle Bin where there is one; it replaces the files of a disc read again, and moves a disc's files when its tags move it to another folder, or to put the discs of a set each in its own |
| The drives | it ejects each disc when it's done, with **Eject it once it's read and checked** on |
| AutoPlay | while it runs, it tells Windows not to show AutoPlay for the discs it's about to back up: see [The tray](tray.md). Nothing of Windows' settings is changed |
| An update | replaces `cd-keeper.exe` with the new version, when **Update to … and restart** is pressed: see [About and updates](about.md) |

## What it sends

Every request says it's from `cd-keeper/1.0.0.1` (its version), and comes from your address.

| | |
|---|---|
| Your music-id server | for each disc, its table of contents: the start of each track and the end of the disc. For **Which album is this?**, what you search for, or the release asked for. With the API key, when you've set one. This is the only place MusicBrainz's and AcoustID's data comes from |
| CTDB, `db.cue.tools` | for each disc, once, its table of contents: nothing else about you or the disc. For a disc with a damaged track, its repair data is downloaded from `p.cuetools.net`, over plain HTTP, the only way it's offered. Not asked with **Check against the CUETools database** off |
| The Cover Art Archive, `coverartarchive.org` | for each release, once, its cover at the address music-id gave, and its other art. For the lists in **Which album is this?**, a small cover of each album listed. The Archive sends it from `archive.org`, where it keeps its images |
| GitHub, `api.github.com` | only from the [About](about.md) window: the update check, and an update when it's asked for |

AccurateRip isn't asked, and nothing is sent to CTDB but the questions (no copies of your reads are added to it). With
the sample (`--sample`), nothing is asked of any of them.

← [Messages](messages.md) · [Contents](README.md)

<!-- strongthium-links -->

---

<p align="center"><sub>
<b>Strongthium open-source tools:</b> <b>CD Keeper</b> · <a href="https://github.com/strongthium/emudhra-security-patch">eMudhra Security Patch</a> · <a href="https://github.com/strongthium/folder-size">Folder Size</a> · <a href="https://github.com/strongthium/health-reminder">Health Reminder</a> · <a href="https://github.com/strongthium/host-dossier">Host Dossier</a> · <a href="https://github.com/strongthium/music-id">Music ID</a> · <a href="https://github.com/strongthium/outbound-watch">Outbound Watch</a> · <a href="https://github.com/strongthium/paste-file">Paste File</a> · <a href="https://github.com/strongthium/raw-convert">RAW Convert</a> · <a href="https://github.com/strongthium/video-dispatch">Video Dispatch</a> · <a href="https://github.com/strongthium/webdav-server">WebDAV Server</a> · <a href="https://github.com/strongthium/which-windows">Which Windows</a> · <a href="https://github.com/strongthium/word-link">Word Link</a><br>
<b>More from Strongthium:</b> <a href="https://strongthium.com/linux-server-firewall">Guard</a> · <a href="https://strongthium.com/self-hosted-mail-server">Mail</a> · <a href="https://strongthium.com/self-hosted-live-chat">Chat</a> · <a href="https://strongthium.com/windows-ssh-client">Remote</a> · <a href="https://strongthium.com/twilio-sms-desktop-app">SMS</a> · <a href="https://strongthium.com/time-tracking-invoicing-software">Work</a> · <a href="https://strongthium.com/windows-registry-editor">Registry</a> · <a href="https://strongthium.com/cfml-server">DotCF</a> · <a href="https://strongthium.com/self-hosted-music-server">Music</a> · <a href="https://strongthium.com/video-conferencing-dial-up-modem">Convey</a><br>
<a href="https://strongthium.com">Strongthium Labs</a> · Take back control of your internet.
</sub></p>
