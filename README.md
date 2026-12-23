<p align="center">
  <a href="https://strongthium.com" title="Strongthium Labs"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/banner-2200x440.png" alt="Strongthium Labs: Take back control of your internet."></a>
</p>

# CD Keeper

[![Build and release](https://github.com/strongthium/cd-keeper/actions/workflows/release.yml/badge.svg?branch=deploy)](https://github.com/strongthium/cd-keeper/actions/workflows/release.yml)
[![Latest release](https://img.shields.io/github/v/release/strongthium/cd-keeper?label=release)](https://github.com/strongthium/cd-keeper/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

CD Keeper is a CD ripper for Windows that backs up audio CDs to FLAC, bit-perfect, tagged and with the album cover, one
disc after another. Put a disc in: it's read at the drive's full speed, checked against the CUETools database (CTDB),
or read twice and compared when CTDB doesn't have it, and ejected. While the next disc is read, the last one is written
as an album of FLAC files, each checked against the disc's audio before it's kept, and tagged from your own
[music-id](https://github.com/strongthium/music-id) server, which knows a disc from its table of contents alone.
Several drives each back up their own disc at the same time.

It runs on Windows 10 and 11, is one file of about 950 KB with nothing to install, and asks nothing of MusicBrainz or
AcoustID themselves: their data comes from your music-id server.

![The Discs page](docs/discs.png)

**[The manual](docs/README.md)** goes through every window, with what each part does and how to use it.

Each drive, with the disc in it and how far it has got: here F: reading at 14.6 times a CD's playing speed, and G:'s
disc read, ejected and being written while it waits for the next.

## A tour

The pictures are of made-up sample data (`cd-keeper --sample`): two drives, and the albums of some made-up bands.

### Discs

![The Discs page, dark](docs/discs-dark.png)

What's on the disc, as it's read: each song with where it starts, how long it is, and how long it should be, then how
many other people's copies it matches.

Every CD drive, each with its own **Use this drive** switch: a drive switched off is left alone, not read and not
ejected. With **start as soon as a disc is in a drive** on (as it is to begin with), there's nothing to press: put a
disc in, take it out when it's ejected, put the next one in. It follows Windows' light or dark mode and accent colour.

### Queue

![The Queue](docs/queue.png)

The discs since CD Keeper started: being read, read and waiting to be written, being written, and kept. Writing is one
queue for every drive, so a drive is free for its next disc the moment its last is ejected.

### Kept

![The Kept page](docs/kept.png)

Every album kept, with how it was checked: *Every track matches CTDB (24)* says 24 other people's copies of the disc are
the same as this one. **Change the album…** tags a disc as another release (another country's pressing, say) without
the disc.

### Needs tags

![Needs tags](docs/needs-tags.png)

A disc music-id doesn't know is kept anyway, named from its CD-Text if it has any, and waits here. It's tagged by itself
as soon as music-id knows it: music-id is asked again when CD Keeper starts, every six hours, and when **Check and ask
again** is pressed. A disc that wouldn't read the same twice, or that doesn't match CTDB, is listed here too, to be
read again.

### Which album is this?

<img src="docs/pick.png" width="76%" alt="Which album is this?">

When a disc is done, its album is picked already, with its cover: one click says it's right, or picks another, as the
same disc is often sold under several names. The next disc is read meanwhile. **Search** finds any other by the album's
name, its artist or a MusicBrainz release's address; only discs with as many tracks as this one are offered, closest in
length first.

<img src="docs/pick-typed.png" width="76%" alt="Manual">

**Manual** is for a disc nobody has listed: type or paste the names of its songs beside where each starts and how long it
is, and search for a cover on its own, whatever its songs.

### Settings

![Settings](docs/settings.png)

Your music-id server and its key, where the albums go and how they're named, what happens to each disc, the drives and
their read offsets, checking, covers, and the tray.

## What a disc goes through

| | |
|---|---|
| **Looked at** | its table of contents, CD-Text and disc IDs, in a second or two. A disc kept already is ejected without being read again |
| **Read** | once through at the drive's fastest, with the drive's C2 error bits (where it gives them) and the catalog number and ISRCs from the disc's sub-channel, in the same reads. Meanwhile music-id is asked what the disc is, and CTDB what other copies of it hold |
| **Checked** | each track's checksum against every version of the disc CTDB has. A track that doesn't match is repaired with CTDB's repair data where it can be, or read again slowly and compared. A disc CTDB doesn't have is read a second time, every sector, and compared. A sector that read differently twice is read again fresh from the disc until two reads agree |
| **Ejected** | as soon as the audio is known good, or after 10 minutes of reading damaged parts again (a setting): it's kept all the same, and listed to be read again |
| **Written** | one FLAC file a track, encoded on every processor but one. Each file is decoded again and compared with the disc's audio before it's kept. Then the cover, a cue sheet and a log beside them |
| **Tagged** | from music-id: of the releases the disc may be, the one whose barcode, ISRCs or CD-Text are the disc's; or a set that other discs you've kept are of; then one from your preferred countries; then music-id's own order (official, not a compilation, earliest first). With everything published of it: dates, label, catalog number, barcode, performers. With its cover, back, booklet and disc from the Cover Art Archive in every file, at the size you choose |

Each drive's read offset (how far its reads are from where they should be) is learned from three discs
that CTDB has, once they agree, and kept for the drive. On a USB DVD writer, a 54-minute disc was read in 3 minutes 44 seconds, 14.5 times its
playing speed on average (8 times at the disc's start, 20 at its edge), and all its tracks matched CTDB.

## The files

```
D:\Music\
  Ada Band\
    Live at the Hall (1997)\
      Disk 1\                       each disc of a set in a folder of its own
        01 Opening.flac
        ...
        cover.jpg                   the whole cover; a smaller one is inside each file
        Live at the Hall (disc 1).cue
        Live at the Hall (disc 1).log
      Disk 2\
        01 Encore.flac
        ...
  Bea Singer\
    Northern Lights (1997)\         an album of one disc: straight in its folder
      01 Early Light.flac
      ...
```

The folders and names are patterns in Settings (`{album artist}\{album} ({year})` and `{track} {title}` to begin
with). The discs of a set go together, as `Disk 1`, `Disk 2` and so on in the album's folder. The tags are those Picard writes, with MusicBrainz's IDs, so other
taggers and music servers read them as their own. The log says how the disc was read and checked; the cue sheet,
with its gaps appended, burns it back as it was.

## Using it

Download a zip from [Releases](../../releases/latest), or take the `.exe` straight from [`public/`](public), which
always holds the latest build: `cd-keeper.exe`, for Windows 10 and 11 on x64 PCs. It runs on the
[.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) or a later one installed on the PC, which
Microsoft Update keeps patched. Without it, Windows offers to download it.

It needs a [music-id](https://github.com/strongthium/music-id) server, version 1.0.0.9 or later, which looks discs up:
on the same PC (`http://127.0.0.1:7845`, to begin with) or another. Without one, discs are still read, checked and kept,
and named from their CD-Text, waiting in **Needs tags**.

1. Run `cd-keeper.exe`. In **Settings**, put in your music-id server's address (and key, if it has one) and press
   **Test**, and choose your **Music folder**.
2. Put a CD in. When it's ejected, put in the next.

Closing the window leaves it working in the tray, where it says when a disc is kept or needs a hand. **Quit CD
Keeper** is in the tray icon's menu.

From the command line:

```
cd-keeper --minimized          # starts in the tray
cd-keeper --data D:\Try        # settings, library and cache in that folder, not your own
cd-keeper --sample             # the made-up drives and albums of the pictures, nothing read or written
cd-keeper --theme dark         # light or dark, rather than following Windows
cd-keeper --sample --page kept # opens on discs, queue, kept, tags or settings
```

## About and updates

**About** (at the bottom of the side, in a window of its own) says who makes CD Keeper, with links to Strongthium, and asks GitHub whether there's a newer version. If there is, **Update** downloads the release, checks it against the release's `SHA256SUMS`, replaces the program and starts it again. If the program's folder can't be changed without an administrator, it says so, and **What's new** leads to the release to download by hand. The checksums come with the release, so they catch a damaged download, not a tampered release.

GitHub is asked when About is first opened, after that only when it's opened an hour or more after the last answer, and when **Check again** is pressed. `api.github.com` sees that the question came from your address, and which program and version asked.

## Your data

| | |
|---|---|
| Your music-id server | each disc's table of contents, and what you search for in **Which album is this?**. Nothing else is asked about your discs anywhere else |
| CTDB (`db.cue.tools`) | each disc's table of contents, once: the answer is kept, so a disc put in again asks nothing. Switch it off in Settings, and every disc is read twice instead |
| The Cover Art Archive | the covers of the releases music-id names, once each |
| GitHub | only from **About**, as above |

The settings are in `%AppData%\cd-keeper\settings.json` (the music-id key protected for your Windows account only).
The list of discs kept, and the saved answers and covers, are in `%LocalAppData%\cd-keeper`. While a disc is read, its
audio is kept in a work file in the music folder's `.cd-keeper` folder, deleted once the disc is written. AccurateRip
isn't asked.

## Building

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download) or a later one.

```
.\build.ps1                 # tests, then the program into public\  (or double-click build.cmd)
.\build.ps1 -Bump revision  # the same as a new version: 1.0.0.0 -> 1.0.0.1
.\build.ps1 -Private        # a program for this PC alone, into private\, with a list of drives' read offsets of its own
```

`build.ps1` runs the tests (`-SkipTests` skips them), publishes the program, and replaces what's in
[`public/`](public) with it, its `SHA256SUMS` and the `VERSION` it was built as.

The version is in [`VERSION`](VERSION), `major.minor.patch.revision`, and every build reads it. `-Bump major|minor|patch|revision` or
`-Version 2.0.0.0` builds a new one, and `VERSION` is changed once that build has succeeded, so the version in the
repository is always the one in `public/`.

The program can hold a list of drive models' read offsets, so that a drive on it needn't learn its own. The one here,
[`drive-offsets.tsv`](src/CdKeeper.Core/Drives/drive-offsets.tsv), is empty for now. `-Private` builds with
`private\drive-offsets.tsv` instead, a file of yours in the same layout that git ignores, and that program saves the
offsets your drives learn into it, for your next private build to have inside.

For working on it:

```
dotnet build
dotnet test
dotnet run --project src/CdKeeper -- --sample
```

| Folder | What's in it |
|---|---|
| [`src/CdKeeper.Core`](src/CdKeeper.Core) | the drives (SCSI pass-through: the table of contents, CD-Text, the sub-channel, reading with C2 error bits, ejecting), disc IDs, reading and reading again, CTDB and its checksums, the FLAC encoder and decoder, tags, covers, cue sheets and logs, the music-id client, and the line every drive's discs go through |
| [`src/CdKeeper`](src/CdKeeper) | the window (WPF, with its Fluent theme) and the tray |
| [`tests/CdKeeper.Tests`](tests/CdKeeper.Tests) | tests of the core, on a made-up drive that plays made-up discs and can be told to read wrong, slowly or at an offset, with made-up answers from music-id, CTDB and the Cover Art Archive. No test needs a real drive |
| [`public`](public) | the latest build, made by `build.ps1` |
| [`build.ps1`](build.ps1), [`build.cmd`](build.cmd), [`VERSION`](VERSION) | the builder, and the version it builds |

`master` holds the source. A push to `deploy` (a merge into it counts) runs
[`.github/workflows/release.yml`](.github/workflows/release.yml), which:

1. runs the tests on Windows;
2. builds the x64 program, one `.exe`;
3. publishes release `v<VERSION>` with its zip and `SHA256SUMS`. A version is released once: to release
   again, raise it first (`build.ps1 -Bump revision`).

## Strongthium open-source tools

The other free, MIT-licensed tools from Strongthium Labs, each built by GitHub Actions from its source at [github.com/strongthium](https://github.com/strongthium):

<table>
  <tr>
    <td width="64" align="center" valign="top">
      <a href="https://github.com/strongthium/emudhra-security-patch"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/certificate.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/certificate.svg" width="48" height="48" alt="Strongthium eMudhra Security Patch icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://github.com/strongthium/emudhra-security-patch"><b>Strongthium eMudhra Security Patch</b></a><br>
      <sub><b>Certificate trust-store patch for Windows and Linux.</b> Finds eMudhra's G3B and G3C intermediate CAs, and the roots above them, and distrusts them.</sub>
    </td>
    <td width="64" align="center" valign="top">
      <a href="https://github.com/strongthium/folder-size"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/treemap.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/treemap.svg" width="48" height="48" alt="Strongthium Folder Size icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://github.com/strongthium/folder-size"><b>Strongthium Folder Size</b></a><br>
      <sub><b>Fast disk space analyzer for Windows.</b> Every folder added up, largest first, as a tree, a treemap, the largest files and the space by type.</sub>
    </td>
  </tr>
  <tr>
    <td width="64" align="center" valign="top">
      <a href="https://github.com/strongthium/health-reminder"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/pill.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/pill.svg" width="48" height="48" alt="Strongthium Health Reminder icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://github.com/strongthium/health-reminder"><b>Strongthium Health Reminder</b></a><br>
      <sub><b>Medication reminder, pill identifier and meal planner for Windows.</b> Insistent reminders of pills, meals and water, with a picture of the very pill to take.</sub>
    </td>
    <td width="64" align="center" valign="top">
      <a href="https://github.com/strongthium/host-dossier"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/dossier.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/dossier.svg" width="48" height="48" alt="Strongthium Host Dossier icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://github.com/strongthium/host-dossier"><b>Strongthium Host Dossier</b></a><br>
      <sub><b>Domain and IP lookup tool for Windows and Linux.</b> WHOIS, DNS, TLS, open ports and every mail record of a domain or an address, in one report.</sub>
    </td>
  </tr>
  <tr>
    <td width="64" align="center" valign="top">
      <a href="https://github.com/strongthium/music-id"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/music.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/music.svg" width="48" height="48" alt="Strongthium Music ID icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://github.com/strongthium/music-id"><b>Strongthium Music ID</b></a><br>
      <sub><b>Song identification server for Linux and Windows.</b> A song found by its fingerprint or its names, from MusicBrainz and AcoustID data kept on your own machine.</sub>
    </td>
    <td width="64" align="center" valign="top">
      <a href="https://github.com/strongthium/outbound-watch"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/outbound.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/outbound.svg" width="48" height="48" alt="Strongthium Outbound Watch icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://github.com/strongthium/outbound-watch"><b>Strongthium Outbound Watch</b></a><br>
      <sub><b>Outbound connection monitor for Windows.</b> Where every program on your PC connects to, live and as history, and a warning when one goes somewhere new.</sub>
    </td>
  </tr>
  <tr>
    <td width="64" align="center" valign="top">
      <a href="https://github.com/strongthium/paste-file"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/clipboard.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/clipboard.svg" width="48" height="48" alt="Strongthium Paste File icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://github.com/strongthium/paste-file"><b>Strongthium Paste File</b></a><br>
      <sub><b>Paste clipboard content as files, for Windows.</b> A copied picture, Excel cells or text, pasted or dragged into a folder as a new file, ready to be named.</sub>
    </td>
    <td width="64" align="center" valign="top">
      <a href="https://github.com/strongthium/raw-convert"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/camera.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/camera.svg" width="48" height="48" alt="Strongthium RAW Convert icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://github.com/strongthium/raw-convert"><b>Strongthium RAW Convert</b></a><br>
      <sub><b>Batch CR2 to PNG and TIFF converter for Windows.</b> Folders of Canon RAW photos made lossless PNG or TIFF at full size, with the date, camera and GPS kept.</sub>
    </td>
  </tr>
  <tr>
    <td width="64" align="center" valign="top">
      <a href="https://github.com/strongthium/video-dispatch"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/video.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/video.svg" width="48" height="48" alt="Strongthium Video Dispatch icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://github.com/strongthium/video-dispatch"><b>Strongthium Video Dispatch</b></a><br>
      <sub><b>TikTok and YouTube uploader and video editor for Windows.</b> One video queued to TikTok, YouTube and Shorts, cut and trimmed with Windows' own tools.</sub>
    </td>
    <td width="64" align="center" valign="top">
      <a href="https://github.com/strongthium/webdav-server"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/webdav.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/webdav.svg" width="48" height="48" alt="Strongthium WebDAV Server icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://github.com/strongthium/webdav-server"><b>Strongthium WebDAV Server</b></a><br>
      <sub><b>Self-hosted WebDAV server for Linux and Windows.</b> Files by user or by path, Nextcloud-compatible, with bans and IP, ASN and country whitelists.</sub>
    </td>
  </tr>
  <tr>
    <td width="64" align="center" valign="top">
      <a href="https://github.com/strongthium/which-windows"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/usb.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/usb.svg" width="48" height="48" alt="Strongthium Which Windows icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://github.com/strongthium/which-windows"><b>Strongthium Which Windows</b></a><br>
      <sub><b>Windows installer USB and ISO version checker, for Windows.</b> Which Windows a setup USB drive or ISO installs: every edition, with its version, build and date.</sub>
    </td>
    <td width="64" align="center" valign="top">
      <a href="https://github.com/strongthium/word-link"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/link.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/link.svg" width="48" height="48" alt="Strongthium Word Link icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://github.com/strongthium/word-link"><b>Strongthium Word Link</b></a><br>
      <sub><b>Clue finder for word-association party games, for Windows.</b> The board by colour in, a one-word clue out: the word that links the most of yours and keeps clear of the rest.</sub>
    </td>
  </tr>
</table>

## More from Strongthium

Strongthium Labs also makes software for running your own servers and Windows PCs, for talking to your customers, for billing your hours, and for playing the music you own, at [strongthium.com](https://strongthium.com):

<table>
  <tr>
    <td width="64" align="center" valign="top">
      <a href="https://strongthium.com/linux-server-firewall"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/guard.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/guard.svg" width="48" height="48" alt="Strongthium Guard icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://strongthium.com/linux-server-firewall"><b>Strongthium Guard</b></a><br>
      <sub><b>Linux server firewall.</b> Locks down your Linux servers, reads their logs and shuts out whoever attacks them, within seconds.</sub>
    </td>
    <td width="64" align="center" valign="top">
      <a href="https://strongthium.com/self-hosted-mail-server"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/mail.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/mail.svg" width="48" height="48" alt="Strongthium Mail icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://strongthium.com/self-hosted-mail-server"><b>Strongthium Mail</b></a><br>
      <sub><b>Self-hosted mail server for Linux and Windows.</b> Receives, checks and sends your mail, and tells you exactly why it refused what it refused.</sub>
    </td>
  </tr>
  <tr>
    <td width="64" align="center" valign="top">
      <a href="https://strongthium.com/self-hosted-live-chat"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/chat.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/chat.svg" width="48" height="48" alt="Strongthium Chat icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://strongthium.com/self-hosted-live-chat"><b>Strongthium Chat</b></a><br>
      <sub><b>Self-hosted live chat for Linux and Windows.</b> A chat on your websites and text messages in one inbox, answered from Windows or a browser.</sub>
    </td>
    <td width="64" align="center" valign="top">
      <a href="https://strongthium.com/windows-ssh-client"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/remote.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/remote.svg" width="48" height="48" alt="Strongthium Remote icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://strongthium.com/windows-ssh-client"><b>Strongthium Remote</b></a><br>
      <sub><b>Windows SSH client.</b> SSH terminal, file manager, editor, server task manager, database client and remote desktop in tabs, in one program.</sub>
    </td>
  </tr>
  <tr>
    <td width="64" align="center" valign="top">
      <a href="https://strongthium.com/twilio-sms-desktop-app"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/sms.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/sms.svg" width="48" height="48" alt="Strongthium SMS icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://strongthium.com/twilio-sms-desktop-app"><b>Strongthium SMS</b></a><br>
      <sub><b>Twilio text messages for Windows.</b> Sends and receives your own Twilio account's texts from Windows, and blocks senders by number or by country.</sub>
    </td>
    <td width="64" align="center" valign="top">
      <a href="https://strongthium.com/time-tracking-invoicing-software"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/work.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/work.svg" width="48" height="48" alt="Strongthium Work icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://strongthium.com/time-tracking-invoicing-software"><b>Strongthium Work</b></a><br>
      <sub><b>Time tracking and invoicing for Windows.</b> Logs the hours you work for each client, and turns them into invoices e-mailed as PDF, alone or with a team.</sub>
    </td>
  </tr>
  <tr>
    <td width="64" align="center" valign="top">
      <a href="https://strongthium.com/windows-registry-editor"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/registry.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/registry.svg" width="48" height="48" alt="Strongthium Registry icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://strongthium.com/windows-registry-editor"><b>Strongthium Registry</b></a><br>
      <sub><b>Windows registry editor.</b> Shows what each key and value means, finds any key in seconds, and backs up every change before it's made.</sub>
    </td>
    <td width="64" align="center" valign="top">
      <a href="https://strongthium.com/cfml-server"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/dotcf.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/dotcf.svg" width="48" height="48" alt="Strongthium DotCF icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://strongthium.com/cfml-server"><b>Strongthium DotCF</b></a><br>
      <sub><b>CFML server for Windows and Linux.</b> Runs applications written for Adobe ColdFusion and Lucee on .NET, web server and all, in one program.</sub>
    </td>
  </tr>
  <tr>
    <td width="64" align="center" valign="top">
      <a href="https://strongthium.com/self-hosted-music-server"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/music-server.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/music-server.svg" width="48" height="48" alt="Strongthium Music icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://strongthium.com/self-hosted-music-server"><b>Strongthium Music</b></a><br>
      <sub><b>Self-hosted music server for Windows and Linux.</b> Streams the songs you own to any browser, with karaoke, radios, podcasts and a studio to make your own.</sub>
    </td>
    <td width="64" align="center" valign="top">
      <a href="https://strongthium.com/video-conferencing-dial-up-modem"><picture><source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/dark/convey.svg"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/icons/light/convey.svg" width="48" height="48" alt="Strongthium Convey icon"></picture></a>
    </td>
    <td valign="top">
      <a href="https://strongthium.com/video-conferencing-dial-up-modem"><b>Strongthium Convey</b></a><br>
      <sub><b>Video conferencing for Windows.</b> Video, sound and text chat between Windows PCs, over the Internet, a dial-up modem or a cable.</sub>
    </td>
  </tr>
</table>

## License

MIT, see [LICENSE](LICENSE).
