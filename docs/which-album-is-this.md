<p align="center">
  <a href="https://strongthium.com" title="Strongthium Labs"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/banner-2200x440.png" alt="Strongthium Labs: Take back control of your internet."></a>
</p>

[CD Keeper](../README.md) › [Manual](README.md) › Which album is this?

# Which album is this?

The window for saying what a kept disc is: for a disc music-id didn't know, or to tag one as another release than the
one it was tagged as. It opens from **Choose the album…** in [Needs tags](needs-tags.md) and **Change the album…** on
the [Kept](kept.md) page. The disc needn't be in the drive: its files are tagged again where they are.

<img src="pick.png" width="76%" alt="Which album is this?">

At the top, the disc: how many tracks, how long, and what it was kept as.

## Find it in music-id

As the window opens, it asks music-id for the releases the disc may be, by its disc ID or by its tracks' lengths, and,
when the disc has a name already (from CD-Text, say), searches for that too.

| | |
|---|---|
| **Artist**, **Album** | what to search for: the album's name, and its artist if you know it. **Enter** or **Search** searches |
| A MusicBrainz address | pasted in **Album** (`https://musicbrainz.org/release/…`, or the release's MBID alone), that release is asked for |
| The line under them | how many releases could be this disc, and how many were left out because none of their discs has this disc's number of tracks |
| The list | each disc of a release that could be this one |

Each in the list:

| | |
|---|---|
| The title | the release's, with *disc 2 of 2* and the disc's own title for a release of more than one, and its artist |
| The line under it | its date, country, label and catalog number, barcode and format, and its status when it isn't official |
| The last line | how it was found (*This disc's own ID is on it in MusicBrainz*, *Its tracks are as long as this disc's*, *Found by its name*), and how close its tracks' lengths are to this disc's: *every track the same length*, *within 0.3 s … on average*, or *… off this disc's, on average: another version, likely* |

Only the discs of a release with as many tracks as this one are listed. Those music-id found by the disc itself come
first; then the rest, closest in length first. The one the disc is tagged as now is picked to begin with.

Pick one, and **Tag the disc as this album** (or double-click it).

## Type the details

<img src="pick-typed.png" width="76%" alt="Type the details">

For a disc MusicBrainz doesn't have at all. It starts with what the files' tags say now.

| | |
|---|---|
| **Album**, **Artist** | the album's name, and its artist. The album's name is needed |
| **Year** | four digits, or nothing |
| **Disc** … **of** … | for an album of more than one disc: its discs go in one folder, named with the disc first |
| The tracks | each track's **Title**, and its **Artist, if not the album's** (on a compilation, say). A title left blank is *Track* and its number |

Then **Tag the disc with these details**.

## Tagging

Either way, *Tagging the files…*, then the window closes:

- each file's tags and cover are put in place of the old ones, in the room kept in each file for them, without the
  audio being written again (tags too big for the room are written with a new copy of the file);
- the files, and the folder, are named for the new tags; another disc of the same album already kept joins its folder;
- the cue sheet is written again, and the log keeps its words under the album's new name;
- the cover is fetched for a release from music-id; details typed in keep the cover the disc had;
- the checksum tags from CTDB are kept.

A disc tagged here is marked as tagged by hand, and music-id isn't asked about it again. Tagging it again here is
always possible. If a file has gone or is in use, it says so at the bottom, beside the buttons, and nothing more is done.

**Cancel**, or closing the window, changes nothing.

← [Needs tags](needs-tags.md) · [Contents](README.md) · [Settings](settings.md) →

<!-- strongthium-links -->

---

<p align="center"><sub>
<b>Strongthium open-source tools:</b> <b>CD Keeper</b> · <a href="https://github.com/strongthium/emudhra-security-patch">eMudhra Security Patch</a> · <a href="https://github.com/strongthium/folder-size">Folder Size</a> · <a href="https://github.com/strongthium/health-reminder">Health Reminder</a> · <a href="https://github.com/strongthium/host-dossier">Host Dossier</a> · <a href="https://github.com/strongthium/music-id">Music ID</a> · <a href="https://github.com/strongthium/outbound-watch">Outbound Watch</a> · <a href="https://github.com/strongthium/raw-convert">RAW Convert</a> · <a href="https://github.com/strongthium/video-dispatch">Video Dispatch</a> · <a href="https://github.com/strongthium/webdav-server">WebDAV Server</a> · <a href="https://github.com/strongthium/which-windows">Which Windows</a> · <a href="https://github.com/strongthium/word-link">Word Link</a><br>
<b>More from Strongthium:</b> <a href="https://strongthium.com/linux-server-firewall">Guard</a> · <a href="https://strongthium.com/self-hosted-mail-server">Mail</a> · <a href="https://strongthium.com/self-hosted-live-chat">Chat</a> · <a href="https://strongthium.com/windows-ssh-client">Remote</a> · <a href="https://strongthium.com/twilio-sms-desktop-app">SMS</a> · <a href="https://strongthium.com/time-tracking-invoicing-software">Work</a> · <a href="https://strongthium.com/windows-registry-editor">Registry</a> · <a href="https://strongthium.com/cfml-server">DotCF</a> · <a href="https://strongthium.com/self-hosted-music-server">Music</a> · <a href="https://strongthium.com/video-conferencing-dial-up-modem">Convey</a><br>
<a href="https://strongthium.com">Strongthium Labs</a> · Take back control of your internet.
</sub></p>
