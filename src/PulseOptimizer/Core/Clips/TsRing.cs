namespace Pulse.Core.Clips;

/// <summary>
/// Where the replay's bytes live: fixed 64 KB blocks that are reused, either in memory or in one temporary file
/// (deleted when it's closed). Reusing same-size blocks keeps memory flat: growing buffers used to hold up to twice
/// the replay and left big freed arrays behind for the garbage collector.
/// </summary>
public sealed class ChunkStore : IDisposable
{
    public const int Size = 64 * 1024; // under the large-object threshold, so blocks never fragment memory
    readonly List<byte[]> _mem = new();
    readonly Stack<int> _free = new();
    FileStream _file;
    int _count;

    public bool OnDisk => _file != null;

    /// <summary>A store in memory, or (when <paramref name="tempFile"/> is given) in that file on disk.</summary>
    public ChunkStore(string tempFile = null)
    {
        if (tempFile == null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(tempFile)!);
        // Written straight through to the disk. Before, the file was opened "random access" and "delete on close",
        // and Windows kept the whole replay in memory as file cache it never let go of: the replay was "on disk" but
        // memory still filled up as you played. Written through, what's cached is clean and Windows hands it back the
        // moment anything else needs it. The picture is byte for byte the same either way.
        _file = new FileStream(tempFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.WriteThrough);
        _path = tempFile;
    }

    string _path;

    /// <summary>Replay files left behind by a Vanta that didn't close normally (a crash, a power cut): deleted.</summary>
    public static void DeleteLeftovers(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var f in Directory.EnumerateFiles(folder, "replay-*.tmp"))
            {
                // replay-<process id>-<guid>.tmp: only files of Vanta copies that aren't running any more.
                var parts = Path.GetFileNameWithoutExtension(f).Split('-');
                if (parts.Length < 2 || !int.TryParse(parts[1], out var pid)) continue;
                if (pid == Environment.ProcessId || Running(pid)) continue;
                try { File.Delete(f); } catch { } // in use: it belongs to a recorder that's still going
            }
        }
        catch { }
    }

    static bool Running(int pid)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return !p.HasExited; } catch { return false; }
    }

    public int Alloc()
    {
        if (_free.Count > 0) return _free.Pop();
        if (_file == null) _mem.Add(new byte[Size]);
        return _count++;
    }

    public void Free(int id) => _free.Push(id);

    public void Write(int id, byte[] data, int length)
    {
        if (_file == null) { Buffer.BlockCopy(data, 0, _mem[id], 0, length); return; }
        _file.Position = (long)id * Size;
        _file.Write(data, 0, length);
    }

    public void CopyTo(int id, int length, Stream output, byte[] scratch)
    {
        if (_file == null) { output.Write(_mem[id], 0, length); return; }
        _file.Position = (long)id * Size;
        _file.ReadExactly(scratch, 0, length);
        output.Write(scratch, 0, length);
    }

    /// <summary>Bytes this store keeps in Pulse's memory.</summary>
    public long MemoryBytes => _file == null ? (long)_mem.Count * Size : 0;

    public void Dispose()
    {
        try { _file?.Dispose(); } catch { }
        _file = null;
        if (_path != null) { try { File.Delete(_path); } catch { } _path = null; }
        _mem.Clear();
        _free.Clear();
    }
}

/// <summary>
/// The instant-replay buffer. FFmpeg streams the encoded recording as MPEG-TS (188-byte packets); this keeps the last
/// N seconds, split into groups that each start at a video keyframe, so a saved clip always starts cleanly. The bytes
/// are kept in a <see cref="ChunkStore"/> (memory, or a temporary file on disk).
/// </summary>
public sealed class TsRing : IDisposable
{
    public const int PacketSize = 188;
    public const int VideoPid = 0x100;   // FFmpeg's first stream; Pulse always maps video first
    const int PatPid = 0;

    sealed class Group
    {
        public double Time;                    // seconds on the ring's clock when the keyframe arrived
        public double MinPts = double.NaN;     // earliest timestamp (s) of any stream in the group: where a clip from here starts
        public double MinVideoPts = double.NaN; // earliest picture timestamp (s) in the group
        public readonly List<(int Id, int Length)> Chunks = new();
        public long Length;
    }

    ChunkStore _store = new();
    readonly byte[] _stage = new byte[ChunkStore.Size]; // the newest block, filled before it's stored
    readonly byte[] _scratch = new byte[ChunkStore.Size];
    int _stageLen;

    /// <summary>Keeps the replay in a temporary file on disk instead of memory (Pulse then uses almost no memory for it).</summary>
    public void UseDisk(string tempFile)
    {
        lock (_gate)
        {
            Clear();
            _store.Dispose();
            try { _store = new ChunkStore(tempFile); }
            catch { _store = new ChunkStore(); } // no room or no access: memory still works
        }
    }

    public bool OnDisk { get { lock (_gate) return _store.OnDisk; } }
    /// <summary>Bytes the replay takes in Pulse's memory (blocks in memory, or just the newest block when on disk).</summary>
    public long MemoryBytes { get { lock (_gate) return _store.MemoryBytes + _stage.Length * 2; } }

    void Append(ReadOnlySpan<byte> p)
    {
        int i = 0;
        while (i < p.Length)
        {
            int take = Math.Min(p.Length - i, _stage.Length - _stageLen);
            p.Slice(i, take).CopyTo(_stage.AsSpan(_stageLen));
            _stageLen += take;
            i += take;
            if (_stageLen == _stage.Length) Flush();
        }
        _current.Length += p.Length;
    }

    /// <summary>Stores the newest block in the current group.</summary>
    void Flush()
    {
        if (_stageLen == 0 || _current == null) { _stageLen = 0; return; }
        int id = _store.Alloc();
        try { _store.Write(id, _stage, _stageLen); }
        catch
        {
            // The disk filled up or went away: carry on in memory (the replay so far is dropped).
            _store.Dispose();
            _store = new ChunkStore();
            foreach (var g in _groups) { g.Chunks.Clear(); g.Length = 0; }
            _groups.Clear();
            _current = null;
            _bytes = 0;
            _stageLen = 0;
            return;
        }
        _current.Chunks.Add((id, _stageLen));
        _stageLen = 0;
    }

    void Drop(Group g)
    {
        foreach (var (id, _) in g.Chunks) _store.Free(id);
        _bytes -= g.Length;
    }

    readonly object _gate = new();
    readonly LinkedList<Group> _groups = new();
    readonly byte[] _carry = new byte[PacketSize];
    int _carryLen;
    byte[] _pat, _pmt;
    int _pmtPid = -1;
    long _bytes;
    Group _current;
    double _lastVideo = -1, _lastKeyframe = -1;
    // Long recordings being written to disk as they happen (the session hotkey, a VALORANT match kept for highlights).
    // Each starts at the next keyframe so its file plays from its first frame.
    sealed class Tap { public Stream Out; public bool WaitsForKey = true; public double FirstKey = -1, FirstPts = double.NaN; }

    // ── When things were really captured ──
    // A packet reaches Vanta a little after its frame was captured (encoding, FFmpeg lining sound up with the
    // picture, the pipe), and how long varies from moment to moment (often 100+ ms, sometimes much more). Clips used
    // to place keys, clicks and kills by when packets arrived, so they showed up early. Every packet carries its
    // capture timestamp (PTS), so: capture time on the ring's clock = PTS + offset, where the offset is the smallest
    // (arrival − PTS) seen, i.e. the fastest a frame has ever come through, a few milliseconds over the true moment.
    double _ptsOffset = double.NaN, _offsetAt, _lastVideoPts = double.NaN;
    long _lastRawPts = -1, _wraps;

    /// <summary>The PTS (seconds, unwrapped) a packet starting a PES carries, or NaN.</summary>
    double PtsOf(ReadOnlySpan<byte> p)
    {
        if ((p[1] & 0x40) == 0) return double.NaN;            // not the start of a PES packet
        int afc = (p[3] >> 4) & 0x3;
        if ((afc & 0x1) == 0) return double.NaN;               // no payload
        int o = 4 + ((afc & 0x2) != 0 ? 1 + p[4] : 0);
        if (o + 14 > p.Length || p[o] != 0 || p[o + 1] != 0 || p[o + 2] != 1) return double.NaN;
        if ((p[o + 7] & 0x80) == 0) return double.NaN;         // no PTS
        int b = o + 9;
        long raw = ((long)(p[b] >> 1) & 0x7) << 30 | (long)p[b + 1] << 22 | (long)(p[b + 2] >> 1) << 15 | (long)p[b + 3] << 7 | (long)(p[b + 4] >> 1);
        // 33 bits at 90 kHz wraps every 26.5 hours: count wraps so long sessions keep counting up.
        if (_lastRawPts >= 0 && raw < _lastRawPts - (1L << 32)) _wraps++;
        else if (_lastRawPts >= 0 && raw > _lastRawPts + (1L << 32) && _wraps > 0) return (raw + (_wraps - 1) * (1L << 33)) / 90000.0;
        _lastRawPts = raw;
        return (raw + _wraps * (1L << 33)) / 90000.0;
    }

    /// <summary>Ring-clock time a stream timestamp was captured at, or NaN before any picture arrived.</summary>
    double CaptureOf(double pts) => double.IsNaN(_ptsOffset) || double.IsNaN(pts) ? double.NaN : pts + _ptsOffset;

    /// <summary>Ring-clock time the newest frame in the replay was captured, or −1.</summary>
    public double LastCapture(double fallback)
    {
        lock (_gate) { var c = CaptureOf(_lastVideoPts); return double.IsNaN(c) ? fallback : c; }
    }

    /// <summary>
    /// Ring-clock time of the very start of the clip <see cref="SaveTo"/> would write for these arguments (its earliest
    /// timestamp, which a player shows as 0:00), or <paramref name="fallback"/> when the timestamps aren't known.
    /// </summary>
    public double CaptureStartFor(double seconds, double now, double fallback)
    {
        lock (_gate)
        {
            if (_groups.Count == 0) return fallback;
            var start = _groups.First;
            for (var g = _groups.First; g != null; g = g.Next)
                if (now - g.Value.Time >= seconds) start = g;
            double min = double.NaN;
            for (var g = start; g != null; g = g.Next)
                if (!double.IsNaN(g.Value.MinPts) && !(g.Value.MinPts >= min)) min = g.Value.MinPts;
            var c = CaptureOf(min);
            return double.IsNaN(c) ? fallback : c;
        }
    }
    /// <summary>
    /// Seconds from the start of that clip to its first picture. Sound sent before the keyframe the clip starts on is
    /// written with it, so a clip could open with up to a quarter second of sound and no picture; players handle that
    /// differently, which moved the picture against the keys overlay. 0 when not known.
    /// </summary>
    public double PictureLeadFor(double seconds, double now)
    {
        lock (_gate)
        {
            if (_groups.Count == 0) return 0;
            var start = _groups.First;
            for (var g = _groups.First; g != null; g = g.Next)
                if (now - g.Value.Time >= seconds) start = g;
            double min = double.NaN, video = double.NaN;
            for (var g = start; g != null; g = g.Next)
            {
                if (!double.IsNaN(g.Value.MinPts) && !(g.Value.MinPts >= min)) min = g.Value.MinPts;
                if (!double.IsNaN(g.Value.MinVideoPts) && !(g.Value.MinVideoPts >= video)) video = g.Value.MinVideoPts;
            }
            double lead = video - min;
            return double.IsNaN(lead) || lead <= 0 || lead > 5 ? 0 : lead;
        }
    }
    readonly List<Tap> _taps = new();

    /// <summary>
    /// Also writes everything from the next keyframe on to <paramref name="output"/> (a long recording), until
    /// <see cref="StopTap"/>. Writes go straight to the file, so memory use doesn't grow with the recording's length.
    /// </summary>
    public void StartTap(Stream output)
    {
        lock (_gate)
        {
            _taps.Add(new Tap { Out = output });
            if (_pat != null) output.Write(_pat);
            if (_pmt != null) output.Write(_pmt);
        }
    }

    /// <summary>Stops the oldest long recording and returns its stream (the caller closes it).</summary>
    public Stream StopTap()
    {
        lock (_gate)
        {
            if (_taps.Count == 0) return null;
            var t = _taps[0];
            _taps.RemoveAt(0);
            return t.Out;
        }
    }

    /// <summary>
    /// Stops the long recording writing to <paramref name="output"/>. Returns the ring-clock time of its first keyframe
    /// (where its file starts), or -1 if nothing was written.
    /// </summary>
    public double StopTap(Stream output)
    {
        lock (_gate)
        {
            var t = _taps.FirstOrDefault(x => x.Out == output);
            if (t == null) return -1;
            _taps.Remove(t);
            var c = CaptureOf(t.FirstPts);
            return double.IsNaN(c) || t.FirstKey < 0 ? t.FirstKey : c;
        }
    }

    /// <summary>The ring-clock time where the clip <see cref="SaveTo"/> would start (its first keyframe), or -1.</summary>
    public double StartTimeFor(double seconds, double now)
    {
        lock (_gate)
        {
            if (_groups.Count == 0) return -1;
            double start = _groups.First.Value.Time;
            foreach (var g in _groups) if (now - g.Time >= seconds) start = g.Time;
            return start;
        }
    }

    /// <summary>Seconds of replay kept (a little more is kept so a full-length clip always starts on a keyframe).</summary>
    public double KeepSeconds { get; set; } = 60;
    /// <summary>Hard memory cap in bytes (0 = none). Old groups are dropped past it, whatever their age.</summary>
    public long MaxBytes { get; set; }

    /// <summary>
    /// Seconds since the last video keyframe arrived, or -1 if none has yet. Keyframes come every second while the
    /// capture works, so a large value means the picture stopped (for example a display mode change when a match
    /// loads) while sound kept going.
    /// </summary>
    public double SecondsSinceKeyframe(double now) { lock (_gate) return _lastKeyframe < 0 ? -1 : now - _lastKeyframe; }
    /// <summary>Seconds since any video data arrived, or -1 if none has yet.</summary>
    public double SecondsSinceVideo(double now) { lock (_gate) return _lastVideo < 0 ? -1 : now - _lastVideo; }
    /// <summary>Bytes currently held, for the "memory used" readout.</summary>
    public long Bytes { get { lock (_gate) return _bytes; } }
    /// <summary>Seconds of replay currently held.</summary>
    public double HeldSeconds(double now)
    {
        lock (_gate) return _groups.First == null ? 0 : now - _groups.First.Value.Time;
    }

    /// <summary>Adds bytes straight from FFmpeg's output (any length; partial packets are carried over).</summary>
    public void Write(ReadOnlySpan<byte> data, double now)
    {
        lock (_gate)
        {
            int i = 0;
            if (_carryLen > 0)
            {
                int take = Math.Min(PacketSize - _carryLen, data.Length);
                data[..take].CopyTo(_carry.AsSpan(_carryLen));
                _carryLen += take;
                i = take;
                if (_carryLen < PacketSize) return;
                Packet(_carry, now);
                _carryLen = 0;
            }
            for (; i + PacketSize <= data.Length; i += PacketSize)
            {
                if (data[i] != 0x47) { i = Resync(data, i) - PacketSize; continue; } // lost sync: find the next 0x47
                Packet(data.Slice(i, PacketSize), now);
            }
            if (i < data.Length) { data[i..].CopyTo(_carry); _carryLen = data.Length - i; }
            Prune(now);
        }
    }

    static int Resync(ReadOnlySpan<byte> data, int from)
    {
        for (int j = from + 1; j < data.Length; j++)
            if (data[j] == 0x47) return j;
        return data.Length;
    }

    void Packet(ReadOnlySpan<byte> p, double now)
    {
        int pid = ((p[1] & 0x1F) << 8) | p[2];
        if (pid == PatPid) { _pat = p.ToArray(); _pmtPid = PmtPidFromPat(p); return; }
        if (pid == _pmtPid) { _pmt = p.ToArray(); return; }
        bool key = false;
        double pts = PtsOf(p);
        if (pid == VideoPid)
        {
            _lastVideo = now;
            if (!double.IsNaN(pts))
            {
                _lastVideoPts = pts;
                // The smallest delay seen, let up very slowly (1 ms a second) so it follows the clocks if they drift.
                if (!double.IsNaN(_ptsOffset)) _ptsOffset += Math.Max(0, now - _offsetAt) * 0.001;
                _offsetAt = now;
                double d = now - pts;
                if (double.IsNaN(_ptsOffset) || d < _ptsOffset) _ptsOffset = d;
            }
            if (IsKeyframeStart(p)) { key = true; _lastKeyframe = now; Flush(); _groups.AddLast(_current = new Group { Time = now }); }
        }
        if (!double.IsNaN(pts) && _current != null && !(pts >= _current.MinPts)) _current.MinPts = pts;
        if (pid == VideoPid && !double.IsNaN(pts) && _current != null && !(pts >= _current.MinVideoPts)) _current.MinVideoPts = pts;
        for (int t = _taps.Count - 1; t >= 0; t--)
        {
            var tap = _taps[t];
            if (key && tap.WaitsForKey) { tap.WaitsForKey = false; tap.FirstKey = now; }
            if (!tap.WaitsForKey && !double.IsNaN(pts) && !(pts >= tap.FirstPts)) tap.FirstPts = pts;
            if (!tap.WaitsForKey)
                try { tap.Out.Write(p); } catch { _taps.RemoveAt(t); } // disk full or removed: the replay keeps working
        }
        if (_current == null) return; // nothing useful before the first keyframe
        // No keyframe for a long time means the picture stopped: don't keep piling sound onto the last frame,
        // or a saved clip becomes minutes of a frozen picture.
        if (pid != VideoPid && now - _current.Time > StaleGroupSeconds) return;
        Append(p);
        if (_current == null) return; // the store failed and was reset
        _bytes += PacketSize;
    }

    /// <summary>A packet that starts a video frame with the random-access flag set (FFmpeg sets it on keyframes).</summary>
    internal static bool IsKeyframeStart(ReadOnlySpan<byte> p)
    {
        bool payloadStart = (p[1] & 0x40) != 0;
        int afc = (p[3] >> 4) & 0x3;
        if (!payloadStart || (afc & 0x2) == 0 || p[4] == 0) return false; // no adaptation field
        return (p[5] & 0x40) != 0; // random_access_indicator
    }

    static int PmtPidFromPat(ReadOnlySpan<byte> p)
    {
        // PAT: header (4) + pointer field + table: table_id(1) len(2) ts_id(2) ver(1) sec(1) last(1) then programs.
        int ptr = 4 + 1 + p[4];
        int program = ptr + 8;
        if (program + 4 > p.Length) return -1;
        return ((p[program + 2] & 0x1F) << 8) | p[program + 3];
    }

    /// <summary>A group (one keyframe to the next) longer than this is treated as a stalled picture.</summary>
    public const double StaleGroupSeconds = 5;

    void Prune(double now)
    {
        while (MaxBytes > 0 && _bytes > MaxBytes && _groups.First?.Next != null)
        {
            Drop(_groups.First.Value);
            _groups.RemoveFirst();
        }
        // Keep the newest group that started at least KeepSeconds ago, drop everything before it.
        while (_groups.First?.Next != null && now - _groups.First.Next.Value.Time >= KeepSeconds)
        {
            Drop(_groups.First.Value);
            _groups.RemoveFirst();
        }
    }

    /// <summary>
    /// The last <paramref name="seconds"/> of recording as a playable MPEG-TS file (starting at a keyframe, with the
    /// stream tables first). Returns the number of bytes written, or 0 if nothing has been recorded yet.
    /// </summary>
    public long SaveTo(Stream output, double seconds, double now)
    {
        lock (_gate)
        {
            if (_groups.Count == 0 || _pat == null || _pmt == null) return 0;
            // Start at the last keyframe at or before the cut-off, so the clip is at least as long as asked.
            var start = _groups.First;
            for (var g = _groups.First; g != null; g = g.Next)
                if (now - g.Value.Time >= seconds) start = g;
            output.Write(_pat);
            output.Write(_pmt);
            long n = 2 * PacketSize;
            for (var g = start; g != null; g = g.Next)
            {
                foreach (var (id, len) in g.Value.Chunks) _store.CopyTo(id, len, output, _scratch);
                if (g.Value == _current && _stageLen > 0) output.Write(_stage, 0, _stageLen);
                n += g.Value.Length;
            }
            return n;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            foreach (var g in _groups) foreach (var (id, _) in g.Chunks) _store.Free(id);
            _groups.Clear();
            _current = null;
            _bytes = 0;
            _carryLen = 0;
            _stageLen = 0;
            _ptsOffset = _lastVideoPts = double.NaN;
            _lastRawPts = -1;
            _wraps = 0;
        }
    }

    public void Dispose() { lock (_gate) { Clear(); _store.Dispose(); } }
}
