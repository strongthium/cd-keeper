<p align="center">
  <a href="https://strongthium.com" title="Strongthium Labs"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/banner-2200x440.png" alt="Strongthium Labs: Take back control of your internet."></a>
</p>

[CD Keeper](../README.md) › [Manual](README.md) › Settings

# Settings

Everything CD Keeper can be set to do, a card for each part of the job. Each change is saved as soon as it's made (a
box when you leave it), and a value that isn't one (a number out of range, a blank name) goes back to what it was.

![Settings](settings.png)

If the settings file couldn't be read, a card at the top says so and why, and the defaults are used.

## Your music-id server

CD Keeper asks it which release each disc is, and gets the tags from it: MusicBrainz's and AcoustID's data, on your
own server. It asks nowhere else for them. See [music-id](https://github.com/strongthium/music-id).

| | |
|---|---|
| **Address** | `http://` or `https://`, the server's name or IP address, and its port: `http://127.0.0.1:7845` to begin with, music-id's own on the same PC. An address with a path of its own (behind a web server) keeps it. Left blank, it goes back to `http://127.0.0.1:7845` |
| **API key** | only if the server has one set. It's kept protected, for your Windows account only |
| **Test** | asks the server what it is: *music-id 1.0.0.9 answers, and knows … disc IDs*, with the MusicBrainz export it has. A music-id older than its disc lookups (before 1.0.0.9) says *… can't look up discs*. Otherwise it says why it didn't answer: see [Messages](messages.md) |

## Where the albums go

| | |
|---|---|
| **Music folder** | where every album goes: your Music folder to begin with. **Choose…** picks another |
| **Album folder** | the folders in it, as a pattern: `{album artist}\{album} ({year})` to begin with. A `\` starts a folder in a folder |
| **Each disc of a set** | the folder each disc of an album of more than one gets in the album's: `Disk {disc}`, as `Disk 2`. An album of one disc goes straight in the album folder. Left blank, the discs of a set go in the album folder together |
| **Each track** | each file's name: `{track} {title}`, as `01 Early Light.flac` |
| **Each track of a set** | there when **Each disc of a set** is blank: each file's name then, `{disc}-{track} {title}`, as `2-01 Opening.flac` |

In the names: `{album artist}`, `{album}`, `{year}`, `{disc}`, `{track}`, `{title}` and `{artist}` (the track's).
A name left without a value loses its brackets: an album with no year is `First Album`, not `First Album ()`. How names
are made safe for Windows is in [The files](the-files.md).

## Each disc

| | |
|---|---|
| **Back up each disc as soon as it's in a drive, a disc already in when CD Keeper starts too** | on to begin with. Off, a disc is backed up only when **Back up this disc** is pressed on the [Discs](discs.md) page |
| **Eject it once it's read and checked** | on to begin with. Off, a disc stays in the drive when it's done |
| **Switch virtual drives on too** | virtual drives (Alcohol's, Daemon Tools'…) start switched off. On, every virtual drive that hasn't been switched off by itself is used |
| **Give up on a damaged disc after … minutes of reading it again** | 10 to begin with, 1 to 240. Then it's ejected and kept with its unchecked parts as well as they could be read, and listed to be read again, so one bad disc never holds up the rest |

## Drives

![Drives and checking](settings-drives.png)

Every CD drive found, each with:

| | |
|---|---|
| **Use** | the same switch as **Use this drive** on the [Discs](discs.md) page |
| **Read offset** | how far the drive's reads are from where they should be, in samples (1/44,100 of a second), from -3,000 to 3,000. It's [learned from three discs](how-a-disc-is-kept.md#the-drives-read-offset) that CTDB has, and blank until then: the line under the drive's name says how that's going. Learning needs **Check against the CUETools database** on. Change it only if you know better: one you type is never changed. Blank has it learned again |

Each drive's settings are kept by its model and serial number, so a USB drive keeps them on another port.

## Checking each disc

| | |
|---|---|
| **Check against the CUETools database (CTDB)** | on to begin with: each disc's tracks are checked against the checksums of other people's copies of it. It sends only the disc's table of contents, once a disc. Off, every disc is read twice instead, and compared |
| **Check against AccurateRip** | off, and can't be switched on until AccurateRip has agreed to CD Keeper asking it |

## Albums and covers

![Albums and covers, and the tray](settings-end.png)

| | |
|---|---|
| **When a disc is done, ask which album it was** | **Every time** to begin with: [Which album is this?](which-album-is-this.md) opens with the most likely one picked. **Only when it could be several** asks when music-id has more than one album for the disc, or none. **Never** leaves every disc as the most likely one. The next disc never waits for the answer |
| **Put all of the album's art in each song** | on to begin with: its back, its booklet and the disc, as well as its cover, where people have added them to the Cover Art Archive |
| **The pictures in each song are at most … pixels across** | 1,200 to begin with, 200 to 4,000. The size inside the files is the Cover Art Archive's own nearest smaller one (250, 500 or 1,200 pixels), or the whole image from 2,000 up. The whole cover goes beside the files, as `cover.jpg` |
| **Countries to prefer** | two-letter country codes, such as `CA, US, GB`. When the same disc came out in several countries and the disc itself doesn't say which, these come first, in that order |

## The window and the tray

| | |
|---|---|
| **List the most recent … discs on the Kept and Queue pages** | 20 to begin with; 0 lists every one. A long list is loaded as it's scrolled. This only changes what's listed: older discs are still kept, and still known when they're put in again. [Needs tags](needs-tags.md) always lists every disc waiting |
| **Keep backing up discs in the tray when the window is closed** | on to begin with. Off, closing the window quits CD Keeper. See [The tray](tray.md) |
| **Say so in a notice when a disc is kept, or needs a hand** | a notice from the tray, while the window isn't the one in front |
| **Play a sound then too** | Windows' own sounds, window or not |

← [Which album is this?](which-album-is-this.md) · [Contents](README.md) · [The tray](tray.md) →

<!-- strongthium-links -->

---

<p align="center"><sub>
<b>Strongthium open-source tools:</b> <b>CD Keeper</b> · <a href="https://github.com/strongthium/emudhra-security-patch">eMudhra Security Patch</a> · <a href="https://github.com/strongthium/folder-size">Folder Size</a> · <a href="https://github.com/strongthium/health-reminder">Health Reminder</a> · <a href="https://github.com/strongthium/host-dossier">Host Dossier</a> · <a href="https://github.com/strongthium/music-id">Music ID</a> · <a href="https://github.com/strongthium/outbound-watch">Outbound Watch</a> · <a href="https://github.com/strongthium/paste-file">Paste File</a> · <a href="https://github.com/strongthium/raw-convert">RAW Convert</a> · <a href="https://github.com/strongthium/video-dispatch">Video Dispatch</a> · <a href="https://github.com/strongthium/webdav-server">WebDAV Server</a> · <a href="https://github.com/strongthium/which-windows">Which Windows</a> · <a href="https://github.com/strongthium/word-link">Word Link</a><br>
<b>More from Strongthium:</b> <a href="https://strongthium.com/linux-server-firewall">Guard</a> · <a href="https://strongthium.com/self-hosted-mail-server">Mail</a> · <a href="https://strongthium.com/self-hosted-live-chat">Chat</a> · <a href="https://strongthium.com/windows-ssh-client">Remote</a> · <a href="https://strongthium.com/twilio-sms-desktop-app">SMS</a> · <a href="https://strongthium.com/time-tracking-invoicing-software">Work</a> · <a href="https://strongthium.com/windows-registry-editor">Registry</a> · <a href="https://strongthium.com/cfml-server">DotCF</a> · <a href="https://strongthium.com/self-hosted-music-server">Music</a> · <a href="https://strongthium.com/video-conferencing-dial-up-modem">Convey</a><br>
<a href="https://strongthium.com">Strongthium Labs</a> · Take back control of your internet.
</sub></p>
