<p align="center">
  <a href="https://strongthium.com" title="Strongthium Labs"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/banner-2200x440.png" alt="Strongthium Labs: Take back control of your internet."></a>
</p>

[CD Keeper](../README.md) › [Manual](README.md) › The files

# The files

What CD Keeper writes for each disc, and where.

## Folders and names

```
D:\Music\                                 the music folder (Settings)
  Bea Singer\
    Northern Lights (1997)\               {album artist}\{album} ({year})
      01 Early Light.flac                 {track} {title}
      02 Harbour Road.flac
      ...
      cover.jpg
      Northern Lights.cue
      Northern Lights.log
  Ada Band\
    Live at the Hall (1997)\              an album of two discs
      Disk 1\                             Disk {disc}
        01 Opening.flac
        ...
        cover.jpg
        Live at the Hall (disc 1).cue
        Live at the Hall (disc 1).log
      Disk 2\
        01 Encore.flac
        ...
        cover.jpg
        Live at the Hall (disc 2).cue
        Live at the Hall (disc 2).log
```

An album of one disc goes straight in its folder. Each disc of a set goes in a folder of its own in the album's, with
its cover, cue sheet and log. A set kept by an earlier CD Keeper, with every disc together in the album's folder
(`1-01 Opening.flac`, `2-01 Encore.flac`), is put in these folders by itself, half a minute after CD Keeper starts:
its files are moved and renamed, and nothing in the songs changes. One whose folder you've renamed or moved is left as
it is, and so is a disc with a song in use, until the next time.

The patterns are in [Settings](settings.md). Names are made safe for Windows:

| | |
|---|---|
| `: ` (a colon and a space) | ` - `: *Best Of: The Years* is `Best Of - The Years` |
| `:` | `-` |
| `"` | `'` |
| `< > \| ? * / \` | `_`; a `/` or `\` in a value (*AC/DC*) is a `-`, so it can't start a folder |
| Dots and spaces at the end | left off |
| A device's name (`CON`, `NUL`, `COM1`…) | starts with `_` |
| More than 120 characters | cut to 120 |
| A value that's empty | its brackets go too: `{album} ({year})` with no year is just the album |

A folder already holding this disc's files is never written over: the new copy goes beside it, as
`Northern Lights (1997) (copy 2)`. A disc read again (one listed to be read again) takes the place of its earlier read.

## The FLAC files

One a track, from the track's start to the next track's start: a track's pregap is at the end of the track before it,
as on the disc. FLAC is lossless: each file decodes to exactly the disc's audio, which CD Keeper checks, sample for
sample, before it keeps it. They're 16-bit, 44.1 kHz and stereo, as on the CD, and smaller than its audio by how much
the music allows: a disc of classical music came to 46% of it.

Each file has, besides the audio:

| | |
|---|---|
| Its tags | below |
| The cover | the front cover, at most the size in Settings (1,200 pixels across, to begin with) |
| The album's other art | its back, the pages of its booklet, the disc, and anything else people have added to the Cover Art Archive for it, each marked as what it shows: up to 16 pictures and 8 MB in each file. Settings has a switch for it |
| Room | 16 KB kept free, so tags and covers can be changed later without the audio being written again |

## Tags

Vorbis comments, under the names [MusicBrainz Picard](https://picard.musicbrainz.org/) writes, so other taggers and
music servers read them as their own:

| | |
|---|---|
| `TITLE`, `ARTIST`, `ARTISTS`, `ARTISTSORT` | the track's title, its artist as credited, each of its artists, and the name to sort by |
| `ALBUM`, `ALBUMARTIST`, `ALBUMARTISTSORT` | the album's |
| `TRACKNUMBER`, `TRACKTOTAL`, `DISCNUMBER`, `DISCTOTAL`, `DISCSUBTITLE` | where it is on the album |
| `DATE`, `ORIGINALDATE`, `ORIGINALYEAR` | when this release came out, and when the album first did |
| `GENRE` | up to three, the track's or else the album's |
| `LABEL`, `CATALOGNUMBER`, `BARCODE`, `RELEASECOUNTRY`, `RELEASESTATUS`, `RELEASETYPE`, `MEDIA`, `LANGUAGE`, `SCRIPT` | the release's |
| `COMPILATION` | `1` for a compilation, or an album by Various Artists |
| `ISRC` | the track's, from the disc itself and from MusicBrainz |
| `PERFORMER` | who plays on the recording, where the track is credited to someone else: a classical album's tracks are their composers', and this is the orchestra, conductor and soloists |
| `MUSICBRAINZ_TRACKID`, `MUSICBRAINZ_RELEASETRACKID`, `MUSICBRAINZ_ALBUMID`, `MUSICBRAINZ_RELEASEGROUPID`, `MUSICBRAINZ_ARTISTID`, `MUSICBRAINZ_ALBUMARTISTID`, `MUSICBRAINZ_DISCID` | MusicBrainz's IDs for the recording, the release's track, the release, its group, the artists and the disc |
| `CTDBTRACKCONFIDENCE`, `CTDBDISCCONFIDENCE` | how many copies in CTDB agree with this track, and with the whole disc, when CTDB was asked |

A disc music-id doesn't know has only what the disc itself gives: from its CD-Text the titles, artists and genre; its barcode and ISRCs; and its disc ID.

## cover.jpg

The whole front cover, as the Cover Art Archive has it (`cover.png` when it's a PNG), beside the files.

## The cue sheet

One a disc, named for the album (and the disc, for an album of more than one): each track's file, its pregap as a time
in the file before it ("gaps appended", as Exact Audio Copy writes them), its ISRC, its pre-emphasis and copy flags,
and the disc's catalog number and CD-Text. With it, the disc can be burned back as it was.

## The log

One a disc, beside its cue sheet, saying how it was read:

| | |
|---|---|
| The album | its artist and title, what's published of it, and the MusicBrainz release it was tagged from, or that music-id didn't know it |
| The drive | its letter, name and serial number, its read offset and where it comes from (learned from three discs, typed, or found from CTDB on this disc), and whether it gave C2 error bits |
| The read | once at full speed or twice and compared, how fast and how long, and how many sectors were read again |
| The disc | its MusicBrainz and freedb IDs, its table of contents, and its catalog number |
| CTDB | not asked, didn't have it, couldn't be asked (and why), or each track's checksum and how many copies agree |
| Each track | its file, its checksum and how many copies in CTDB match it, and whether it was read again, repaired (and how many samples), or has sectors that never read the same twice |
| The last line | *Every track is an exact copy…*, or what couldn't be confirmed, and what to do |

A track's *+681 samples on* means it matches copies whose audio starts that many samples later: another pressing of the
same music.

Tagging the disc again later keeps the log's words, under the album's new name. A disc whose files were checked again,
and matched, has a line added at the end saying so.

← [How a disc is kept](how-a-disc-is-kept.md) · [Contents](README.md) · [About and updates](about.md) →

<!-- strongthium-links -->

---

<p align="center"><sub>
<b>Strongthium open-source tools:</b> <b>CD Keeper</b> · <a href="https://github.com/strongthium/emudhra-security-patch">eMudhra Security Patch</a> · <a href="https://github.com/strongthium/folder-size">Folder Size</a> · <a href="https://github.com/strongthium/health-reminder">Health Reminder</a> · <a href="https://github.com/strongthium/host-dossier">Host Dossier</a> · <a href="https://github.com/strongthium/music-id">Music ID</a> · <a href="https://github.com/strongthium/outbound-watch">Outbound Watch</a> · <a href="https://github.com/strongthium/paste-file">Paste File</a> · <a href="https://github.com/strongthium/raw-convert">RAW Convert</a> · <a href="https://github.com/strongthium/video-dispatch">Video Dispatch</a> · <a href="https://github.com/strongthium/webdav-server">WebDAV Server</a> · <a href="https://github.com/strongthium/which-windows">Which Windows</a> · <a href="https://github.com/strongthium/word-link">Word Link</a><br>
<b>More from Strongthium:</b> <a href="https://strongthium.com/linux-server-firewall">Guard</a> · <a href="https://strongthium.com/self-hosted-mail-server">Mail</a> · <a href="https://strongthium.com/self-hosted-live-chat">Chat</a> · <a href="https://strongthium.com/windows-ssh-client">Remote</a> · <a href="https://strongthium.com/twilio-sms-desktop-app">SMS</a> · <a href="https://strongthium.com/time-tracking-invoicing-software">Work</a> · <a href="https://strongthium.com/windows-registry-editor">Registry</a> · <a href="https://strongthium.com/cfml-server">DotCF</a> · <a href="https://strongthium.com/self-hosted-music-server">Music</a> · <a href="https://strongthium.com/video-conferencing-dial-up-modem">Convey</a><br>
<a href="https://strongthium.com">Strongthium Labs</a> · Take back control of your internet.
</sub></p>
