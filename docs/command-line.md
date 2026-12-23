<p align="center">
  <a href="https://strongthium.com" title="Strongthium Labs"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/banner-2200x440.png" alt="Strongthium Labs: Take back control of your internet."></a>
</p>

[CD Keeper](../README.md) › [Manual](README.md) › The command line

# The command line

CD Keeper is a window, but how it starts can be changed from the command line, or from a shortcut's **Target**:

```
cd-keeper [--minimized] [--data folder | --settings file] [--sample] [--theme light|dark]
          [--page discs|queue|kept|tags|settings] [--about] [--pick]
```

| | |
|---|---|
| `--minimized` | starts in the tray, without the window: for a shortcut in your Startup folder, say. Click the tray icon to open it |
| `--data folder` | keeps the settings (`settings.json`), the library of kept discs and the saved answers and covers in that folder instead of your own: to try CD Keeper, or another music folder, without touching them. It's made if it isn't there |
| `--settings file` | reads and writes that settings file instead of `%AppData%\cd-keeper\settings.json`; the library stays where it is |
| `--sample` | made-up drives, discs and albums, and a made-up music-id, as in the README's pictures. Nothing is read from a drive, nothing is written, the settings aren't read or saved, and no server is asked, GitHub included |
| `--theme light`, `--theme dark` | light or dark, rather than following Windows |
| `--page …` | opens on that page: `discs`, `queue`, `kept`, `tags` (Needs tags) or `settings` |
| `--about` | opens the About window as well |
| `--pick` | opens [Which album is this?](which-album-is-this.md) for the first disc in Needs tags |
| `--wait-for id` | how an update starts the new program: it waits for the program with that process ID to quit first |

Examples:

```
cd-keeper --minimized
cd-keeper --data D:\Try
cd-keeper --sample --theme dark --page kept
```

Only one CD Keeper runs for each data folder. Starting it again while it runs brings its window to the front, and the
new one quits; with `--minimized`, it quits without showing anything.

← [About and updates](about.md) · [Contents](README.md) · [Messages](messages.md) →

<!-- strongthium-links -->

---

<p align="center"><sub>
<b>Strongthium open-source tools:</b> <b>CD Keeper</b> · <a href="https://github.com/strongthium/emudhra-security-patch">eMudhra Security Patch</a> · <a href="https://github.com/strongthium/folder-size">Folder Size</a> · <a href="https://github.com/strongthium/health-reminder">Health Reminder</a> · <a href="https://github.com/strongthium/host-dossier">Host Dossier</a> · <a href="https://github.com/strongthium/music-id">Music ID</a> · <a href="https://github.com/strongthium/outbound-watch">Outbound Watch</a> · <a href="https://github.com/strongthium/paste-file">Paste File</a> · <a href="https://github.com/strongthium/raw-convert">RAW Convert</a> · <a href="https://github.com/strongthium/video-dispatch">Video Dispatch</a> · <a href="https://github.com/strongthium/webdav-server">WebDAV Server</a> · <a href="https://github.com/strongthium/which-windows">Which Windows</a> · <a href="https://github.com/strongthium/word-link">Word Link</a><br>
<b>More from Strongthium:</b> <a href="https://strongthium.com/linux-server-firewall">Guard</a> · <a href="https://strongthium.com/self-hosted-mail-server">Mail</a> · <a href="https://strongthium.com/self-hosted-live-chat">Chat</a> · <a href="https://strongthium.com/windows-ssh-client">Remote</a> · <a href="https://strongthium.com/twilio-sms-desktop-app">SMS</a> · <a href="https://strongthium.com/time-tracking-invoicing-software">Work</a> · <a href="https://strongthium.com/windows-registry-editor">Registry</a> · <a href="https://strongthium.com/cfml-server">DotCF</a> · <a href="https://strongthium.com/self-hosted-music-server">Music</a> · <a href="https://strongthium.com/video-conferencing-dial-up-modem">Convey</a><br>
<a href="https://strongthium.com">Strongthium Labs</a> · Take back control of your internet.
</sub></p>
