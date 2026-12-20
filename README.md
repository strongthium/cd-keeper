<p align="center">
  <a href="https://strongthium.com" title="Strongthium Labs"><img src="https://raw.githubusercontent.com/strongthium/.github/main/profile/banner-2200x440.png" alt="Strongthium Labs: Take back control of your internet."></a>
</p>

# CD Keeper

A CD ripper for Windows that backs up audio CDs to FLAC, bit-perfect, tagged and with the album cover, one disc after
another. Put a disc in: CD Keeper reads it at the drive's full speed, checks the copy against the CUETools database (or
reads it securely when it can't), ejects it, and tags it in the background from your own
[music-id](https://github.com/strongthium/music-id) server, which knows the disc from the disc alone. Several drives
can each back up their own disc at the same time.

**It isn't finished.** Nothing reads a disc yet, and there's no release: this is the window, its settings and the
groundwork for reading. The README and the manual come with the first release.

## Building

The .NET 10 SDK or a later one, on Windows:

```
build.cmd
```

runs the tests and puts `cd-keeper.exe` in `public\`. It runs on the .NET 10 Desktop Runtime or a later one.
`build.cmd -Bump revision` builds the next version. A push to the `deploy` branch builds and releases it on GitHub.

## License

MIT: see [LICENSE](LICENSE).
