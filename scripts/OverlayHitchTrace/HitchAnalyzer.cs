// Finds the hitches of a game in an ETW trace and says what its presenting thread waited for.
// Compiled by HitchTrace.ps1 with Add-Type, so C# 5 only. Reads the text of "xperf -a dumper".
//
// Pass 1 reads the DXGI presents: the frame times, the hitches and normal frames for comparison.
// Pass 2 reads the thread scheduling and walks every one of those frames back from its Present: while
// the thread ran, the time is its own; while it waited, the walk continues in the thread that
// readied it. The result covers the whole frame, so a hitch minus a normal frame is the cause.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

public static class HitchAnalyzer
{
    const string DxgiProvider = "{CA11C036-0102-4A2D-A6AD-F03CFED5D3C9}";
    const int ReferenceFrames = 200;
    enum Kind { Run, Preempted, WaitForCore, Device, Unknown }

    sealed class SwitchIn
    {
        public long Time, OutTime, ReadyTime = -1, EndTime = long.MaxValue;
        public int Cpu, ReadyBy, Displaced;
        public bool ReadyInDpc;
        public string OutState, Reason;
    }
    sealed class ThreadInfo { public int Pid; public string Process = "?", Name = "", Start = "?"; }
    sealed class Segment { public long From, To; public int Tid, Cpu, Other; public Kind Kind; public string Detail = ""; }
    sealed class Interval { public long From, To; public int Cpu; public string Image; public bool Dpc; }
    sealed class Sample { public long Time; public int Tid; public string Image; }
    sealed class Frame
    {
        public long From, To; public int Tid; public bool Hitch; public bool Closed;
        public readonly Dictionary<int, List<SwitchIn>> Threads = new Dictionary<int, List<SwitchIn>>();
        public readonly Dictionary<int, long> CpuByThread = new Dictionary<int, long>();
        public readonly List<Interval> Interrupts = new List<Interval>();
        public readonly List<Sample> Samples = new List<Sample>();
        public readonly List<string> Faults = new List<string>();
        public List<Segment> Path;
        public double Ms { get { return (To - From) / 1000.0; } }
    }
    sealed class Present { public long Time; public int Tid; }
    sealed class Running { public int Tid; public SwitchIn In; }

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static Dictionary<int, ThreadInfo> threads;
    static int targetPid;

    static StreamReader Dump(string xperf, string etl, string extra, out Process process)
    {
        var info = new ProcessStartInfo(xperf, "-i \"" + etl + "\" -a dumper " + extra)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
        };
        info.EnvironmentVariables["_NT_SYMBOL_PATH"] = ""; // module names are enough; never wait for a symbol server
        process = Process.Start(info);
        process.ErrorDataReceived += delegate { };
        process.BeginErrorReadLine();
        return process.StandardOutput;
    }

    static string Field(string[] f, int i) { return i < f.Length ? f[i].Trim() : ""; }
    static long Number(string text) { long v; return long.TryParse(text.Trim(), NumberStyles.Integer, Inv, out v) ? v : 0; }
    static void ParseProcess(string text, out string name, out int pid)
    {
        name = text.Trim(); pid = -1;
        int open = name.LastIndexOf('('), close = name.LastIndexOf(')');
        if (open < 0 || close < open) return;
        int.TryParse(name.Substring(open + 1, close - open - 1).Trim(), NumberStyles.Integer, Inv, out pid);
        name = name.Substring(0, open).Trim();
    }
    static string Module(string imageFunction)
    {
        // xperf writes "Unknown" where a protected game hides its modules.
        string s = imageFunction.Trim(); int bang = s.IndexOf('!');
        return (bang > 0 ? s.Substring(0, bang) : s).Trim('"');
    }
    static ThreadInfo Info(int tid)
    {
        ThreadInfo info;
        if (!threads.TryGetValue(tid, out info)) threads[tid] = info = new ThreadInfo();
        return info;
    }
    static void Learn(int tid, string process)
    {
        if (tid == 0) return;
        ThreadInfo info = Info(tid);
        if (info.Process != "?") return;
        ParseProcess(process, out info.Process, out info.Pid);
    }
    static string Label(int tid, int presenter)
    {
        if (tid == 0) return "idle";
        ThreadInfo info = Info(tid);
        string what = tid == presenter ? "presenting thread" : info.Name.Length > 0 ? info.Name : info.Start == "Unknown" || info.Start == "?" ? "unnamed thread" : info.Start;
        return info.Process + " [" + what + "]";
    }

    public static int Analyze(string xperf, string etl, string processName, double hitchMs, int maxHitches, TextWriter output)
    {
        threads = new Dictionary<int, ThreadInfo>();
        List<Present> presents = ReadPresents(xperf, etl, processName, output);
        if (presents == null) return 0;

        var times = new List<double>();
        for (int i = 1; i < presents.Count; ++i) times.Add((presents[i].Time - presents[i - 1].Time) / 1000.0);
        double[] sorted = times.OrderBy(x => x).ToArray();
        double median = sorted[sorted.Length / 2];
        double limit = median + hitchMs;
        double seconds = (presents[presents.Count - 1].Time - presents[0].Time) / 1e6;
        output.WriteLine(string.Format(Inv, "Frames:          {0} in {1:F1} s, {2:F1} FPS, median {3:F2} ms, P99 {4:F2} ms, P99.9 {5:F2} ms, longest {6:F2} ms",
            times.Count, seconds, times.Count / seconds, median, At(sorted, .99), At(sorted, .999), sorted[sorted.Length - 1]));

        var frames = new List<Frame>();
        foreach (int i in Enumerable.Range(0, times.Count).Where(i => times[i] >= limit).OrderByDescending(i => times[i]).Take(maxHitches))
            frames.Add(NewFrame(presents, i, true));
        int count = times.Count(x => x >= limit);
        output.WriteLine(string.Format(Inv, "Hitches:         {0} frames of at least {1:F2} ms (median + {2:F1} ms){3}", count, limit, hitchMs,
            count > maxHitches ? ", the longest " + maxHitches + " analyzed" : ""));
        // Normal frames: around the median, away from a hitch, spread over the recording.
        var normal = new List<int>();
        for (int i = 3; i < times.Count - 3; ++i)
            if (times[i] >= At(sorted, .3) && times[i] <= At(sorted, .7) && Enumerable.Range(i - 3, 7).All(k => times[k] < limit)) normal.Add(i);
        int step = Math.Max(1, normal.Count / ReferenceFrames);
        for (int i = 0; i < normal.Count; i += step) frames.Add(NewFrame(presents, normal[i], false));
        if (count == 0)
        {
            output.WriteLine();
            output.WriteLine("No hitch in this recording. Record again, or lower -HitchMs.");
            return 0;
        }

        ReadScheduling(xperf, etl, frames, output);
        foreach (Frame frame in frames) frame.Path = Walk(frame);
        Report(frames, median, output);
        return count;
    }

    static double At(double[] sorted, double p) { return sorted[(int)Math.Round((sorted.Length - 1) * p)]; }
    static Frame NewFrame(List<Present> presents, int i, bool hitch)
    {
        return new Frame { From = presents[i].Time, To = presents[i + 1].Time, Tid = presents[i + 1].Tid, Hitch = hitch };
    }

    static List<Present> ReadPresents(string xperf, string etl, string processName, TextWriter output)
    {
        var chains = new Dictionary<string, List<Present>>();
        Process process; string line;
        using (StreamReader reader = Dump(xperf, etl, "-provider " + DxgiProvider, out process))
        {
            while ((line = reader.ReadLine()) != null)
            {
                string start = line.TrimStart();
                if (!start.StartsWith("Microsoft-Windows-DXGI/Present", StringComparison.Ordinal)) continue;
                string[] f = line.Split(',');
                string kind = f[0].Trim();
                bool plain = kind == "Microsoft-Windows-DXGI/Present/win:Start";
                if (!plain && kind != "Microsoft-Windows-DXGI/PresentMultiplaneOverlay/win:Start") continue;
                if (f.Length < 11 || Field(f, 1) == "TimeStamp" || (Number(f[10]) & 1) != 0) continue; // DXGI_PRESENT_TEST
                string name; int pid; ParseProcess(f[2], out name, out pid);
                string key = name + "|" + pid + "|" + f[9].Trim();
                List<Present> list;
                if (!chains.TryGetValue(key, out list)) chains[key] = list = new List<Present>();
                list.Add(new Present { Time = Number(f[1]), Tid = (int)Number(f[3]) });
            }
        }
        process.WaitForExit();
        string wanted = (processName ?? "").Trim();
        if (wanted.Length > 0 && !wanted.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) wanted += ".exe";
        var candidates = chains.Where(c =>
        {
            string name = c.Key.Split('|')[0];
            return wanted.Length > 0 ? name.Equals(wanted, StringComparison.OrdinalIgnoreCase)
                : !name.Equals("dwm.exe", StringComparison.OrdinalIgnoreCase) && !name.Equals("CapFrameX.exe", StringComparison.OrdinalIgnoreCase);
        }).OrderByDescending(c => c.Value.Count).ToList();
        if (candidates.Count == 0 || candidates[0].Value.Count < 100)
        {
            output.WriteLine("No DXGI game" + (wanted.Length > 0 ? " '" + wanted + "'" : "") + " with at least 100 presents in the trace. Presenting processes: " +
                (chains.Count == 0 ? "none" : string.Join(", ", chains.Select(c => c.Key.Split('|')[0] + " " + c.Value.Count).ToArray())));
            return null;
        }
        string[] target = candidates[0].Key.Split('|');
        targetPid = int.Parse(target[1], Inv);
        output.WriteLine("Game:            " + target[0] + " (PID " + target[1] + "), swapchain " + target[2]);
        return candidates[0].Value;
    }

    static void ReadScheduling(string xperf, string etl, List<Frame> frames, TextWriter output)
    {
        List<Frame> order = frames.OrderBy(f => f.From).ToList();
        var open = new List<Frame>();
        int next = 0; long switches = 0, clock = 0; bool body = false;
        var running = new Dictionary<int, Running>();                 // per CPU
        var lastOut = new Dictionary<int, SwitchIn>();                // per thread, only the Out fields
        var lastReady = new Dictionary<int, SwitchIn>();              // per thread, only the Ready fields
        Sample stackOwner = null;
        Process process; string line;
        using (StreamReader reader = Dump(xperf, etl, "", out process))
        {
            while ((line = reader.ReadLine()) != null)
            {
                if (!body) { if (line.StartsWith("EndHeader", StringComparison.Ordinal)) body = true; continue; }
                int comma = line.IndexOf(','); if (comma < 0) continue;
                string kind = line.Substring(0, comma).Trim();
                if (kind == "CSwitch")
                {
                    string[] f = line.Split(','); if (f.Length < 17) continue;
                    long t = Number(f[1]); clock = t; ++switches;
                    int newTid = (int)Number(f[3]), oldTid = (int)Number(f[9]), cpu = (int)Number(f[16]);
                    Learn(newTid, f[2]); Learn(oldTid, f[8]);
                    while (next < order.Count && order[next].From <= t) { Open(order[next], running); open.Add(order[next++]); }

                    Running current; running.TryGetValue(cpu, out current);
                    if (current != null && current.In != null) current.In.EndTime = t;
                    foreach (Frame frame in open) if (!frame.Closed) Account(frame, current, t);
                    if (oldTid != 0) lastOut[oldTid] = new SwitchIn { OutTime = t, OutState = Field(f, 12), Reason = Field(f, 13) };

                    var entry = new SwitchIn { Time = t, Cpu = cpu, Displaced = oldTid, OutTime = -1, OutState = "", Reason = "" };
                    SwitchIn known;
                    if (lastOut.TryGetValue(newTid, out known)) { entry.OutTime = known.OutTime; entry.OutState = known.OutState; entry.Reason = known.Reason; }
                    if (lastReady.TryGetValue(newTid, out known) && known.ReadyTime >= entry.OutTime)
                    { entry.ReadyTime = known.ReadyTime; entry.ReadyBy = known.ReadyBy; entry.ReadyInDpc = known.ReadyInDpc; }
                    running[cpu] = new Running { Tid = newTid, In = entry };
                    if (newTid != 0) foreach (Frame frame in open) if (!frame.Closed) Add(frame, newTid, entry);
                    for (int i = open.Count - 1; i >= 0; --i)
                    {
                        if (!open[i].Closed && t >= open[i].To) { foreach (Running r in running.Values) Account(open[i], r, open[i].To); open[i].Closed = true; }
                        if (t > open[i].To + 20000) open.RemoveAt(i); // interrupts and samples are written a little later
                    }
                }
                else if (kind == "ReadyThread")
                {
                    string[] f = line.Split(','); if (f.Length < 9) continue;
                    lastReady[(int)Number(f[5])] = new SwitchIn { ReadyTime = Number(f[1]), ReadyBy = (int)Number(f[3]), ReadyInDpc = Field(f, 9).Length > 0 };
                    Learn((int)Number(f[3]), f[2]); Learn((int)Number(f[5]), f[4]);
                }
                else if (kind == "T-DCStart" || kind == "T-Start")
                {
                    string[] f = line.Split(','); if (f.Length < 15) continue;
                    ThreadInfo info = Info((int)Number(f[3]));
                    if (kind == "T-Start") { info.Process = "?"; info.Name = ""; } // a reused thread ID
                    Learn((int)Number(f[3]), f[2]); info.Start = Module(f[14]);
                    string name = Field(f, 15).Trim('"'); if (name.Length > 0 && name != "Unknown") info.Name = name;
                }
                else if (kind == "ThreadName")
                {
                    string[] f = line.Split(new[] { ',' }, 5); if (f.Length == 5) { Learn((int)Number(f[3]), f[2]); Info((int)Number(f[3])).Name = f[4].Trim().Trim('"'); }
                }
                else if (open.Count == 0) continue;
                else if (kind == "DPC" || kind == "DPCTmr" || kind == "Interrupt")
                {
                    string[] f = line.Split(','); bool dpc = kind != "Interrupt"; int image = dpc ? 5 : 8; if (f.Length <= image) continue;
                    // xperf prints the end of the interval and its length: no context switch ever lies inside it.
                    long end = Number(f[1]), begin = end - Number(f[2]);
                    foreach (Frame frame in open)
                        if (end > frame.From && begin < frame.To)
                            frame.Interrupts.Add(new Interval { From = Math.Max(begin, frame.From), To = Math.Min(end, frame.To), Cpu = (int)Number(f[3]), Image = Module(f[image]), Dpc = dpc });
                }
                else if (kind == "SampledProfile")
                {
                    string[] f = line.Split(','); if (f.Length < 8) continue;
                    stackOwner = new Sample { Time = Number(f[1]), Tid = (int)Number(f[3]), Image = Module(f[7]) };
                    foreach (Frame frame in open) if (stackOwner.Time >= frame.From && stackOwner.Time <= frame.To) frame.Samples.Add(stackOwner);
                }
                else if (kind == "Stack" && stackOwner != null)
                {
                    string[] f = line.Split(','); if (f.Length < 6) continue;
                    if (Number(f[1]) != stackOwner.Time || (int)Number(f[2]) != stackOwner.Tid) continue;
                    string module = Module(f[5]);
                    if (!stackOwner.Image.EndsWith(module, StringComparison.OrdinalIgnoreCase) && stackOwner.Image.Split('<').Length < 3) stackOwner.Image += " < " + module;
                }
                else if (kind == "HardFault")
                {
                    string[] f = line.Split(','); long t = f.Length > 1 ? Number(f[1]) : 0;
                    foreach (Frame frame in open) if (t >= frame.From && t <= frame.To) frame.Faults.Add(string.Join(",", f.Skip(2).Select(x => x.Trim()).ToArray()));
                }
            }
        }
        process.WaitForExit();
        if (switches == 0) throw new InvalidDataException("The trace has no context switches.");
        foreach (Frame frame in open) if (!frame.Closed) { foreach (Running r in running.Values) Account(frame, r, Math.Min(frame.To, clock)); frame.Closed = true; }
        output.WriteLine(string.Format(Inv, "Scheduling:      {0:N0} context switches", switches));
    }

    static void Open(Frame frame, Dictionary<int, Running> running)
    {
        foreach (Running r in running.Values) if (r.Tid != 0) Add(frame, r.Tid, r.In);
    }
    static void Add(Frame frame, int tid, SwitchIn entry)
    {
        List<SwitchIn> list;
        if (!frame.Threads.TryGetValue(tid, out list)) frame.Threads[tid] = list = new List<SwitchIn>();
        list.Add(entry);
    }
    static void Account(Frame frame, Running r, long until)
    {
        if (r == null || r.Tid == 0) return;
        long time = Math.Min(until, frame.To) - Math.Max(r.In.Time, frame.From);
        if (time <= 0) return;
        long sum; frame.CpuByThread.TryGetValue(r.Tid, out sum); frame.CpuByThread[r.Tid] = sum + time;
    }

    static List<Segment> Walk(Frame frame)
    {
        var path = new List<Segment>(); int tid = frame.Tid; long t = frame.To;
        // The next switch-in to look at per thread. Each one is used once: a thread that moves to another
        // core within the same microsecond would otherwise find the same entry again without end.
        var upper = new Dictionary<int, int>();
        for (int guard = 0; guard < 5000 && t > frame.From; ++guard)
        {
            List<SwitchIn> list; SwitchIn entry = null;
            int last;
            if (frame.Threads.TryGetValue(tid, out list))
                for (int i = upper.TryGetValue(tid, out last) ? last : list.Count - 1; i >= 0; --i)
                    if (list[i].Time <= t) { entry = list[i]; upper[tid] = i - 1; break; }
            if (entry == null) { Cut(path, frame, frame.From, t, tid, Kind.Unknown, 0, 0, "no scheduling data"); break; }
            if (entry.EndTime < t - 1) { Cut(path, frame, entry.EndTime, t, tid, Kind.Unknown, 0, 0, "not running"); t = entry.EndTime; }
            Cut(path, frame, entry.Time, t, tid, Kind.Run, entry.Cpu, 0, "");
            t = Math.Min(t, entry.Time); if (t <= frame.From) break;
            if (entry.OutTime < 0) { Cut(path, frame, frame.From, t, tid, Kind.Unknown, 0, 0, "new thread"); break; }
            if (entry.OutState != "Waiting")
            {
                Cut(path, frame, entry.OutTime, t, tid, Kind.Preempted, entry.Cpu, entry.Displaced, ""); t = entry.OutTime; continue;
            }
            if (entry.ReadyTime < 0) { Cut(path, frame, entry.OutTime, t, tid, Kind.Unknown, 0, 0, "wait " + entry.Reason); t = entry.OutTime; continue; }
            Cut(path, frame, entry.ReadyTime, t, tid, Kind.WaitForCore, entry.Cpu, entry.Displaced, "");
            t = Math.Min(t, entry.ReadyTime); if (t <= frame.From) break;
            if (entry.ReadyInDpc || entry.ReadyBy == 0 || entry.ReadyBy == tid)
            {
                Cut(path, frame, entry.OutTime, t, tid, Kind.Device, 0, 0, entry.Reason); t = entry.OutTime; continue;
            }
            tid = entry.ReadyBy;
        }
        // The path has to cover the frame; what it does not is said, never left out.
        if (t > frame.From && path.Count > 0 && path[path.Count - 1].From > frame.From) Cut(path, frame, frame.From, path[path.Count - 1].From, tid, Kind.Unknown, 0, 0, "path lost");
        path.Reverse();
        return path;
    }
    static void Cut(List<Segment> path, Frame frame, long from, long to, int tid, Kind kind, int cpu, int other, string detail)
    {
        from = Math.Max(from, frame.From); to = Math.Min(to, frame.To);
        if (to > from) path.Add(new Segment { From = from, To = to, Tid = tid, Kind = kind, Cpu = cpu, Other = other, Detail = detail });
    }

    static string Holder(Segment s) { return s.Other == 0 ? "nobody (moved to another core)" : Info(s.Other).Process; }
    static string Describe(Segment s, int presenter)
    {
        string who = Label(s.Tid, presenter);
        switch (s.Kind)
        {
            case Kind.Run: return who + " runs";
            case Kind.Preempted: return who + " preempted by " + Holder(s);
            case Kind.WaitForCore: return who + " ready, " + (s.Other == 0 ? "idle core wakes up" : "core held by " + Holder(s));
            case Kind.Device: return who + " waits for a timer or device (" + s.Detail + ")";
            default: return who + " unknown (" + s.Detail + ")";
        }
    }
    static Dictionary<string, double> Sum(IEnumerable<KeyValuePair<string, double>> items)
    {
        var sums = new Dictionary<string, double>();
        foreach (var item in items) { double v; sums.TryGetValue(item.Key, out v); sums[item.Key] = v + item.Value; }
        return sums;
    }
    static Dictionary<string, double> PathSums(Frame f) { return Sum(f.Path.Select(s => new KeyValuePair<string, double>(Describe(s, f.Tid), (s.To - s.From) / 1000.0))); }
    static Dictionary<string, double> CpuSums(Frame f)
    {
        return Sum(f.CpuByThread.Select(c => new KeyValuePair<string, double>(Info(c.Key).Process == "?" ? "unknown" : Info(c.Key).Start == "cfx_osd_hook.dll" ? "overlay producer in the game" : Info(c.Key).Process, c.Value / 1000.0)));
    }
    static Dictionary<string, double> InterruptSums(Frame f) { return Sum(f.Interrupts.Select(i => new KeyValuePair<string, double>(i.Image + (i.Dpc ? " DPC" : " interrupt"), (i.To - i.From) / 1000.0))); }
    static Dictionary<string, double> Average(List<Frame> frames, Func<Frame, Dictionary<string, double>> sums, bool perMs)
    {
        return Sum(frames.SelectMany(f => sums(f).Select(s => new KeyValuePair<string, double>(s.Key, s.Value / frames.Count / (perMs ? f.Ms : 1)))));
    }
    static double Get(Dictionary<string, double> d, string key) { double v; return d.TryGetValue(key, out v) ? v : 0; }

    static void Report(List<Frame> frames, double median, TextWriter output)
    {
        List<Frame> normal = frames.Where(f => !f.Hitch).ToList(), hitches = frames.Where(f => f.Hitch).OrderBy(f => f.From).ToList();
        var path = Average(normal, PathSums, false); var cpu = Average(normal, CpuSums, true); var interrupts = Average(normal, InterruptSums, true);
        output.WriteLine();
        output.WriteLine(string.Format(Inv, "What a normal frame consists of ({0} frames, ms):", normal.Count));
        foreach (var p in path.OrderByDescending(p => p.Value).Where(p => p.Value >= .02).Take(12)) output.WriteLine(string.Format(Inv, "  {0,7:F2}  {1}", p.Value, p.Key));

        var causes = new Dictionary<string, List<double>>();
        foreach (Frame f in hitches)
        {
            output.WriteLine();
            output.WriteLine(string.Format(Inv, "Hitch at {0:F3} s: {1:F2} ms ({2:+0.00} ms)", f.From / 1e6, f.Ms, f.Ms - median));
            var excess = PathSums(f).Select(p => new { p.Key, Ms = p.Value, More = p.Value - Get(path, p.Key) }).OrderByDescending(p => p.More).ToList();
            output.WriteLine("  Longer than in a normal frame:");
            foreach (var p in excess.Where(p => p.More >= .1).Take(6)) output.WriteLine(string.Format(Inv, "    {0:+0.00} ms  {1}", p.More, p.Key));
            if (excess.Count > 0) { List<double> l; if (!causes.TryGetValue(excess[0].Key, out l)) causes[excess[0].Key] = l = new List<double>(); l.Add(excess[0].More); }

            output.WriteLine("  Longest parts of the frame, in order:");
            foreach (Segment s in f.Path.OrderByDescending(s => s.To - s.From).Take(8).Where(s => s.To - s.From >= 100).OrderBy(s => s.From))
            {
                string line = string.Format(Inv, "    at {0,6:F2} ms for {1,5:F2} ms  {2}", (s.From - f.From) / 1000.0, (s.To - s.From) / 1000.0, Describe(s, f.Tid));
                if ((s.Kind == Kind.Preempted || s.Kind == Kind.WaitForCore) && s.Other != 0) line += ", core " + s.Cpu + ", thread " + Label(s.Other, f.Tid);
                if (s.Kind == Kind.Run)
                {
                    var modules = f.Samples.Where(x => x.Tid == s.Tid && x.Time >= s.From && x.Time <= s.To).GroupBy(x => x.Image).OrderByDescending(g => g.Count()).Take(3).Select(g => g.Key + " x" + g.Count()).ToArray();
                    if (modules.Length > 0) line += ", in " + string.Join("; ", modules);
                    double stolen = f.Interrupts.Where(i => i.Cpu == s.Cpu && i.To > s.From && i.From < s.To).Sum(i => (Math.Min(i.To, s.To) - Math.Max(i.From, s.From)) / 1000.0);
                    if (stolen >= .05) line += string.Format(Inv, ", {0:F2} ms of it interrupts and DPCs", stolen);
                }
                output.WriteLine(line);
            }
            WriteMore("  More CPU time than usual:", CpuSums(f), cpu, f.Ms, .3, output);
            WriteMore("  More interrupts and DPCs than usual:", InterruptSums(f), interrupts, f.Ms, .1, output);
            if (f.Faults.Count > 0) output.WriteLine("  Hard page faults: " + f.Faults.Count + ", e.g. " + f.Faults[0]);
        }
        output.WriteLine();
        output.WriteLine("Main cause per hitch:");
        foreach (var c in causes.OrderByDescending(c => c.Value.Count)) output.WriteLine(string.Format(Inv, "  {0}x  {1} (mean {2:+0.00} ms)", c.Value.Count, c.Key, c.Value.Average()));
    }
    static void WriteMore(string title, Dictionary<string, double> values, Dictionary<string, double> usualPerMs, double ms, double limit, TextWriter output)
    {
        var more = values.Select(v => new { v.Key, v.Value, More = v.Value - Get(usualPerMs, v.Key) * ms }).Where(v => v.More >= limit).OrderByDescending(v => v.More).Take(5).ToList();
        if (more.Count == 0) return;
        output.WriteLine(title);
        foreach (var m in more) output.WriteLine(string.Format(Inv, "    {0:+0.00} ms  {1} ({2:F2} ms in this frame)", m.More, m.Key, m.Value));
    }
}
