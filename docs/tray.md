<p align="center">
  <a href="https://strongthium.com" title="Strongthium Labs"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/banner-2200x440.png" alt="Strongthium Labs: Take back control of your internet."></a>
</p>

[CD Keeper](../README.md) › [Manual](README.md) › The tray

# The tray

CD Keeper's icon in the notification area, by the clock. With the window closed, it goes on backing up every disc put
in, and says from here when one is kept or needs a hand.

## Closing the window

With **Keep backing up discs in the tray when the window is closed** on in [Settings](settings.md), as it is to begin
with, closing the window only hides it. The first time, a notice says so: *Still backing up discs. CD Keeper goes on in
the tray: put a disc in and it's kept. Quit is in its icon's menu.*

With it off, closing the window quits CD Keeper. If a disc is being read or written then, it asks first (see
[Quitting](#quitting)).

Only one CD Keeper runs at a time, so two can't both read the same disc: starting it again brings the window of the one
that's running to the front. `cd-keeper --minimized` starts it in the tray, without the window.

## The icon

| | |
|---|---|
| Hovering over it | says what it's doing: *CD Keeper: reading 1, writing 2*, or *CD Keeper: put a disc in* |
| A click | opens the window |
| A right-click | the menu |

The menu:

| | |
|---|---|
| **Open CD Keeper** | the window |
| **Needs tags** | the window, on [Needs tags](needs-tags.md) |
| **Open the music folder** | the music folder, in Explorer |
| **Quit CD Keeper** | quits: see below |

## Notices and sound

When a disc is done, with **Say so in a notice…** and **Play a sound then too** on in [Settings](settings.md):

| | |
|---|---|
| *Kept* | the album's name and artist. Windows' *Asterisk* sound |
| *Kept, but it needs tags* | music-id doesn't know it yet: it's in [Needs tags](needs-tags.md). Windows' *Exclamation* sound, as for the rest |
| *Kept, but read it again* | it couldn't be checked as good, and why |
| *Not kept* | something went wrong, and what: see [Messages](messages.md) |
| *Not an audio CD* | a disc with no music on it, left in its drive |

Clicking a notice opens the window on the page that has the disc. While the window is the one in front, there's no
notice, as the window shows it already; the sound plays all the same. Each disc is told of once.

## AutoPlay

Windows asks what to do with each CD put in (its AutoPlay), unless told to do nothing with audio CDs. CD Keeper tells
it not to, for the drives it's using, while **Back up each disc as soon as it's in a drive** is on: with the window in
front, and from the tray too, as Windows asks every program that has said it wants to be asked first.

## Quitting

**Quit CD Keeper** quits at once when no disc is on its way. When one is being read or written, it asks first: *A disc
is being read or written. Quitting stops it, and it isn't kept: it can be put in again later.* **No** goes on. A disc
stopped halfway leaves no files that look finished: see [How a disc is kept](how-a-disc-is-kept.md).

← [Settings](settings.md) · [Contents](README.md) · [How a disc is kept](how-a-disc-is-kept.md) →

<!-- strongthium-links -->

---

<p align="center"><sub>
<b>Strongthium open-source tools:</b> <b>CD Keeper</b> · <a href="https://github.com/strongthium/emudhra-security-patch">eMudhra Security Patch</a> · <a href="https://github.com/strongthium/folder-size">Folder Size</a> · <a href="https://github.com/strongthium/health-reminder">Health Reminder</a> · <a href="https://github.com/strongthium/host-dossier">Host Dossier</a> · <a href="https://github.com/strongthium/music-id">Music ID</a> · <a href="https://github.com/strongthium/outbound-watch">Outbound Watch</a> · <a href="https://github.com/strongthium/paste-file">Paste File</a> · <a href="https://github.com/strongthium/raw-convert">RAW Convert</a> · <a href="https://github.com/strongthium/video-dispatch">Video Dispatch</a> · <a href="https://github.com/strongthium/webdav-server">WebDAV Server</a> · <a href="https://github.com/strongthium/which-windows">Which Windows</a> · <a href="https://github.com/strongthium/word-link">Word Link</a><br>
<b>More from Strongthium:</b> <a href="https://strongthium.com/linux-server-firewall">Guard</a> · <a href="https://strongthium.com/self-hosted-mail-server">Mail</a> · <a href="https://strongthium.com/self-hosted-live-chat">Chat</a> · <a href="https://strongthium.com/windows-ssh-client">Remote</a> · <a href="https://strongthium.com/twilio-sms-desktop-app">SMS</a> · <a href="https://strongthium.com/time-tracking-invoicing-software">Work</a> · <a href="https://strongthium.com/windows-registry-editor">Registry</a> · <a href="https://strongthium.com/cfml-server">DotCF</a> · <a href="https://strongthium.com/self-hosted-music-server">Music</a> · <a href="https://strongthium.com/video-conferencing-dial-up-modem">Convey</a><br>
<a href="https://strongthium.com">Strongthium Labs</a> · Take back control of your internet.
</sub></p>
