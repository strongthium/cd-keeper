<p align="center">
  <a href="https://strongthium.com" title="Strongthium Labs"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/banner-2200x440.png" alt="Strongthium Labs: Take back control of your internet."></a>
</p>

[CD Keeper](../README.md) › [Manual](README.md) › How a disc is kept

# How a disc is kept

What happens to each disc, from the moment it's put in to its album in the music folder. Every drive goes through this
with its own disc, at the same time as the others; only the writing, at the end, is shared.

## 1. Looking at it

A second or two: the disc's table of contents and its CD-Text, and from them its MusicBrainz disc ID and its freedb ID.

- A disc with no audio tracks is *Not an audio CD*, and is left in the drive.
- An Enhanced CD (music, then a data track for a computer) is kept for its music; the data track is left out.
- A disc kept already, tagged or waiting for tags, is *Already kept* and ejected without being read. One whose files
  have gone since, or that's to be read again, is read.

## 2. Asking about it, while it's read

As reading starts, and without holding it up:

- **music-id** is asked which releases the disc is: by its disc ID, or, when MusicBrainz doesn't have that, by its
  tracks' lengths;
- **CTDB** (the CUETools database, at `db.cue.tools`) is asked for the checksums of other people's copies of it. Only
  the table of contents is sent. CTDB is asked one question at a time, two seconds apart, for every drive together;
  its answers are kept, so a disc put in again asks nothing. After CTDB has failed to answer, it isn't asked again for
  an hour, and discs are read twice instead (see 4).

## 3. Reading it

Once through, from the first audio sector to the last, at the drive's fastest, without stopping for a part that didn't
read well: whether it matters is known once the disc is checked. In the same reads:

- the drive's **C2 error bits**, where it gives them (most drives do): the drive's own word that it couldn't read a
  part well;
- the disc's **sub-channel** at the start and end of each track, for the disc's catalog number (its barcode), each
  track's ISRC, and the index points (pregaps) for the cue sheet. Each is taken only when two reads of it agree.

The last part of the disc is read a sector at a time, as some drives read the very end of a disc wrongly in bigger
reads.

The audio goes to a work file in the music folder's `.cd-keeper` folder as it's read, not to memory alone, and is
corrected for the drive's **read offset**: every drive reads a little early or late, by a number of samples that's
the same for every disc. Where it comes from is in [The drive's read offset](#the-drives-read-offset).

## 4. Checking it

With **Check against the CUETools database** on:

- **CTDB has the disc**: each track's checksum is worked out and compared with every version of the disc CTDB has. The same
  album pressed twice often starts a few hundred samples earlier or later, so each track is compared at every place it
  could start, not only its own. *Every track matches CTDB (24)*: the number is how many copies agree, of the track with
  the fewest. A track that matches is exactly right, whatever the drive said of it, and isn't read again.
- **A track doesn't match**: see [Putting a damaged disc right](#putting-a-damaged-disc-right).
- **CTDB has only other versions of it**, none of whose tracks match: it's read twice, as a disc CTDB doesn't have.
- **CTDB doesn't have it, or couldn't be asked**: the whole disc is read a second time and compared, sector for sector
  (*Reading … again, to compare*). A sector that differs is read again fresh until two reads agree. *Read twice, the
  same.*

With it off, every disc is read twice.

### Putting a damaged disc right

For a track that doesn't match CTDB, in this order, checking again after each and stopping as soon as it matches:

1. **CTDB's repair data**, when two or more people's copies agree on it: enough about the disc to work out what a scratched
   part should be, when not too much of it is lost. Nothing has to be read again, and it's kept only when the
   track's checksum is then CTDB's. The log says how many samples were repaired.
2. **The parts that read badly**, again, fresh from the disc and slowly: the drive at 8 times a CD's speed, then at 4,
   as a scratched disc often reads better slowly. Each until two reads agree, up to 16 times a sector.
3. **The whole of the track**, again, slowly, and compared.
4. **CTDB's repair data** again, now that less is wrong.

A sector that comes back the same five times, with the drive saying each time that it's bad, isn't tried further: some
discs were made with such errors on purpose, to stop them being copied, and no number of reads changes them. CTDB says
whether what came back is right, and can put it right where it isn't.

The same goes for the discs to be read again that are kept already: their files are checked against CTDB again when CD
Keeper starts, once a week, and with **Check and ask again**, without the disc.

### The drive's read offset

A drive learns its own from **three discs that CTDB has**. All three have to match CTDB at the same offset: a disc may be
a pressing whose audio starts a few hundred samples from the one CTDB has, so one alone could be wrong. The [Discs](discs.md)
page and [Settings](settings.md) say how many agree so far.

The three are best popular albums, on discs that were pressed in a factory: a burned disc carries the offset of the drive
that burned it. They needn't be put in for this alone: they're backed up as any other, and each is kept as it matches
CTDB. A disc CTDB doesn't have, put in before the three have agreed, is read with the best guess so far, and its line says
*Its drive's read offset isn't known yet*: its tracks may start a
few hundredths of a second early or late, and as much may be missing at the disc's very start or end.

CD Keeper can also hold a list of drive models' offsets, to use from the first disc. It's empty for now, so every drive
learns.

Reading again stops after the time in Settings (10 minutes to begin with): the disc is kept with what it had, and listed
to be read again. A sector that never read the same twice is kept as the read given most often.

## 5. Ejecting it

As soon as it's checked, with **Eject it once it's read and checked** on. The drive is free for the next disc, while
this one is written. A drive that won't eject (a laptop's, say) keeps the disc: it's done all the same.

## 6. Writing it

Every drive's discs are written one at a time, oldest first, in one queue:

1. **The tags.** Of the releases music-id gave, the one whose barcode is the disc's catalog number; then a set that other discs
   kept are of, when this one of it isn't kept yet; then the one with the most of the disc's ISRCs; then the one whose names are its CD-Text's; then one from your **Countries to prefer**;
   then music-id's own order (official, not a compilation, earliest first). A match by disc ID always comes before one
   by tracks' lengths. The disc of a set is often sold on its own too, under another name: the first ones put in may be
   tagged so, and are tagged again by themselves as the set's once another disc of it, kept within a day, says which it is. A disc music-id doesn't know is tagged from its CD-Text, or as *Unknown album*: see
   [Needs tags](needs-tags.md).
2. **The cover**, and the back, booklet and disc where people have added them, from the Cover Art Archive: once, then
   kept.
3. **The files**: one FLAC file a track, encoded on every processor but one. Each is written under a work name, then
   **decoded again and compared with the disc's audio, sample for sample**, and only then given its name. A stop halfway
   never leaves a file that looks finished.
4. **The cover, cue sheet and log** beside them. See [The files](the-files.md).
5. **The library**: the disc's ID, its tracks and how it was read, for the [Kept](kept.md) and
   [Needs tags](needs-tags.md) pages, for knowing the disc when it's put in again, and for tagging it later.

The work file is deleted once the disc is written, and the `.cd-keeper` folder once it's empty.

Then [Which album is this?](which-album-is-this.md) asks whether it's the right album, while the next disc is read.

How it went is the disc's standing: **Kept** when it was checked as good and music-id knew it; **Needs tags** when it
was good and music-id didn't know it; **to be read again** when a track didn't match CTDB or a sector never read the
same twice.

← [The tray](tray.md) · [Contents](README.md) · [The files](the-files.md) →

<!-- strongthium-links -->

---

<p align="center"><sub>
<b>Strongthium open-source tools:</b> <b>CD Keeper</b> · <a href="https://github.com/strongthium/emudhra-security-patch">eMudhra Security Patch</a> · <a href="https://github.com/strongthium/folder-size">Folder Size</a> · <a href="https://github.com/strongthium/health-reminder">Health Reminder</a> · <a href="https://github.com/strongthium/host-dossier">Host Dossier</a> · <a href="https://github.com/strongthium/music-id">Music ID</a> · <a href="https://github.com/strongthium/outbound-watch">Outbound Watch</a> · <a href="https://github.com/strongthium/paste-file">Paste File</a> · <a href="https://github.com/strongthium/raw-convert">RAW Convert</a> · <a href="https://github.com/strongthium/video-dispatch">Video Dispatch</a> · <a href="https://github.com/strongthium/webdav-server">WebDAV Server</a> · <a href="https://github.com/strongthium/which-windows">Which Windows</a> · <a href="https://github.com/strongthium/word-link">Word Link</a><br>
<b>More from Strongthium:</b> <a href="https://strongthium.com/linux-server-firewall">Guard</a> · <a href="https://strongthium.com/self-hosted-mail-server">Mail</a> · <a href="https://strongthium.com/self-hosted-live-chat">Chat</a> · <a href="https://strongthium.com/windows-ssh-client">Remote</a> · <a href="https://strongthium.com/twilio-sms-desktop-app">SMS</a> · <a href="https://strongthium.com/time-tracking-invoicing-software">Work</a> · <a href="https://strongthium.com/windows-registry-editor">Registry</a> · <a href="https://strongthium.com/cfml-server">DotCF</a> · <a href="https://strongthium.com/self-hosted-music-server">Music</a> · <a href="https://strongthium.com/video-conferencing-dial-up-modem">Convey</a><br>
<a href="https://strongthium.com">Strongthium Labs</a> · Take back control of your internet.
</sub></p>
