<p align="center">
  <a href="https://strongthium.com" title="Strongthium Labs"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/banner-2200x440.png" alt="Strongthium Labs: Take back control of your internet."></a>
</p>

[CD Keeper](../README.md) › [Manual](README.md) › Discs

# Discs

The page CD Keeper opens on: every CD drive on the PC, the disc in each, and where that disc has got to. Each drive
backs up its own disc, at the same time as the others.

![The Discs page](discs.png)

## At the top

| | |
|---|---|
| The summary | how many drives there are and how many are used: *2 drives, each backing up its own disc.*, *2 drives, 1 of them used…*, or *No CD drive was found. Plug one in and start CD Keeper again.* |
| **Look again** | reads what's in each drive that's switched on again, and shows it |

## Each drive

| | |
|---|---|
| The letter and name | the drive's letter and its model, as the drive gives it. A virtual drive (Alcohol's or Daemon Tools', say) says *(virtual)* |
| **Use this drive** | switched off, CD Keeper leaves the drive alone: it isn't watched, read or ejected, and says *Not used*. Switched on, a disc in it is backed up. Real drives start switched on, virtual ones off (see [Settings](settings.md)). The same switch is on the Settings page, and each drive keeps its own, by its model and serial number |
| What's in it | the disc and how it's going: see below |
| *This drive's read offset isn't known yet* | it's learned from three discs that CTDB has, and how many have agreed so far is said: see [The drive's read offset](how-a-disc-is-kept.md#the-drives-read-offset). Gone once it's known |
| The cover | the album's, once music-id has said what the disc is; a plain disc until then |
| Its details | when and where the album came out, its label, catalog number and barcode |
| The tracks | see [The disc's tracks](#the-discs-tracks) |
| The bar | how much of the disc has been read, while it's read |
| **Back up this disc** | starts backing up the disc in the drive, when CD Keeper isn't at it already: with **Back up each disc as soon as it's in a drive** switched off in [Settings](settings.md), say, or after the line has finished with it |

What a drive says, from its first look at a disc to the disc kept:

| | |
|---|---|
| *No disc* | nothing in it. Under it: *Put a CD in: it's backed up, then ejected.*, or *Waiting for a disc.* when discs aren't started as they're put in |
| *Looking at the disc…* | reading its table of contents and CD-Text: a second or two |
| *First Album, by Ada Band* | a disc in the drive, not being backed up, with its tracks, its length, *CD-Text from the disc.* when it has some, and its MusicBrainz disc ID. *An audio CD* when it has no CD-Text |
| *Reading First Album, by Ada Band, at 14.6x* | being read, at that many times the speed a CD plays at. Under it, how far it has got and about how long is left: *62% read, about 1 minute left* |
| *Checking … against CTDB* | the read is done and being compared with CTDB's checksums |
| *Reading … again, to compare* | CTDB doesn't have the disc (or couldn't be asked), so every sector is read a second time and compared |
| *…: read, and ejected* | the disc is read and checked, and ejected: *Being written. Put the next disc in.* |
| *Kept: …* | written, tagged and kept, with how it was checked under it |
| *Already kept: …* | a disc kept before: it's ejected without being read again |
| *Not an audio CD* | a disc with no music on it: it's left in the drive |
| *Not kept: …* | something went wrong, said under it: see [Messages](messages.md) |
| *Couldn't read the disc* | the drive wouldn't give its table of contents, with the drive's reason |

The name shown is the disc's own CD-Text at first, and music-id's once it has answered, usually while the disc is still
being read.

## The disc's tracks

Every track of the disc in the drive, from its table of contents, beside what music-id says should be on it:

| | |
|---|---|
| **Track** | its number and name: music-id's, or the disc's own CD-Text until music-id has answered |
| **Starts** | where it starts on the disc |
| **Length** | how long it is on the disc |
| **Expected** | how long MusicBrainz says it is. A second or two apart is ordinary; more than five is in bold, and may mean it's another version of the album |
| The last column | *Being read*, *Read*, then *Matches CTDB (24)* or *Doesn't match CTDB* once it's checked |

## Backing up one disc after another

With **Back up each disc as soon as it's in a drive** on, as it is to begin with, nothing needs pressing:

1. Put a disc in. A disc already in a drive when CD Keeper starts, or when its drive is switched on, starts too.
2. When it's ejected (a few minutes for a full disc), take it out and put the next one in. The last one is written
   meanwhile, and a drive never waits for the writing.

With several drives, put a disc in each: each reads its own. What happens to each disc is in
[How a disc is kept](how-a-disc-is-kept.md).

[Contents](README.md) · [Queue](queue.md) →

<!-- strongthium-links -->

---

<p align="center"><sub>
<b>Strongthium open-source tools:</b> <b>CD Keeper</b> · <a href="https://github.com/strongthium/emudhra-security-patch">eMudhra Security Patch</a> · <a href="https://github.com/strongthium/folder-size">Folder Size</a> · <a href="https://github.com/strongthium/health-reminder">Health Reminder</a> · <a href="https://github.com/strongthium/host-dossier">Host Dossier</a> · <a href="https://github.com/strongthium/music-id">Music ID</a> · <a href="https://github.com/strongthium/outbound-watch">Outbound Watch</a> · <a href="https://github.com/strongthium/paste-file">Paste File</a> · <a href="https://github.com/strongthium/raw-convert">RAW Convert</a> · <a href="https://github.com/strongthium/video-dispatch">Video Dispatch</a> · <a href="https://github.com/strongthium/webdav-server">WebDAV Server</a> · <a href="https://github.com/strongthium/which-windows">Which Windows</a> · <a href="https://github.com/strongthium/word-link">Word Link</a><br>
<b>More from Strongthium:</b> <a href="https://strongthium.com/linux-server-firewall">Guard</a> · <a href="https://strongthium.com/self-hosted-mail-server">Mail</a> · <a href="https://strongthium.com/self-hosted-live-chat">Chat</a> · <a href="https://strongthium.com/windows-ssh-client">Remote</a> · <a href="https://strongthium.com/twilio-sms-desktop-app">SMS</a> · <a href="https://strongthium.com/time-tracking-invoicing-software">Work</a> · <a href="https://strongthium.com/windows-registry-editor">Registry</a> · <a href="https://strongthium.com/cfml-server">DotCF</a> · <a href="https://strongthium.com/self-hosted-music-server">Music</a> · <a href="https://strongthium.com/video-conferencing-dial-up-modem">Convey</a><br>
<a href="https://strongthium.com">Strongthium Labs</a> · Take back control of your internet.
</sub></p>
