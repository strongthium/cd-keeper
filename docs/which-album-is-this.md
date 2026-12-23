<p align="center">
  <a href="https://strongthium.com" title="Strongthium Labs"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/banner-2200x440.png" alt="Strongthium Labs: Take back control of your internet."></a>
</p>

[CD Keeper](../README.md) › [Manual](README.md) › Which album is this?

# Which album is this?

The window for saying what a kept disc is. It opens by itself when a disc is done, with the most likely album picked
already, and later from **Change the album…** on the [Kept](kept.md) page and **Choose the album…** in
[Needs tags](needs-tags.md). The disc needn't be in the drive: its files are tagged again where they are.

When a disc is done, one click on **Yes, that's it** is all it takes. Nothing waits for it: the next disc is read
meanwhile, and when several are done their windows come one after another. **Later**, or closing the window, leaves the
disc tagged as the most likely one. In [Settings](settings.md) it can be asked only when a disc could be several albums,
or never.

<img src="pick.png" width="76%" alt="Which album is this?">

At the top, the disc: how many tracks, how long, and what it was kept as.

## Pick the album

As the window opens, it asks music-id for the releases the disc may be, by its disc ID or by its tracks' lengths, and,
when the disc has a name already (from CD-Text, say), searches for that too. The very same disc is often sold under more
than one name, on its own and in a set, and nothing on it says which: that's what the list is for.

| | |
|---|---|
| The search box | the album's name, with or without its artist, in either order. **Enter** or **Search** searches |
| A MusicBrainz address | pasted in the box (`https://musicbrainz.org/release/…`, or the release's MBID alone), that release is asked for |
| The line under them | how many releases could be this disc, and how many were left out because none of their discs has this disc's number of tracks |
| The list | each disc of a release that could be this one |

Each in the list:

| | |
|---|---|
| The cover | the release's front cover, or a plain disc when nobody has added one |
| The title | the release's, with *disc 2 of 2* and the disc's own title for a release of more than one, and its artist |
| The line under it | its date, country, label and catalog number, barcode and format, and its status when it isn't official |
| The last line | how it was found (*This disc's own ID is on it in MusicBrainz*, *Its tracks are as long as this disc's*, *Found by its name*), and how close its tracks' lengths are to this disc's: *every track the same length*, *within 0.3 s … on average*, or *… off this disc's, on average: another version, likely* |

Only the discs of a release with as many tracks as this one are listed. Those music-id found by the disc itself come
first; then the rest, closest in length first. The one the disc is tagged as now is at the top, and picked to begin with.

On the right, the one picked: its cover, everything that's published of it (when and where it came out, its label,
catalog number, barcode, format, type and genres), and its songs, each with its length on the disc beside its length on
the album. A length that's more than five seconds off is in bold.

Pick one, and **Tag it as this album** (or double-click it). **Yes, that's it** is for the one it's tagged as already.

**Other cover…** is for the right album with no cover, or the wrong one: it opens **Manual** filled in with the album,
to search for another cover or put a name right. Everything else published of the album is kept.

## Manual

<img src="pick-typed.png" width="76%" alt="Manual">

For a disc MusicBrainz doesn't have at all: **It's none of these**, or the tab. It opens there by itself when music-id
finds nothing. It starts with what the files' tags say now.

| | |
|---|---|
| **Album**, **Artist** | the album's name, and its artist. The album's name is needed |
| **Year** | four digits, or nothing |
| **Disc** … **of** … | for an album of more than one disc: its discs go in one folder, each in its own there (`Disk 2`) |
| The songs | one line for each track of the disc, with where it **Starts** and its **Length**, as the disc has them, to tell which is which. Type its **Song** name, and its **Artist** only where it isn't the album's. **Enter** goes to the next one. A name left blank is *Track* and its number |
| **Paste song names** | fills the names in from a list copied from a web page or anywhere, one a line: numbers before them and lengths after them are left out. Pasting a list in one song's box fills the songs from there down |

On the right, its cover, found on its own: it needn't be of an album with the same songs.

| | |
|---|---|
| The search box | an album's name, with or without its artist, or a MusicBrainz address: the covers found are shown under it. Click one to use it |
| **From a file…** | a picture of your own: a scan or a photo |
| **No cover** | takes away the one it has, when it's another album's |

Then **Tag it with these details**.

## Tagging

Either way, *Tagging the files…*, then the window closes:

- each file's tags and cover are put in place of the old ones, in the room kept in each file for them, without the
  audio being written again (tags too big for the room are written with a new copy of the file);
- the files, and the folder, are named for the new tags; the discs of a set go together in the album's folder;
- the cue sheet is written again, and the log keeps its words under the album's new name;
- the cover and the album's other art are fetched for a release from music-id; details typed in keep the cover the disc
  had, unless another is picked;
- when the album is a set, the other discs of it that were kept within a day of this one are tagged as the set's too,
  unless you've said otherwise for them;
- the checksum tags from CTDB are kept.

A disc tagged here is marked as tagged by hand, and music-id isn't asked about it again; if it's ever read again, it
stays what you said it is, with the cover you gave it. Tagging it again here is always possible. If a file has gone or is in use, it says so at the bottom, beside the buttons, and nothing more is done.

**Cancel** (**Later**, when a disc has just been done), or closing the window, changes nothing.

← [Needs tags](needs-tags.md) · [Contents](README.md) · [Settings](settings.md) →

<!-- strongthium-links -->

---

<p align="center"><sub>
<b>Strongthium open-source tools:</b> <b>CD Keeper</b> · <a href="https://github.com/strongthium/emudhra-security-patch">eMudhra Security Patch</a> · <a href="https://github.com/strongthium/folder-size">Folder Size</a> · <a href="https://github.com/strongthium/health-reminder">Health Reminder</a> · <a href="https://github.com/strongthium/host-dossier">Host Dossier</a> · <a href="https://github.com/strongthium/music-id">Music ID</a> · <a href="https://github.com/strongthium/outbound-watch">Outbound Watch</a> · <a href="https://github.com/strongthium/paste-file">Paste File</a> · <a href="https://github.com/strongthium/raw-convert">RAW Convert</a> · <a href="https://github.com/strongthium/video-dispatch">Video Dispatch</a> · <a href="https://github.com/strongthium/webdav-server">WebDAV Server</a> · <a href="https://github.com/strongthium/which-windows">Which Windows</a> · <a href="https://github.com/strongthium/word-link">Word Link</a><br>
<b>More from Strongthium:</b> <a href="https://strongthium.com/linux-server-firewall">Guard</a> · <a href="https://strongthium.com/self-hosted-mail-server">Mail</a> · <a href="https://strongthium.com/self-hosted-live-chat">Chat</a> · <a href="https://strongthium.com/windows-ssh-client">Remote</a> · <a href="https://strongthium.com/twilio-sms-desktop-app">SMS</a> · <a href="https://strongthium.com/time-tracking-invoicing-software">Work</a> · <a href="https://strongthium.com/windows-registry-editor">Registry</a> · <a href="https://strongthium.com/cfml-server">DotCF</a> · <a href="https://strongthium.com/self-hosted-music-server">Music</a> · <a href="https://strongthium.com/video-conferencing-dial-up-modem">Convey</a><br>
<a href="https://strongthium.com">Strongthium Labs</a> · Take back control of your internet.
</sub></p>
