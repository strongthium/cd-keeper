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
    /// <summary>The table of contents of the disc looked at, audio or not.</summary>
    internal DiscLayout? Looked { get; set; }

    /// <summary>A disc on its way as given, for the sample's pictures: nothing is read.</summary>
    public static DiscJob Shown(ICdDrive drive, DateTimeOffset started, Stage stage, string title, string artist, string message, double? done = null,
        double speed = 0, DiscInfo? disc = null, DiscRecord? record = null) =>
        new(drive) { Started = started, Stage = stage, Title = title, Artist = artist, Message = message, Done = done, Speed = speed, Disc = disc, Record = record };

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
        recheck = new Timer(_ => _ = RecheckAsync(), null, TimeSpan.FromSeconds(30), TimeSpan.FromHours(6));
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
                if (t.IsCompletedSuccessfully && t.Result.FirstOrDefault() is { } best)
                {
                    job.Title = best.Album.Title;
                    job.Artist = best.Album.Artist;
                    Say(job);
                }
            }, TaskScheduler.Default);

            var offset = store.Offset(drive);
            var options = new ReadOptions
            {
                ReadOffset = offset.Use,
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
                }
                rip.DriveOffset = store.Offset(drive);
                if (verification is null || verification.NeedsSecureRead)
                {
                    // Nothing to check it against: every sector is read a second time and compared instead.
                    Say(job, Stage.ReadingAgain, verification?.Lookup.Problem ?? "CTDB doesn't have this disc: reading it again to compare", 0);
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
                // The work folder goes too, once nothing is in it.
                try
                {
                    var work = Path.Combine(pending.Settings.MusicFolder, ".cd-keeper");
                    if (Directory.Exists(work) && !Directory.EnumerateFileSystemEntries(work).Any()) Directory.Delete(work);
                }
                catch (IOException)
                {
                    // Another drive's disc is in it now.
                }
                Interlocked.Decrement(ref toWrite);
            }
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
            var pick = ReleasePicker.Pick(matches, codes, codes.Catalog, codes.Isrcs, settings.PreferredCountries);
            var album = pick?.Album ?? ReleaseTags.Unknown(codes);
            job.Title = album.Title;
            job.Artist = album.Artist;
            var cover = pick is null ? null : await covers.GetAsync(album, settings.CoverSize, cancel);
            Say(job, Stage.Writing, "Writing the files", null);
            WrittenAlbum written;
            var earlier = library.Find(rip.Disc.DiscId);
            await filing.WaitAsync(cancel);
            try
            {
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
            var accurate = unverified == 0 && (verification?.Accurate == true || (rip.ReadTwice && verification?.Check is null));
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
            };
            if (earlier is not null) library.Replace(earlier, record);
            else library.Put(record);
            job.Record = record;
            Say(job, Stage.Done, result + (written.SetAside ? " A copy was already there: this one is beside it." : ""), 1);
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
        var how = unverified > 0
            ? $"{unverified} sectors never read the same twice: read it again."
            : verification?.Check is { Accurate: true } check
                ? $"Every track matches CTDB ({check.Tracks.Min(t => t.Confidence)})."
                : verification?.Check is { } some
                    ? $"{some.Tracks.Count(t => !t.Accurate)} tracks don't match CTDB: read it again."
                    : rip.ReadTwice ? "Read twice, the same." : "Read once.";
        // Nothing to line it up with: every sample is there, but the tracks may start a few hundredths of a second out.
        if (verification?.Check is null && rip.DriveOffset is { Known: false }) how += " Its drive's read offset isn't known yet.";
        var tags = album.Identified ? "" : asked.Length > 0 ? $" Not tagged: {asked}" : " music-id doesn't know it yet: tagged from the disc.";
        return how + tags;
    }

    // ---- Tagging later ----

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
                if (ReleasePicker.Pick(matches, disc, record.Catalog, record.Isrcs, settings.PreferredCountries) is not { } pick) continue;
                if (record.Files.Any(f => !File.Exists(f))) continue;
                var cover = await covers.GetAsync(pick.Album, settings.CoverSize, stopping.Token);
                await ApplyAsync(record, pick.Album, cover, "Tagged later, from music-id.", byHand: false, stopping.Token);
                tagged++;
            }
            catch (Exception exception) when (exception is MusicIdException or IOException or HttpRequestException or InvalidDataException)
            {
                // music-id isn't there, or a file is in use: next time.
            }
        }
        return tagged;
    }

    /// <summary>
    /// Tags a kept disc as an album picked or typed by hand, without the disc: its files are tagged again and moved to
    /// the album's folder, with the album's cover when it has one. music-id isn't asked about it again. Returns the
    /// disc's new record; a file that has gone, or is in use, is an <see cref="IOException"/>.
    /// </summary>
    public async Task<DiscRecord> RetagAsync(DiscRecord record, AlbumTags album, CancellationToken cancel = default)
    {
        if (record.Files.FirstOrDefault(f => !File.Exists(f)) is { } missing)
            throw new FileNotFoundException($"{missing} isn't there any more, so the disc can't be tagged again without being read again.", missing);
        var cover = await covers.GetAsync(album, store.Settings.CoverSize, cancel);
        return await ApplyAsync(record, album, cover, "Tagged by hand.", byHand: true, cancel);
    }

    private async Task<DiscRecord> ApplyAsync(DiscRecord record, AlbumTags album, Cover? cover, string note, bool byHand, CancellationToken cancel)
    {
        var settings = store.Settings;
        await filing.WaitAsync(cancel);
        try
        {
            var written = await Task.Run(() => Retagger.Retag(record.Files, record.Disc, album, cover, settings, record.IndexPoints), cancel);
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
                Result = HowRead(record.Result) + " " + note,
                Accurate = record.Accurate,
                ByHand = byHand,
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
        foreach (var tagNote in new[] { " music-id doesn't know it yet", " Not tagged:", " Tagged later, from music-id.", " Tagged by hand." })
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
