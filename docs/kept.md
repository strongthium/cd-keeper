<p align="center">
  <a href="https://strongthium.com" title="Strongthium Labs"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/banner-2200x440.png" alt="Strongthium Labs: Take back control of your internet."></a>
</p>

[CD Keeper](../README.md) › [Manual](README.md) › Kept

# Kept

The discs CD Keeper has kept, the most recent at the top, with how each was checked. The 20 most recent are listed;
[Settings](settings.md#the-window-and-the-tray) has how many, and can list every one.

![The Kept page](kept.png)

Under the title, how many discs are kept in all, and in which music folder. Each disc of an album is a line of its own:

| | |
|---|---|
| The cover | the album's, or a plain disc when it has none |
| The title | the album's |
| Under it | the album artist, *disc 1 of 2* for a disc of an album of more than one, and when it was kept |
| The next line | what's published of it: when and where it came out, its label and catalog number, its barcode, its format, and the year the album first came out when that's another |
| How it was checked | see below |
| **Change the album…** | opens [Which album is this?](which-album-is-this.md), to tag the disc as another release (another country's pressing, a reissue) or with details of your own, without the disc |
| **Open folder** | opens the disc's folder in Explorer, when it's there |
| The bin | removes the disc: see [Removing a disc](#removing-a-disc) |

**Add all details and art to … discs** is there when some discs were tagged before CD Keeper kept everything that's
published: it adds the rest of the details, and the album's other art, to their files. The music isn't touched, the discs
aren't needed, and each stays the album it is.

How a disc was checked:

| | |
|---|---|
| *Every track matches CTDB (24).* | every track's checksum is the same as in CTDB, the CUETools database, which has the checksums of other people's copies of the disc. The number is how many copies agree, of the track with the fewest |
| *Read twice, the same.* | CTDB doesn't have the disc, or wasn't asked: every sector was read twice and compared, and was the same both times (or was read again until it was) |
| *1 of them repaired.* | after the first: a track that a scratch had damaged was put right with CTDB's repair data, and then matched: see [Putting a damaged disc right](how-a-disc-is-kept.md#putting-a-damaged-disc-right) |
| *Tagged again, as disc 2 of the set it was kept with.* | after any of these: it was tagged as the same disc sold on its own, until another disc of its set was kept |
| *Tagged later, from music-id.* | after any of these: music-id didn't know the disc when it was kept, and has been asked again since |
| *Tagged by hand.* | after any of these: tagged with [Which album is this?](which-album-is-this.md) |

A disc that couldn't be checked as good is listed in [Needs tags](needs-tags.md) instead, to be read again.

Putting a kept disc in again doesn't read it again: it's known by its disc ID, said to be *Already kept*, and ejected.
If its files have gone since (its folder deleted, say), it's read and kept again.

## Removing a disc

The bin beside a disc, here or on [Needs tags](needs-tags.md), asks first:

![Removing a disc](remove.png)

| | |
|---|---|
| **The other disc of it too** | for a set, the rest of it goes with it |
| **Move to the Recycle Bin** | the disc's songs, its cue sheet and log, and its cover go to Windows' Recycle Bin, where they can be put back from, and the disc is taken off the list |
| **Delete for good** | in its place when the Recycle Bin of the music folder's drive is switched off, hasn't the room, or isn't there (a network drive's): the files can't be put back |
| **Keep the files** | only takes the disc off the list: its files stay where they are |
| **Cancel** | leaves everything as it was |

Only the disc's own files go: another disc's, and anything else you've put in the folder, stay. The folder goes too once
it's empty. If a song is in use, nothing goes, and the window says so.

A disc removed is backed up again when it's put in again.

← [Queue](queue.md) · [Contents](README.md) · [Needs tags](needs-tags.md) →

<!-- strongthium-links -->

---

<p align="center"><sub>
<b>Strongthium open-source tools:</b> <b>CD Keeper</b> · <a href="https://github.com/strongthium/emudhra-security-patch">eMudhra Security Patch</a> · <a href="https://github.com/strongthium/folder-size">Folder Size</a> · <a href="https://github.com/strongthium/health-reminder">Health Reminder</a> · <a href="https://github.com/strongthium/host-dossier">Host Dossier</a> · <a href="https://github.com/strongthium/music-id">Music ID</a> · <a href="https://github.com/strongthium/outbound-watch">Outbound Watch</a> · <a href="https://github.com/strongthium/paste-file">Paste File</a> · <a href="https://github.com/strongthium/raw-convert">RAW Convert</a> · <a href="https://github.com/strongthium/video-dispatch">Video Dispatch</a> · <a href="https://github.com/strongthium/webdav-server">WebDAV Server</a> · <a href="https://github.com/strongthium/which-windows">Which Windows</a> · <a href="https://github.com/strongthium/word-link">Word Link</a><br>
<b>More from Strongthium:</b> <a href="https://strongthium.com/linux-server-firewall">Guard</a> · <a href="https://strongthium.com/self-hosted-mail-server">Mail</a> · <a href="https://strongthium.com/self-hosted-live-chat">Chat</a> · <a href="https://strongthium.com/windows-ssh-client">Remote</a> · <a href="https://strongthium.com/twilio-sms-desktop-app">SMS</a> · <a href="https://strongthium.com/time-tracking-invoicing-software">Work</a> · <a href="https://strongthium.com/windows-registry-editor">Registry</a> · <a href="https://strongthium.com/cfml-server">DotCF</a> · <a href="https://strongthium.com/self-hosted-music-server">Music</a> · <a href="https://strongthium.com/video-conferencing-dial-up-modem">Convey</a><br>
<a href="https://strongthium.com">Strongthium Labs</a> · Take back control of your internet.
</sub></p>
