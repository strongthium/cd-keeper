<p align="center">
  <a href="https://strongthium.com" title="Strongthium Labs"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/banner-2200x440.png" alt="Strongthium Labs: Take back control of your internet."></a>
</p>

[CD Keeper](../README.md) › [Manual](README.md) › Needs tags

# Needs tags

The discs that wait for something: those music-id didn't know when they were kept, and those to be read again. Every
one of them is kept already, its files in the music folder; nothing here holds up the next disc. The most recent is at
the top, and every one is listed, however many there are.

![Needs tags](needs-tags.png)

## Discs music-id doesn't know

A disc music-id has no release for (a rare pressing, or one MusicBrainz doesn't have yet), or that it couldn't be asked
about (the server wasn't running, say), is kept anyway, with a tag beside it:

- with CD-Text on the disc, named and tagged from it: the album, its artist and each track's title;
- without, as *Unknown album* and the start of its disc ID (*Unknown album 4f7a2c1e*), by *Unknown artist*, its tracks
  *Track 1*, *Track 2*…

Under it, how it was checked, then *music-id doesn't know it yet: tagged from the disc.*, or *Not tagged:* and why
music-id couldn't be asked.

It's tagged by itself as soon as music-id knows it: music-id is asked again about every disc here when CD Keeper
starts, every six hours while it runs, and when **Check and ask again** is pressed. A disc it knows now is tagged again
in place, its files and folder named anew, and moves to [Kept](kept.md). **Check and ask again** says how many it
tagged, or *music-id doesn't know any more of these yet.*

**Choose the album…** finds it in music-id yourself, by its name or a MusicBrainz address, or takes the names of its
songs and a cover from you: see [Which album is this?](which-album-is-this.md). A disc tagged by hand isn't asked about again.

The bin removes a disc, as on the Kept page: see [Removing a disc](kept.md#removing-a-disc).

## Discs to read again

With a warning sign beside them, and why:

| | |
|---|---|
| *2 tracks don't match CTDB: read it again.* | those tracks' checksums aren't CTDB's, even after reading them again slowly and trying CTDB's repair data: a scratch, most likely |
| *12 sectors never read the same twice: read it again.* | those sectors gave a different answer each time they were read, until the time for reading again ran out (10 minutes, in [Settings](settings.md)) |

Their files are checked against CTDB again when CD Keeper starts, once a week, and with **Check and ask again**: CTDB
may have come to have more copies of them. One that matches moves to [Kept](kept.md) without its disc.

Such a disc is kept all the same, as well as it could be read, with its tags. Clean the disc, put it in again, and it's
read again from the start; or try it in another drive. Once it reads as good, it moves to [Kept](kept.md).

← [Kept](kept.md) · [Contents](README.md) · [Which album is this?](which-album-is-this.md) →

<!-- strongthium-links -->

---

<p align="center"><sub>
<b>Strongthium open-source tools:</b> <b>CD Keeper</b> · <a href="https://github.com/strongthium/emudhra-security-patch">eMudhra Security Patch</a> · <a href="https://github.com/strongthium/folder-size">Folder Size</a> · <a href="https://github.com/strongthium/health-reminder">Health Reminder</a> · <a href="https://github.com/strongthium/host-dossier">Host Dossier</a> · <a href="https://github.com/strongthium/music-id">Music ID</a> · <a href="https://github.com/strongthium/outbound-watch">Outbound Watch</a> · <a href="https://github.com/strongthium/paste-file">Paste File</a> · <a href="https://github.com/strongthium/raw-convert">RAW Convert</a> · <a href="https://github.com/strongthium/video-dispatch">Video Dispatch</a> · <a href="https://github.com/strongthium/webdav-server">WebDAV Server</a> · <a href="https://github.com/strongthium/which-windows">Which Windows</a> · <a href="https://github.com/strongthium/word-link">Word Link</a><br>
<b>More from Strongthium:</b> <a href="https://strongthium.com/linux-server-firewall">Guard</a> · <a href="https://strongthium.com/self-hosted-mail-server">Mail</a> · <a href="https://strongthium.com/self-hosted-live-chat">Chat</a> · <a href="https://strongthium.com/windows-ssh-client">Remote</a> · <a href="https://strongthium.com/twilio-sms-desktop-app">SMS</a> · <a href="https://strongthium.com/time-tracking-invoicing-software">Work</a> · <a href="https://strongthium.com/windows-registry-editor">Registry</a> · <a href="https://strongthium.com/cfml-server">DotCF</a> · <a href="https://strongthium.com/self-hosted-music-server">Music</a> · <a href="https://strongthium.com/video-conferencing-dial-up-modem">Convey</a><br>
<a href="https://strongthium.com">Strongthium Labs</a> · Take back control of your internet.
</sub></p>
