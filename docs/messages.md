<p align="center">
  <a href="https://strongthium.com" title="Strongthium Labs"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/banner-2200x440.png" alt="Strongthium Labs: Take back control of your internet."></a>
</p>

[CD Keeper](../README.md) › [Manual](README.md) › Messages

# Messages

What CD Keeper can say when something doesn't go as planned, where it says it, and what to do.

## A disc

On the [Discs](discs.md) page, the [Queue](queue.md), and in a notice from [the tray](tray.md). A disc that wasn't kept
says *Not kept: First Album* on the Discs page, with the reason under it; the Queue and the notice give the reason.

| | |
|---|---|
| *Not an audio CD* | the disc has no audio tracks (a CD-ROM, a DVD). It's left in the drive |
| *Already kept, in …* | the disc was kept before, and its files are still there: it's ejected, not read. To keep it again, [remove it](kept.md#removing-a-disc) first |
| *Couldn't read the disc*, with a reason | the drive wouldn't give the disc's table of contents: the disc upside down, badly scratched, or not a CD. Clean it, or try another drive |
| *Stopped.* | CD Keeper quit (or was updated) while the disc was read. Put it in again |
| *Stopped before it was written.* | CD Keeper quit while the disc waited to be written, or was written. Put it in again: no file of it looks finished |
| The drive's or Windows' own words | the drive stopped answering, or was unplugged, while the disc was read. Put it in again |
| *Not written: …* | the files couldn't be written: the music folder's drive is full, or it can't be written to, or a file is in use. Free some room, or choose another **Music folder** in [Settings](settings.md), and put the disc in again |
| *Not written: … didn't decode back to the disc's audio, so it wasn't kept.* | a file, decoded again, wasn't the disc's audio: this shouldn't happen, and points at the PC's memory or disk. Put the disc in again |
| *A copy was already there: this one is beside it.* | after how it was checked: files of this disc were already in the album's folder (from another program, say), so this copy went in a folder named `… (copy 2)` beside it |

When [removing a disc](kept.md#removing-a-disc): *Not removed:* and why. A song is in use, by a music player most likely:
close it and try again. *The disc was tagged or read again meanwhile* means what it says: close the window, and look
at the disc in the list again.

How a kept disc was checked is on the [Kept](kept.md) page. *Its drive's read offset isn't known yet* there means CTDB
couldn't say where the disc's audio starts, and the drive is still
[learning its read offset](how-a-disc-is-kept.md#the-drives-read-offset): the tracks may start a few hundredths
of a second early or late. A disc that wasn't checked as good is listed in
[Needs tags](needs-tags.md), with one of these:

| | |
|---|---|
| *2 tracks don't match CTDB: read it again.* | those tracks' checksums aren't CTDB's, even read again slowly and with CTDB's repair data tried. Clean the disc and put it in again, or try another drive |
| *12 sectors never read the same twice: read it again.* | the drive gave different audio for those sectors every time, until the time for reading again ran out. There may be a click there. Clean the disc and put it in again |

And for the tags, after how it was checked:

| | |
|---|---|
| *music-id doesn't know it yet: tagged from the disc.* | music-id had no release for it. It's asked again by itself, or choose the album yourself: see [Needs tags](needs-tags.md) |
| *Not tagged: …* | music-id couldn't be asked, for the reason given (below). The disc is tagged from itself, and music-id is asked again later |

## music-id

On the Settings page under **Test**, and after *Not tagged:*:

| | |
|---|---|
| *That isn't an address* | the address isn't `http://` or `https://`, a name or IP address and a port |
| *Nothing answered at …: is music-id running there?* | nothing at that address: music-id isn't running, the address or port is wrong, or a firewall is in the way |
| *… didn't answer within 10 seconds.* | the server is there but too slow to answer, or the connection is |
| *The server needs an API key: put its key in the settings.* | music-id has a key set: put it in **API key** |
| *The server didn't take the API key: check it in the settings.* | the key is wrong |
| *… doesn't look up discs: it's a music-id older than its disc lookups, or not music-id. Update it.* | music-id before 1.0.0.9. Update it; until then, discs wait in Needs tags |
| *music-id … is there, but has no data yet* | it's still building its MusicBrainz data, with what it's doing under it. Wait for it to finish |
| *music-id … answers, but can't look up discs* | **Test** with a music-id older than its disc lookups: update it |
| *… answered, but not as music-id does: is it a music-id server?*, *… answered, but not with JSON…*, *… answered … with 404…* | something else answers at that address |
| *The server answered 500 …* | music-id had a problem of its own: see its log |

## Which album is this?

| | |
|---|---|
| *Put your music-id server's address in Settings first: it's what's searched.* | there's no address in [Settings](settings.md) |
| *music-id found nothing for it. Try fewer words, or type the songs in Manual.* | no release by that name |
| *music-id found 3 releases, but none with a disc of 10 tracks, as this one has.* | other versions of the album: try another name, or type the songs in **Manual** |
| *music-id has no release …* | the MusicBrainz address or MBID isn't of a release music-id has (one added to MusicBrainz since music-id's data was built, say) |
| *Found it, but nobody has added a cover for it…* | the Cover Art Archive has none for the releases found. Try another name (another country's pressing often has one), or a picture of your own |
| *There's no list to paste…* | the clipboard has no text: copy the names of the songs first |
| *12 names pasted, for 11 songs: check that they line up.* | the list had more or fewer lines than the disc has tracks: a heading copied with it, say |
| *… isn't a picture CD Keeper can use.* | the file isn't a picture, or is damaged |
| *Not tagged: that cover couldn't be fetched…* | the Cover Art Archive didn't answer. Try again, or pick another |
| *Not tagged: The disc was tagged or read again meanwhile.* | something else changed the disc while the window was open. Try again |
| *Not tagged: … isn't there any more, so the disc can't be tagged again without being read again.* | a file of the disc was moved or deleted. Put the disc in to read it again |
| *Not tagged:*, with Windows' words | a file is in use (by a player, say) or can't be written. Close what has it open and try again |

## Quitting

*A disc is being read or written. Quitting stops it, and it isn't kept: it can be put in again later. Quit anyway?*
is asked by **Quit CD Keeper**, by closing the window when it doesn't keep working in the tray, and by **Update to …
and restart**. **No** goes on as before.

## About and updates

In the [About](about.md) window, under the version:

| | |
|---|---|
| *Couldn't ask GitHub for the latest version* | with one of these under it |
| *GitHub has had too many questions from this address for now. Try again in an hour.* | GitHub limits how often one address can ask. Wait, then **Check again** |
| *GitHub took too long to answer.* | no answer within 20 seconds: the connection is down or slow. **Check again** later |
| *GitHub's answer couldn't be read.* | GitHub answered with something other than a release |
| *GitHub's latest release is called "…", which isn't a version.* | the latest release's name isn't a version of four numbers |
| Another reason | Windows' or the network's own words: no connection, a name that can't be found, and so on |

When **Update to … and restart** doesn't work, it says *The update wasn't installed*, then one of these, and then
*You can download it from the release's page instead: What's new.*:

| | |
|---|---|
| *This program can't be replaced from here: … needs an administrator to change it.* | the program is in a folder only an administrator can change, `C:\Program Files` say. Download it with **What's new** and put it in place yourself, or keep `cd-keeper.exe` in a folder of your own |
| *The download of cd-keeper-….zip doesn't match the release's SHA256SUMS, so nothing was changed.* | the download was damaged on the way. Try again |
| *The release has no cd-keeper-….zip.*, *The release has no SHA256SUMS to check it against.* or *SHA256SUMS doesn't list cd-keeper-….zip.* | the release is missing a file the update needs. Download it by hand from **What's new** |
| *The download doesn't hold cd-keeper.exe.* | the zip isn't what the update expected. Download it by hand |

## Settings

A card at the top of the [Settings](settings.md) page, *… couldn't be read (…), so the defaults are used.*, says the
settings file is damaged or can't be opened. Changing any setting writes a new one.

← [The command line](command-line.md) · [Contents](README.md) · [Your data](your-data.md) →

<!-- strongthium-links -->

---

<p align="center"><sub>
<b>Strongthium open-source tools:</b> <b>CD Keeper</b> · <a href="https://github.com/strongthium/emudhra-security-patch">eMudhra Security Patch</a> · <a href="https://github.com/strongthium/folder-size">Folder Size</a> · <a href="https://github.com/strongthium/health-reminder">Health Reminder</a> · <a href="https://github.com/strongthium/host-dossier">Host Dossier</a> · <a href="https://github.com/strongthium/music-id">Music ID</a> · <a href="https://github.com/strongthium/outbound-watch">Outbound Watch</a> · <a href="https://github.com/strongthium/paste-file">Paste File</a> · <a href="https://github.com/strongthium/raw-convert">RAW Convert</a> · <a href="https://github.com/strongthium/video-dispatch">Video Dispatch</a> · <a href="https://github.com/strongthium/webdav-server">WebDAV Server</a> · <a href="https://github.com/strongthium/which-windows">Which Windows</a> · <a href="https://github.com/strongthium/word-link">Word Link</a><br>
<b>More from Strongthium:</b> <a href="https://strongthium.com/linux-server-firewall">Guard</a> · <a href="https://strongthium.com/self-hosted-mail-server">Mail</a> · <a href="https://strongthium.com/self-hosted-live-chat">Chat</a> · <a href="https://strongthium.com/windows-ssh-client">Remote</a> · <a href="https://strongthium.com/twilio-sms-desktop-app">SMS</a> · <a href="https://strongthium.com/time-tracking-invoicing-software">Work</a> · <a href="https://strongthium.com/windows-registry-editor">Registry</a> · <a href="https://strongthium.com/cfml-server">DotCF</a> · <a href="https://strongthium.com/self-hosted-music-server">Music</a> · <a href="https://strongthium.com/video-conferencing-dial-up-modem">Convey</a><br>
<a href="https://strongthium.com">Strongthium Labs</a> · Take back control of your internet.
</sub></p>
