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
    public DateTimeOffset Started { get; } = DateTimeOffset.Now;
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
    private readonly Lock gate = new();
    private readonly List<DiscJob> jobs = [];
    private readonly Channel<Pending> queue = Channel.CreateUnbounded<Pending>();
    private readonly CancellationTokenSource stopping = new();
    private readonly Task writer;
    private readonly List<Task> running = [];
    private Timer? recheck;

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

    /// <summary>Watches a drive, or stops, as its switch says: a drive switched off is left alone.</summary>
    public void Watch(ICdDrive drive)
    {
        lock (gate)
        {
            if (watching.Remove(drive, out var old)) drive.MediaChanged -= old;
            if (!store.Settings.Uses(drive)) return;
            EventHandler handler = (_, _) =>
            {
                if (store.Settings.StartOnInsert) Begin(drive);
            };
            watching[drive] = handler;
            drive.MediaChanged += handler;
        }
    }

    /// <summary>Starts backing up the disc in a drive, unless it's already at it. Returns false when it is.</summary>
    public bool Begin(ICdDrive drive)
    {
        lock (gate)
        {
            if (stopping.IsCancellationRequested || !busy.Add(drive)) return false;
            var job = new DiscJob(drive);
            jobs.Add(job);
            var task = Task.Run(() => ReadAsync(job));
            running.Add(task);
            _ = task.ContinueWith(_ =>
            {
                lock (gate)
                {
                    busy.Remove(drive);
                    running.Remove(task);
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
            if (now.Length == 0 && queue.Reader.Count == 0 && !writing) return;
            if (now.Length > 0) await Task.WhenAll(now);
            else await Task.Delay(20);
        }
    }

    private volatile bool writing;

    private void Say(DiscJob job, Stage? stage = null, string? message = null, double? done = -1)
    {
        if (stage is { } s) job.Stage = s;
        if (message is not null) job.Message = message;
        if (done != -1) job.Done = done;
        Changed?.Invoke(job);
    }

    // ---- At each drive ----

    private async Task ReadAsync(DiscJob job)
    {
        var drive = job.Drive;
        var cancel = stopping.Token;
        try
        {
            var settings = store.Settings;
            var disc = await Task.Run(() => DiscReading.Read(drive), cancel);
            if (disc is null)
            {
                // Taken out, or a disc of data only: nothing to do, and nothing to say once it's gone.
                if (drive.ReadLayout() is null) Remove(job);
                else Say(job, Stage.NotAudio, "Not an audio CD.");
                return;
            }
            job.Disc = disc;
            job.Title = disc.CdText?.Album ?? "";
            job.Artist = disc.CdText?.AlbumArtist ?? "";
            if (library.Find(disc.DiscId) is { Standing: DiscStanding.Kept } kept)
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

            var offset = store.ReadOffset(drive);
            var options = new ReadOptions
            {
                ReadOffset = offset ?? 0,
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
                    verification = await DiscVerifier.VerifyAsync(drive, rip, ctdb, options, progress, cancel);
                    if (verification.FoundOffset is { } found) store.SetReadOffset(drive, found);
                }
                if (verification is null || verification.NeedsSecureRead)
                {
                    // Nothing to check it against: every sector is read a second time and compared instead.
                    Say(job, Stage.ReadingAgain, verification?.Lookup.Problem ?? "CTDB doesn't have this disc: reading it again to compare", 0);
                    await Task.Run(() => DiscRipper.MakeSecure(drive, rip, options, progress, cancel), cancel);
                }
                Eject(drive, settings);
                Say(job, Stage.Waiting, "Read: waiting to be written", null);
                await queue.Writer.WriteAsync(new Pending(job, rip, verification, identify, settings), cancel);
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
            writing = true;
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
                writing = queue.Reader.Count > 0;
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
            var written = await Task.Run(() => AlbumWriter.Write(new RipAudio(rip), job.Drive, rip, album, cover, settings, verification, cancel), cancel);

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
            library.Put(record);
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

    private static string Result(DiscRip rip, Verification? verification, int unverified, AlbumTags album, string asked)
    {
        var how = unverified > 0
            ? $"{unverified} sectors never read the same twice: read it again."
            : verification?.Check is { Accurate: true } check
                ? $"Every track matches CTDB ({check.Tracks.Min(t => t.Confidence)})."
                : verification?.Check is { } some
                    ? $"{some.Tracks.Count(t => !t.Accurate)} tracks don't match CTDB: read it again."
                    : rip.ReadTwice ? "Read twice, the same." : "Read once.";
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
        foreach (var record in library.All.Where(r => r.Standing == DiscStanding.NeedsTags || (r.Standing == DiscStanding.ReadAgain && r.ReleaseMbid is null)))
        {
            try
            {
                var disc = record.Disc;
                var matches = await client.DiscAsync(disc.MusicBrainzToc, record.DiscId, stopping.Token);
                if (ReleasePicker.Pick(matches, disc, record.Catalog, record.Isrcs, settings.PreferredCountries) is not { } pick) continue;
                if (record.Files.Any(f => !File.Exists(f))) continue;
                var cover = await covers.GetAsync(pick.Album, settings.CoverSize, stopping.Token);
                var written = Retagger.Retag(record.Files, disc, pick.Album, cover, settings, record.IndexPoints);
                var updated = new DiscRecord
                {
                    DiscId = record.DiscId,
                    When = record.When,
                    Standing = record.Accurate ? DiscStanding.Kept : DiscStanding.ReadAgain,
                    Title = pick.Album.Title,
                    Artist = pick.Album.Artist,
                    ReleaseMbid = pick.Album.ReleaseMbid,
                    DiscNumber = pick.Album.DiscNumber,
                    DiscTotal = pick.Album.DiscTotal,
                    Folder = written.Folder,
                    Files = [.. written.Files],
                    Tracks = record.Tracks,
                    LeadOut = record.LeadOut,
                    Catalog = record.Catalog,
                    Isrcs = record.Isrcs,
                    Indexes = record.Indexes,
                    Result = record.Result.Split(" music-id doesn't know it yet")[0].Split(" Not tagged:")[0] + " Tagged later, from music-id.",
                    Accurate = record.Accurate,
                };
                library.Replace(record, updated);
                tagged++;
            }
            catch (Exception exception) when (exception is MusicIdException or IOException or HttpRequestException or InvalidDataException)
            {
                // music-id isn't there, or a file is in use: next time.
            }
        }
        return tagged;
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
