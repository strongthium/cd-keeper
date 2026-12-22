using System.Threading.Channels;
using Strongthium.CdKeeper.Checking;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Files;
using Strongthium.CdKeeper.Reading;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.Line;

/// <summary>Where a disc is on its way to being kept.</summary>
public enum Stage
{
    Looking,
    Reading,
    Checking,
    ReadingAgain,
    Waiting,
    Writing,
    Done,
    AlreadyKept,
    NotAudio,
    Failed,
}

/// <summary>One disc on its way: what it is, where it's got to, and how it's going. Changes are said by
/// <see cref="Keeper.Changed"/>, from any thread.</summary>
public sealed class DiscJob(ICdDrive drive)
{
    public ICdDrive Drive { get; } = drive;
    public DateTimeOffset Started { get; private init; } = DateTimeOffset.Now;
    public Stage Stage { get; internal set; } = Stage.Looking;
    /// <summary>Nothing more is to be done with it: kept, or not.</summary>
    public bool Finished => Stage is Stage.Done or Stage.AlreadyKept or Stage.NotAudio or Stage.Failed;
    /// <summary>How far the stage has got, from 0 to 1, when it can say.</summary>
    public double? Done { get; internal set; }
    /// <summary>How fast the drive is reading, as times a CD's playing speed.</summary>
    public double Speed { get; internal set; }
    public DiscInfo? Disc { get; internal set; }
    public string Title { get; internal set; } = "";
    public string Artist { get; internal set; } = "";
    /// <summary>What happened, in a line.</summary>
    public string Message { get; internal set; } = "";
    public DiscRecord? Record { get; internal set; }
    /// <summary>What music-id says is on the disc, while it's read: the album it's most likely to be, with its tracks and
    /// how long each should be.</summary>
    public AlbumTags? Expected { get; internal set; }
    /// <summary>What checking found, by track number: how many people's copies in CTDB the track matches, 0 when it
    /// matches none. Empty until the disc is checked, and when CTDB doesn't have it.</summary>
    public IReadOnlyDictionary<int, int> Checks { get; internal set; } = new Dictionary<int, int>();
    /// <summary>The table of contents of the disc looked at, audio or not.</summary>
    internal DiscLayout? Looked { get; set; }

    /// <summary>A disc on its way as given, for the sample's pictures: nothing is read.</summary>
    public static DiscJob Shown(ICdDrive drive, DateTimeOffset started, Stage stage, string title, string artist, string message, double? done = null,
        double speed = 0, DiscInfo? disc = null, DiscRecord? record = null, AlbumTags? expected = null,
        IReadOnlyDictionary<int, int>? checks = null) =>
        new(drive) { Started = started, Stage = stage, Title = title, Artist = artist, Message = message, Done = done, Speed = speed, Disc = disc, Record = record, Expected = expected, Checks = checks ?? new Dictionary<int, int>() };

    /// <summary>How long the read has left, from how far it's got and how fast it goes; null when it can't say.</summary>
    public TimeSpan? Left => Stage is Stage.Reading or Stage.ReadingAgain && Done is > 0 and < 1 && Speed > 0 && Disc is { } disc
        ? TimeSpan.FromSeconds((1 - Done.Value) * (disc.Layout.AudioEnd - disc.Layout.Tracks[0].Start) / Cd.SectorsPerSecond / Speed)
        : null;

    /// <summary>How far the read has got, in a few words: "62% read, about 1 minute left".</summary>
    public string HowFar
    {
        get
        {
            var part = Done is { } done ? $"{done:P0}" : "";
            var left = Left is { } time ? time.TotalSeconds < 50 ? "less than a minute left" : $"about {Math.Max(1, (int)Math.Round(time.TotalMinutes))} minute{(Math.Round(time.TotalMinutes) > 1 ? "s" : "")} left" : "";
            return string.Join(", ", new[] { part.Length > 0 ? (Message is "Reading" or "" ? $"{part} read" : $"{Message}: {part}") : Message, left }.Where(p => p.Length > 0));
        }
    }
}

/// <summary>
/// CD Keeper's line: every drive switched on watched for discs; each disc put in read at the drive's fastest, checked
/// against CTDB (or read twice when it can't be), and ejected, while music-id is asked what it is; then, in one queue
/// for every drive, tagged, its cover fetched, and written as an album, each file checked before it's kept. A drive is
/// free for its next disc as soon as its last is ejected, while that one is still being written.
/// </summary>
public sealed class Keeper : IDisposable
{
    private readonly SettingsStore store;
    private readonly Library library;
    private readonly HttpClient http;
    private readonly CtdbClient ctdb;
    private readonly CoverClient covers;
    private readonly List<ICdDrive> drives;
    private readonly Dictionary<ICdDrive, EventHandler> watching = [];
    private readonly HashSet<ICdDrive> busy = [];
    // Drives whose disc changed while the line was at them: looked at again once it's done, so a disc put in at that
    // moment isn't missed.
    private readonly HashSet<ICdDrive> changed = [];
    private readonly Lock gate = new();
    private readonly List<DiscJob> jobs = [];
    private readonly Channel<Pending> queue = Channel.CreateUnbounded<Pending>();
    private readonly CancellationTokenSource stopping = new();
    private readonly Task writer;
    private readonly List<Task> running = [];
    private Timer? recheck;
    // One album written or tagged again at a time: a disc written while another of its album is tagged again would
    // otherwise race it for the folder.
    private readonly SemaphoreSlim filing = new(1, 1);

    private sealed record Pending(DiscJob Job, DiscRip Rip, Verification? Verification, Task<List<DiscMatch>> Identify, Settings Settings);

    public Keeper(SettingsStore store, Library library, HttpClient http, string cacheFolder, IEnumerable<ICdDrive> drives)
    {
        this.store = store;
        this.library = library;
        this.http = http;
        ctdb = new CtdbClient(http, cacheFolder);
        covers = new CoverClient(http, cacheFolder);
        this.drives = [.. drives];
        writer = Task.Run(WriteAllAsync);
    }

    /// <summary>A disc's job changed; raised on any thread.</summary>
    public event Action<DiscJob>? Changed;

    public IReadOnlyList<ICdDrive> Drives => drives;

    /// <summary>The discs on their way and those done since the program started, newest first.</summary>
    public List<DiscJob> Jobs
    {
        get { lock (gate) return [.. jobs.AsEnumerable().Reverse()]; }
    }

    /// <summary>Watches every drive switched on, and every few hours (and now) tags again the discs music-id didn't know.</summary>
    public void Start()
    {
        foreach (var drive in drives) Watch(drive);
        recheck = new Timer(_ => _ = AgainAsync(), null, TimeSpan.FromSeconds(30), TimeSpan.FromHours(6));
    }

    /// <summary>
    /// Watches a drive, or stops, as its switch says: a drive switched off is left alone. With "start as soon as a disc
    /// is put in", a disc already in it (when CD Keeper starts, or the drive is switched on) is started too; an empty
    /// drive is only looked at, and nothing is said of it.
    /// </summary>
    public void Watch(ICdDrive drive)
    {
        lock (gate)
        {
            if (watching.Remove(drive, out var old)) drive.MediaChanged -= old;
            if (!store.Settings.Uses(drive)) return;
            EventHandler handler = (_, _) =>
            {
                if (!store.Settings.StartOnInsert) return;
                lock (gate)
                    if (!Begin(drive)) changed.Add(drive);
            };
            watching[drive] = handler;
            drive.MediaChanged += handler;
        }
        if (store.Settings.StartOnInsert) Begin(drive);
    }

    /// <summary>Starts backing up the disc in a drive, unless it's already at it. Returns false when it is.</summary>
    public bool Begin(ICdDrive drive) => Begin(drive, done: null);

    /// <param name="done">The disc the line has just finished with in that drive: left alone if it's still the one in it.</param>
    private bool Begin(ICdDrive drive, DiscLayout? done)
    {
        lock (gate)
        {
            if (stopping.IsCancellationRequested || !busy.Add(drive)) return false;
            changed.Remove(drive);
            var job = new DiscJob(drive);
            jobs.Add(job);
            var task = Task.Run(() => ReadAsync(job, done));
            running.Add(task);
            _ = task.ContinueWith(_ =>
            {
                lock (gate)
                {
                    busy.Remove(drive);
                    running.Remove(task);
                    // In the same breath, so the line never looks idle with a disc waiting to be looked at. A read that
                    // failed (the disc taken out halfway, say) is begun again even with the same disc.
                    if (changed.Remove(drive) && store.Settings.StartOnInsert && store.Settings.Uses(drive))
                        Begin(drive, job.Stage == Stage.Failed ? null : job.Looked);
                }
            }, TaskScheduler.Default);
        }
        return true;
    }

    /// <summary>Waits until no disc is being read or written: for the tests, and a tidy close.</summary>
    public async Task IdleAsync()
    {
        while (true)
        {
            Task[] now;
            lock (gate) now = [.. running];
            if (now.Length == 0 && Volatile.Read(ref toWrite) == 0) return;
            if (now.Length > 0) await Task.WhenAll(now);
            else await Task.Delay(20);
        }
    }

    // Discs read and not yet written: counted from before they go in the queue until they're written, so there's no
    // moment between the two when the line looks idle.
    private int toWrite;

    private void Say(DiscJob job, Stage? stage = null, string? message = null, double? done = -1)
    {
        if (stage is { } s) job.Stage = s;
        if (message is not null) job.Message = message;
        if (done != -1) job.Done = done;
        Changed?.Invoke(job);
    }

    // ---- At each drive ----

    private async Task ReadAsync(DiscJob job, DiscLayout? done)
    {
        var drive = job.Drive;
        var cancel = stopping.Token;
        try
        {
            var settings = store.Settings;
            DiscInfo? disc;
            while ((disc = await Task.Run(() => DiscReading.Read(drive), cancel)) is null)
            {
                // No disc, or one of data only: nothing to do, and nothing to say of an empty drive.
                job.Looked = drive.ReadLayout();
                if (job.Looked is null || Same(job.Looked, done))
                {
                    Remove(job);
                    return;
                }
                if (!job.Looked.AudioTracks.Any())
                {
                    Say(job, Stage.NotAudio, "Not an audio CD.");
                    return;
                }
                // An audio disc after all, put in between the two looks: it's looked at again.
            }
            job.Looked = disc.Layout;
            if (Same(disc.Layout, done))
            {
                Remove(job);
                return;
            }
            job.Disc = disc;
            job.Title = disc.CdText?.Album ?? "";
            job.Artist = disc.CdText?.AlbumArtist ?? "";
            // A disc kept already (tagged or waiting for tags) is only ejected. One whose files have gone since is read and
            // kept again, and so is one to be read again: that read takes the place of the last.
            if (library.Find(disc.DiscId) is { Standing: DiscStanding.Kept or DiscStanding.NeedsTags } kept && kept.Files.All(File.Exists))
            {
                job.Title = kept.Title;
                job.Artist = kept.Artist;
                Say(job, Stage.AlreadyKept, $"Already kept, in {kept.Folder}.", null);
                Eject(drive, settings);
                return;
            }

            // What it is, and what CTDB has of it, are asked while it's read.
            var identify = IdentifyAsync(disc, settings, cancel);
            if (settings.CheckCtdb) _ = ctdb.LookupAsync(disc.Layout, cancel);
            _ = identify.ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully && Pick(t.Result, disc, settings) is { } best)
                {
                    job.Expected = best.Album;
                    job.Title = best.Album.Title;
                    job.Artist = best.Album.Artist;
                    Say(job);
                }
            }, TaskScheduler.Default);

            var offset = store.Offset(drive);
            var options = new ReadOptions
            {
                ReadOffset = offset.Use,
                CheckFirst = true,
                RereadLimit = settings.RereadLimit,
                RereadTime = TimeSpan.FromMinutes(settings.DiscTimeLimitMinutes),
            };
            var work = Path.Combine(settings.MusicFolder, ".cd-keeper", $"{drive.Letter.TrimEnd(':')}-{disc.DiscId[..8].Replace('.', '_')}.audio");
            Say(job, Stage.Reading, "", 0);
            var progress = new Reporter(p =>
            {
                job.Done = p.Total == 0 ? null : (double)p.Done / p.Total;
                if (p.Speed > 0) job.Speed = p.Speed;
                job.Message = p.Stage;
                Changed?.Invoke(job);
            });
            var rip = await Task.Run(() => DiscRipper.Read(drive, disc, options, work, progress, cancel), cancel);
            try
            {
                Verification? verification = null;
                if (settings.CheckCtdb)
                {
                    Say(job, Stage.Checking, "Checking against CTDB", null);
                    verification = await DiscVerifier.VerifyAsync(drive, rip, ctdb, options, progress, cancel, learn: !offset.Known);
                    store.LearnOffset(drive, disc.DiscId, verification.Offsets);
                    if (verification is { NeedsSecureRead: false, Check: { } check }) job.Checks = check.Tracks.ToDictionary(t => t.Number, t => t.Confidence);
                }
                rip.DriveOffset = store.Offset(drive);
                if (verification is null || verification.NeedsSecureRead)
                {
                    // Nothing to check it against: every sector is read a second time and compared instead.
                    Say(job, Stage.ReadingAgain, verification?.Lookup.Problem ?? (verification?.AnotherPressing == true ? "CTDB has other versions of this disc: reading it again to compare" : "CTDB doesn't have this disc: reading it again to compare"), 0);
                    await Task.Run(() => DiscRipper.MakeSecure(drive, rip, options, progress, cancel), cancel);
                }
                Eject(drive, settings);
                Say(job, Stage.Waiting, "Read: waiting to be written", null);
                Interlocked.Increment(ref toWrite);
                if (!queue.Writer.TryWrite(new Pending(job, rip, verification, identify, settings)))
                {
                    Interlocked.Decrement(ref toWrite);
                    throw new OperationCanceledException(cancel);
                }
                rip = null;
            }
            finally
            {
                rip?.Dispose();
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            Say(job, Stage.Failed, "Stopped.", null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or MusicIdException)
        {
            Say(job, Stage.Failed, exception.Message, null);
        }
    }

    private static bool Same(DiscLayout layout, DiscLayout? other) =>
        other is not null && layout.LeadOut == other.LeadOut && layout.Tracks.SequenceEqual(other.Tracks);

    private static void Eject(ICdDrive drive, Settings settings)
    {
        if (!settings.EjectWhenDone) return;
        try
        {
            drive.Eject();
        }
        catch (IOException)
        {
            // A drive that won't eject (a laptop's, say) keeps the disc: it's done all the same.
        }
    }

    private void Remove(DiscJob job)
    {
        lock (gate) jobs.Remove(job);
        Changed?.Invoke(job);
    }

    /// <summary>The release a disc most likely is, the other discs kept taken into account.</summary>
    private DiscMatch? Pick(IReadOnlyList<DiscMatch> matches, DiscInfo disc, Settings settings) =>
        ReleasePicker.Pick(matches, disc, disc.Catalog, disc.Isrcs, settings.PreferredCountries, a => library.Completes(a, disc.DiscId));

    private async Task<List<DiscMatch>> IdentifyAsync(DiscInfo disc, Settings settings, CancellationToken cancel)
    {
        if (settings.MusicIdUri is not { } address) return [];
        var client = new MusicIdClient(http, address, settings.MusicIdKey);
        return await client.DiscAsync(disc.MusicBrainzToc, disc.DiscId, cancel);
    }

    // ---- The queue every drive shares ----

    private async Task WriteAllAsync()
    {
        await foreach (var pending in queue.Reader.ReadAllAsync())
        {
            try
            {
                await WriteAsync(pending);
            }
            finally
            {
                pending.Rip.Dispose();
                TidyWorkFolder(pending.Settings);
                Interlocked.Decrement(ref toWrite);
            }
        }
    }

    /// <summary>The work folder goes too, once nothing is in it.</summary>
    private static void TidyWorkFolder(Settings settings)
    {
        try
        {
            var work = Path.Combine(settings.MusicFolder, ".cd-keeper");
            if (Directory.Exists(work) && !Directory.EnumerateFileSystemEntries(work).Any()) Directory.Delete(work);
        }
        catch (IOException)
        {
            // Another drive's disc is in it now.
        }
    }

    private async Task WriteAsync(Pending pending)
    {
        var (job, rip, verification, identify, settings) = pending;
        var cancel = stopping.Token;
        try
        {
            Say(job, Stage.Writing, "Tagging", null);
            List<DiscMatch> matches;
            var asked = "";
            try
            {
                matches = await identify;
            }
            catch (Exception exception) when (exception is MusicIdException or HttpRequestException)
            {
                matches = [];
                asked = exception.Message;
            }
            var codes = new DiscInfo(rip.Disc.Layout, rip.Disc.CdText, rip.Codes.Catalog ?? rip.Disc.Catalog,
                rip.Codes.Isrcs.Count > 0 ? rip.Codes.Isrcs : rip.Disc.Isrcs);
            var pick = Pick(matches, codes, settings);
            var earlier = library.Find(rip.Disc.DiscId);
            // Read again: what the owner said it is stays, and the cover they gave it.
            var own = earlier is { ByHand: true } ? await SaidAsync(earlier, matches, codes, settings, cancel) : null;
            var album = own ?? pick?.Album ?? ReleaseTags.Unknown(codes);
            job.Expected = album;
            job.Title = album.Title;
            job.Artist = album.Artist;
            var cover = (own is not null && earlier!.Files.Count > 0 && earlier.Files.All(File.Exists) ? await Task.Run(() => Retagger.Art(earlier.Files), cancel) : null)
                ?? await covers.GetAsync(album, settings.CoverSize, cancel, settings.AllArt);
            Say(job, Stage.Writing, "Writing the files", null);
            WrittenAlbum written;
            await filing.WaitAsync(cancel);
            try
            {
                // Tagged again, moved or removed while its cover was fetched, say.
                earlier = library.Find(rip.Disc.DiscId);
                var (earlierCue, earlierLog) = earlier is { Files.Count: > 0 } && Directory.Exists(Path.GetDirectoryName(earlier.Files[0]))
                    ? Retagger.OwnSheets(Path.GetDirectoryName(earlier.Files[0])!, Path.GetFileName(earlier.Files[0])) : (null, null);
                written = await Task.Run(() => AlbumWriter.Write(new RipAudio(rip), job.Drive, rip, album, cover, settings, verification, cancel, earlier?.Files), cancel);
                if (earlier is not null) RemoveEarlier(earlier, earlierCue, earlierLog, written, settings);
            }
            finally
            {
                filing.Release();
            }

            var unverified = rip.Unverified.Count;
            var accurate = unverified == 0 && (verification?.Accurate == true || (rip.ReadTwice && verification?.NeedsSecureRead != false));
            var standing = !accurate ? DiscStanding.ReadAgain : album.Identified ? DiscStanding.Kept : DiscStanding.NeedsTags;
            var result = Result(rip, verification, unverified, album, asked);
            var record = new DiscRecord
            {
                DiscId = rip.Disc.DiscId,
                When = DateTimeOffset.Now,
                Standing = standing,
                Title = album.Title,
                Artist = album.Artist,
                ReleaseMbid = album.ReleaseMbid,
                DiscNumber = album.DiscNumber,
                DiscTotal = album.DiscTotal,
                Folder = written.Folder,
                Files = [.. written.Files],
                Tracks = DiscRecord.TracksOf(rip.Disc.Layout),
                LeadOut = rip.Disc.Layout.LeadOut,
                Catalog = codes.Catalog,
                Isrcs = new Dictionary<int, string>(codes.Isrcs),
                Indexes = rip.Codes.Indexes.ToDictionary(p => $"{p.Key.Track}.{p.Key.Index}", p => p.Value),
                Result = result,
                Accurate = accurate,
                ByHand = own is not null,
                Published = album.Identified ? album.Published : "",
                Choices = matches.Where(m => m.By == "discid").Select(m => (m.Album.ReleaseMbid, m.Album.DiscNumber)).Distinct().Count(),
            };
            if (earlier is not null) library.Replace(earlier, record);
            else library.Put(record);
            job.Record = record;
            Say(job, Stage.Done, result + (written.SetAside ? " A copy was already there: this one is beside it." : ""), 1);
            await GatherAsync(record, cancel);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            Say(job, Stage.Failed, "Stopped before it was written.", null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Say(job, Stage.Failed, $"Not written: {exception.Message}", null);
        }
    }

    /// <summary>The album the owner said a disc is, when it was kept before: the release they picked, or what they typed.
    /// Null when neither can be had any more.</summary>
    private async Task<AlbumTags?> SaidAsync(DiscRecord earlier, List<DiscMatch> matches, DiscInfo disc, Settings settings, CancellationToken cancel)
    {
        var filed = earlier.Files.Count > 0 && earlier.Files.All(File.Exists) ? Retagger.Tagged(earlier.Files, disc) : null;
        if (earlier.ReleaseMbid is { } mbid)
        {
            if (matches.FirstOrDefault(m => m.Album.ReleaseMbid == mbid && m.Album.DiscNumber == earlier.DiscNumber) is { } match) return filed is null ? match.Album : ReleaseTags.Edited(match.Album, filed);
            try
            {
                if (settings.MusicIdUri is { } address && await new MusicIdClient(http, address, settings.MusicIdKey).ReleaseAsync(mbid, cancel) is { } release
                    && release.Tags(earlier.DiscNumber, disc.DiscId) is { } album) return filed is null ? album : ReleaseTags.Edited(album, filed);
            }
            catch (MusicIdException)
            {
                // The files say it too.
            }
        }
        return filed is null ? null : filed with { ReleaseMbid = earlier.ReleaseMbid };
    }

    /// <summary>What's left of a disc's earlier read once this one is written: its files, cue sheet and log where this
    /// read didn't write over them, and its folder once nothing of an album is left in it.</summary>
    private static void RemoveEarlier(DiscRecord earlier, string? cue, string? log, WrittenAlbum written, Settings settings)
    {
        var kept = new HashSet<string>([.. written.Files.Select(Path.GetFullPath), written.Log, .. written.CueSheet is { } c ? [c] : Array.Empty<string>()],
            StringComparer.OrdinalIgnoreCase);
        foreach (var file in earlier.Files.Concat([cue, log]).OfType<string>())
            if (!kept.Contains(Path.GetFullPath(file)) && File.Exists(file)) File.Delete(file);
        if (earlier.Folder.Length == 0 || Retagger.SameFolder(earlier.Folder, written.Folder) || !Directory.Exists(earlier.Folder)) return;
        if (Directory.EnumerateFiles(earlier.Folder, "*.flac").Any()) return;
        foreach (var cover in Directory.GetFiles(earlier.Folder, "cover.*")) File.Delete(cover);
        Retagger.DeleteEmptyParents(earlier.Folder, settings.MusicFolder);
    }

    private static string Result(DiscRip rip, Verification? verification, int unverified, AlbumTags album, string asked)
    {
        var mended = verification?.Repaired.Count ?? 0;
        var how = unverified > 0
            ? $"{unverified} sectors never read the same twice: read it again."
            : verification?.Check is { Accurate: true } check
                ? $"Every track matches CTDB ({check.Tracks.Min(t => t.Confidence)})." + (mended > 0 ? $" {mended} of them repaired." : "")
                : verification is { Check: { } some, AnotherPressing: false }
                    ? $"{some.Tracks.Count(t => !t.Accurate)} {(some.Tracks.Count(t => !t.Accurate) == 1 ? "track doesn't" : "tracks don't")} match CTDB: read it again."
                    : rip.ReadTwice ? "Read twice, the same." : "Read once.";
        // Nothing to line it up with: every sample is there, but the tracks may start a few hundredths of a second out.
        if (verification?.Check is null && rip.DriveOffset is { Known: false }) how += " Its drive's read offset isn't known yet.";
        var tags = album.Identified ? "" : asked.Length > 0 ? $" Not tagged: {asked}" : " music-id doesn't know it yet: tagged from the disc.";
        return how + tags;
    }

    // ---- Tagging later ----

    private async Task AgainAsync()
    {
        try
        {
            await ArrangeAsync();
            await CheckKeptAsync();
            await RecheckAsync();
        }
        catch (OperationCanceledException)
        {
            // CD Keeper is closing.
        }
    }

    /// <summary>
    /// Puts the discs of a set that an earlier CD Keeper kept together in the album's folder each in its own there ("Disk 1").
    /// Only those are moved: a folder the owner has renamed or put elsewhere is left as it is. Returns how many were moved.
    /// </summary>
    public async Task<int> ArrangeAsync()
    {
        var settings = store.Settings;
        var cancel = stopping.Token;
        var moved = 0;
        foreach (var record in library.All.Where(r => r.DiscTotal > 1))
        {
            if (AlbumNames.DiscFolder(settings, record.DiscNumber, record.DiscTotal) is not { } own || record.Files.Count == 0
                || string.Equals(Path.GetFileName(record.Folder), own, StringComparison.OrdinalIgnoreCase)) continue;
            await filing.WaitAsync(cancel);
            try
            {
                if (!library.All.Contains(record) || record.Files.Any(f => !File.Exists(f))) continue;
                if (!Retagger.SameFolder(record.Folder, AlbumNames.AlbumFolder(settings, Retagger.Tagged(record.Files, record.Disc)))) continue;
                var written = await Task.Run(() => Retagger.Move(record.Files, record.Disc, settings, record.IndexPoints), cancel);
                var updated = record.Copy();
                updated.Folder = written.Folder;
                updated.Files = [.. written.Files];
                library.Replace(record, updated);
                moved++;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // A file is in use: next time.
            }
            finally
            {
                filing.Release();
            }
        }
        return moved;
    }

    /// <summary>
    /// Forgets a kept disc, so it's read again when it's put in again; and with <paramref name="bin"/>, has that put away
    /// what's the disc's own: its songs, cue sheet and log, and the cover when nothing else is in the folder. Files left
    /// there all the same are an <see cref="IOException"/>, and the disc stays in the list.
    /// </summary>
    public async Task RemoveAsync(DiscRecord record, Action<IReadOnlyList<string>>? bin, CancellationToken cancel = default)
    {
        await filing.WaitAsync(cancel);
        try
        {
            if (!library.All.Contains(record)) throw new IOException("The disc was tagged or read again meanwhile.");
            if (bin is not null && Retagger.Own(record.Files, library.All.Where(r => r != record).SelectMany(r => r.Files)) is { Count: > 0 } own)
            {
                bin(own);
                if (own.FirstOrDefault(File.Exists) is { } left) throw new IOException($"{Path.GetFileName(left)} is still there: it's in use, or can't be removed.");
                Retagger.DeleteEmptyParents(Path.GetDirectoryName(own[0])!, store.Settings.MusicFolder);
            }
            library.Remove(record);
        }
        finally
        {
            filing.Release();
        }
        List<DiscJob> gone;
        lock (gate) gone = [.. jobs.Where(j => j.Stage is Stage.Done or Stage.AlreadyKept && j.Disc?.DiscId == record.DiscId)];
        foreach (var job in gone) Remove(job);
    }

    /// <summary>Asks music-id again about every kept disc it didn't know, and tags those it knows now. Returns how many.</summary>
    public async Task<int> RecheckAsync()
    {
        var settings = store.Settings;
        if (settings.MusicIdUri is not { } address) return 0;
        var client = new MusicIdClient(http, address, settings.MusicIdKey);
        var tagged = 0;
        foreach (var record in library.All.Where(r => !r.ByHand && (r.Standing == DiscStanding.NeedsTags || (r.Standing == DiscStanding.ReadAgain && r.ReleaseMbid is null))))
        {
            try
            {
                var disc = record.Disc;
                var matches = await client.DiscAsync(disc.MusicBrainzToc, record.DiscId, stopping.Token);
                if (Pick(matches, disc, settings) is not { } pick) continue;
                if (record.Files.Any(f => !File.Exists(f))) continue;
                var cover = await covers.GetAsync(pick.Album, settings.CoverSize, stopping.Token, settings.AllArt);
                await ApplyAsync(record, pick.Album, cover, "Tagged later, from music-id.", byHand: false, stopping.Token);
                tagged++;
            }
            catch (Exception exception) when (exception is MusicIdException or IOException or HttpRequestException or InvalidDataException)
            {
                // music-id isn't there, or a file is in use: next time.
            }
        }
        foreach (var record in library.All.Where(r => r.DiscTotal > 1).DistinctBy(r => r.ReleaseMbid))
        {
            tagged += await GatherAsync(record, stopping.Token);
        }
        return tagged;
    }

    /// <summary>How close together discs have to have been kept to be taken for one set's.</summary>
    private static readonly TimeSpan SameSitting = TimeSpan.FromDays(1);

    /// <summary>
    /// Tags again the discs kept with this one that are its set's, but were tagged as the same disc sold on its own: the
    /// first of a set can look like either until another disc of it is put in. A disc whose own barcode says which it is
    /// stays, and so does one picked by hand. Returns how many were tagged again.
    /// </summary>
    private async Task<int> GatherSetAsync(DiscRecord one, CancellationToken cancel)
    {
        var settings = store.Settings;
        if (one.DiscTotal < 2 || one.ReleaseMbid is not { } mbid || settings.MusicIdUri is not { } address) return 0;
        if (library.DiscsOf(mbid).Count >= one.DiscTotal) return 0;
        var client = new MusicIdClient(http, address, settings.MusicIdKey);
        var tagged = 0;
        foreach (var record in library.All.Where(r => !r.ByHand && r.ReleaseMbid is not null && r.ReleaseMbid != mbid && (r.When - one.When).Duration() < SameSitting))
        {
            var matches = await client.DiscAsync(record.Disc.MusicBrainzToc, record.DiscId, cancel);
            if (Pick(matches, record.Disc, settings) is not { By: "discid" } pick || pick.Album.ReleaseMbid != mbid || record.Files.Any(f => !File.Exists(f))) continue;
            var cover = await covers.GetAsync(pick.Album, settings.CoverSize, cancel, settings.AllArt);
            await ApplyAsync(record, pick.Album, cover, $"Tagged again, as disc {pick.Album.DiscNumber} of the set it was kept with.", byHand: false, cancel);
            tagged++;
        }
        return tagged;
    }

    /// <summary>
    /// Checks the files of the discs to be read again against CTDB, without their discs: CTDB may have come to have more
    /// people's reads of them, or an earlier CD Keeper not have looked at every pressing. Those that match are kept like
    /// any other. One that didn't match is checked again after a week, or <paramref name="now"/>. Returns how many
    /// matched.
    /// </summary>
    public async Task<int> CheckKeptAsync(bool now = false)
    {
        var settings = store.Settings;
        var cancel = stopping.Token;
        var right = 0;
        if (!settings.CheckCtdb) return 0;
        foreach (var record in library.All.Where(r => r.Standing == DiscStanding.ReadAgain && (now || !(r.CheckedAgain > DateTimeOffset.Now.AddDays(-7)))))
        {
            try
            {
                if (record.Files.Any(f => !File.Exists(f))) continue;
                var layout = record.Layout;
                var lookup = await ctdb.LookupAsync(layout, cancel);
                if (lookup.Answer == CtdbAnswer.Unavailable) continue;
                var check = lookup.Answer != CtdbAnswer.Found ? null : await Task.Run(() =>
                {
                    using var audio = new FiledAudio(layout, record.Files, Path.Combine(settings.MusicFolder, ".cd-keeper", $"check-{record.DiscId[..8].Replace('.', '_')}.audio"));
                    return CtdbCheck.Compare(audio, lookup.Entries, cancel);
                }, cancel);
                var updated = record.Copy();
                updated.CheckedAgain = DateTimeOffset.Now;
                if (check is { Accurate: true })
                {
                    await filing.WaitAsync(cancel);
                    try
                    {
                        await Task.Run(() => Retagger.SetChecked(record.Files, [.. check.Tracks.Select(t => t.Confidence)], check.DiscConfidence,
                            $"Checked again from the files, {updated.CheckedAgain:yyyy-MM-dd HH:mm zzz}: every track matches CTDB ({check.Tracks.Min(t => t.Confidence)} people's copies)."), cancel);
                    }
                    finally
                    {
                        filing.Release();
                    }
                    updated.Accurate = true;
                    updated.Standing = record.ReleaseMbid is not null || record.ByHand ? DiscStanding.Kept : DiscStanding.NeedsTags;
                    updated.Result = $"Every track matches CTDB ({check.Tracks.Min(t => t.Confidence)})." + record.Result[HowRead(record.Result).Length..];
                    right++;
                }
                // Tagged again, or read again, meanwhile: that record stands.
                if (library.All.Contains(record)) library.Replace(record, updated);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // A file is in use, or damaged: next time.
            }
        }
        TidyWorkFolder(settings);
        return right;
    }

    /// <summary>
    /// Tags a kept disc as an album picked or typed by hand, without the disc: its files are tagged again and moved to
    /// the album's folder, with the album's cover when it has one. music-id isn't asked about it again. Returns the
    /// disc's new record; a file that has gone, or is in use, is an <see cref="IOException"/>.
    /// </summary>
    /// <param name="picked">A cover of the owner's own, in the place of the album's.</param>
    /// <param name="noCover">The cover the files have isn't this album's: they go without one.</param>
    public async Task<DiscRecord> RetagAsync(DiscRecord record, AlbumTags album, CancellationToken cancel = default, Cover? picked = null, bool noCover = false)
    {
        if (record.Files.FirstOrDefault(f => !File.Exists(f)) is { } missing)
            throw new FileNotFoundException($"{missing} isn't there any more, so the disc can't be tagged again without being read again.", missing);
        if (picked is not null && album.ReleaseMbid is { } mbid && store.Settings.AllArt)
            picked = picked with { Others = await covers.OthersAsync(mbid, store.Settings.CoverSize, cancel) };
        var cover = picked ?? (noCover ? null : await covers.GetAsync(album, store.Settings.CoverSize, cancel, store.Settings.AllArt));
        var tagged = await ApplyAsync(record, album, cover, "Tagged by hand.", byHand: true, cancel, noCover);
        await GatherAsync(tagged, cancel);
        return tagged;
    }

    /// <summary>Tags the rest of a set that was kept with a disc just said to be one of it; what can't be done now is done
    /// with the next check.</summary>
    private async Task<int> GatherAsync(DiscRecord record, CancellationToken cancel)
    {
        try
        {
            return await GatherSetAsync(record, cancel);
        }
        catch (Exception exception) when (exception is MusicIdException or IOException or HttpRequestException or UnauthorizedAccessException or InvalidDataException)
        {
            return 0;
        }
    }

    /// <summary>How many discs were tagged before CD Keeper kept everything that's published of a release.</summary>
    public int Incomplete => library.All.Count(IsIncomplete);

    private static bool IsIncomplete(DiscRecord record) => record is { ReleaseMbid: not null, Published.Length: 0 };

    /// <summary>
    /// Gives the discs tagged by an earlier CD Keeper what it didn't: everything published of their release, and all of
    /// its art, without the discs. They stay the album they are. Returns how many were done.
    /// </summary>
    public async Task<int> CompleteAsync(IProgress<string>? progress = null)
    {
        var cancel = stopping.Token;
        var settings = store.Settings;
        if (settings.MusicIdUri is not { } address) return 0;
        var client = new MusicIdClient(http, address, settings.MusicIdKey);
        var done = 0;
        foreach (var record in library.All.Where(IsIncomplete))
        {
            progress?.Report(record.Title);
            try
            {
                if (record.Files.Any(f => !File.Exists(f)) || await client.ReleaseAsync(record.ReleaseMbid!, cancel) is not { } release
                    || release.Tags(record.DiscNumber, record.DiscId) is not { } album) continue;
                var cover = await covers.GetAsync(album, settings.CoverSize, cancel, settings.AllArt);
                if (album.CoverUrl is not null && cover is null) continue;
                await ApplyAsync(record, album, cover, record.Result[HowRead(record.Result).Length..].Trim(), record.ByHand, cancel);
                done++;
            }
            catch (Exception exception) when (exception is MusicIdException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // music-id isn't there, or a file is in use: it's still listed as not done.
            }
        }
        return done;
    }

    /// <summary>A release's front cover, for an album typed by hand; null when it can't be had.</summary>
    public Task<Cover?> CoverAsync(AlbumTags release, CancellationToken cancel = default) => covers.GetAsync(release, store.Settings.CoverSize, cancel);

    /// <summary>The album a disc was tagged as is the right one: said by the owner, so nothing changes it by itself.</summary>
    public DiscRecord Confirm(DiscRecord record)
    {
        var updated = record.Copy();
        updated.ByHand = true;
        library.Replace(record, updated);
        return updated;
    }

    /// <summary>A small cover, to show in a list.</summary>
    public Task<byte[]?> SmallCoverAsync(string? url, IReadOnlyDictionary<int, string> sizes, CancellationToken cancel = default) => covers.SmallAsync(url, sizes, cancel);

    private async Task<DiscRecord> ApplyAsync(DiscRecord record, AlbumTags album, Cover? cover, string note, bool byHand, CancellationToken cancel, bool noCover = false)
    {
        var settings = store.Settings;
        await filing.WaitAsync(cancel);
        try
        {
            if (!library.All.Contains(record)) throw new IOException("The disc was tagged or read again meanwhile.");
            var written = await Task.Run(() => Retagger.Retag(record.Files, record.Disc, album, cover, settings, record.IndexPoints,
                dropArt: noCover || album is { CoverUrl: null, ReleaseMbid: { } release } && release != record.ReleaseMbid), cancel);
            var updated = new DiscRecord
            {
                DiscId = record.DiscId,
                When = record.When,
                Standing = record.Accurate ? DiscStanding.Kept : DiscStanding.ReadAgain,
                Title = album.Title,
                Artist = album.Artist,
                ReleaseMbid = album.ReleaseMbid,
                DiscNumber = album.DiscNumber,
                DiscTotal = album.DiscTotal,
                Folder = written.Folder,
                Files = [.. written.Files],
                Tracks = record.Tracks,
                LeadOut = record.LeadOut,
                Catalog = record.Catalog,
                Isrcs = record.Isrcs,
                Indexes = record.Indexes,
                Result = (HowRead(record.Result) + " " + note).TrimEnd(),
                Accurate = record.Accurate,
                ByHand = byHand,
                Published = album.Published,
                Choices = record.Choices,
                CheckedAgain = record.CheckedAgain,
            };
            library.Replace(record, updated);
            return updated;
        }
        finally
        {
            filing.Release();
        }
    }

    /// <summary>What a record's result says of the read, without what it said of the tags.</summary>
    private static string HowRead(string result)
    {
        foreach (var tagNote in new[] { " music-id doesn't know it yet", " Not tagged:", " Tagged later, from music-id.", " Tagged again, as disc ", " Tagged by hand." })
            result = result.Split(tagNote)[0];
        return result;
    }

    public void Dispose()
    {
        stopping.Cancel();
        recheck?.Dispose();
        lock (gate)
            foreach (var (drive, handler) in watching) drive.MediaChanged -= handler;
        queue.Writer.TryComplete();
        try
        {
            Task.WaitAll([.. running, writer], TimeSpan.FromSeconds(10));
        }
        catch (AggregateException)
        {
            // Stopped: what was being read or written says so.
        }
        stopping.Dispose();
    }

    private sealed class Reporter(Action<ReadProgress> report) : IProgress<ReadProgress>
    {
        public void Report(ReadProgress value) => report(value);
    }
}
