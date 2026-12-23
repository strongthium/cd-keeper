<p align="center">
  <a href="https://strongthium.com" title="Strongthium Labs"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/banner-2200x440.png" alt="Strongthium Labs: Take back control of your internet."></a>
</p>

[CD Keeper](../README.md) › [Manual](README.md) › Queue

# Queue

The discs since CD Keeper started, newest first: those being read, those read and waiting to be written, those being
written, and those done. At most 20 are listed, or as many as [Settings](settings.md#the-window-and-the-tray)
says, and every one that isn't done yet. It's emptied when CD Keeper quits; the albums kept stay on the [Kept](kept.md) page.

![The Queue](queue.png)

Each disc's cover, its title, its artist, the drive it was in and when it was put in (with *disc 2 of 2* for a disc of an album of
more than one), what's published of the album, then where it has got to:

| | |
|---|---|
| *Being read: 62% read, about 1 minute left* | still in its drive, with a clock beside it: see [Discs](discs.md) |
| *Read and ejected: waiting to be written.* | out of the drive, waiting its turn. Every drive's discs are written one after another, oldest first |
| *Tagging*, *Writing the files* | being written: music-id's answer is read, the cover fetched, and the files written and checked |
| A tick, and how it was checked | kept: *Every track matches CTDB (24).*, *Read twice, the same.*, and so on, as on the [Kept](kept.md) page. **Open folder** opens the album's folder |
| A tag, or a warning sign, and how it was checked | kept, but in [Needs tags](needs-tags.md): music-id doesn't know it, or it's to be read again |
| A sign with a mark in it, and what went wrong | not kept: see [Messages](messages.md) |
| *Already kept, in …* | a disc kept before, ejected without being read again |

A drive is free for its next disc as soon as its last is ejected, while that one waits to be written or is being
written: putting discs in faster than they're written only makes the queue longer. Quitting CD Keeper while discs are
in it asks first, as they'd be stopped and not kept; put them in again later.

← [Discs](discs.md) · [Contents](README.md) · [Kept](kept.md) →

<!-- strongthium-links -->

---

<p align="center"><sub>
<b>Strongthium open-source tools:</b> <b>CD Keeper</b> · <a href="https://github.com/strongthium/emudhra-security-patch">eMudhra Security Patch</a> · <a href="https://github.com/strongthium/folder-size">Folder Size</a> · <a href="https://github.com/strongthium/health-reminder">Health Reminder</a> · <a href="https://github.com/strongthium/host-dossier">Host Dossier</a> · <a href="https://github.com/strongthium/music-id">Music ID</a> · <a href="https://github.com/strongthium/outbound-watch">Outbound Watch</a> · <a href="https://github.com/strongthium/paste-file">Paste File</a> · <a href="https://github.com/strongthium/raw-convert">RAW Convert</a> · <a href="https://github.com/strongthium/video-dispatch">Video Dispatch</a> · <a href="https://github.com/strongthium/webdav-server">WebDAV Server</a> · <a href="https://github.com/strongthium/which-windows">Which Windows</a> · <a href="https://github.com/strongthium/word-link">Word Link</a><br>
<b>More from Strongthium:</b> <a href="https://strongthium.com/linux-server-firewall">Guard</a> · <a href="https://strongthium.com/self-hosted-mail-server">Mail</a> · <a href="https://strongthium.com/self-hosted-live-chat">Chat</a> · <a href="https://strongthium.com/windows-ssh-client">Remote</a> · <a href="https://strongthium.com/twilio-sms-desktop-app">SMS</a> · <a href="https://strongthium.com/time-tracking-invoicing-software">Work</a> · <a href="https://strongthium.com/windows-registry-editor">Registry</a> · <a href="https://strongthium.com/cfml-server">DotCF</a> · <a href="https://strongthium.com/self-hosted-music-server">Music</a> · <a href="https://strongthium.com/video-conferencing-dial-up-modem">Convey</a><br>
<a href="https://strongthium.com">Strongthium Labs</a> · Take back control of your internet.
</sub></p>
