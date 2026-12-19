using System.Globalization;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using NagaPreview.Models;
using NagaPreview.Services;

// Replays real EVE Gamelogs through CombatLogMonitor and checks every alert against an independent
// classification. Usage: dotnet run -c Release -- detect [N largest logs, default 10] | bench <files> | scenario | intel | modules
static string Cat(string raw)
{
    if (raw.Contains("misses you completely")) return "MISS_YOU";
    if (raw.Contains(" attempt</b>")) {
        if (raw.TrimEnd().EndsWith("you!")) return "TACKLE_ON_YOU";
        if (raw.Contains("<b>you</b>")) return "TACKLE_BY_YOU";
        return "TACKLE_3RD_PARTY";
    }
    if (raw.Contains("energy neutralized")) return raw.Contains("0xffe57f7f") ? "NEUT_IN" : "NEUT_OUT";
    if (raw.Contains("energy drained to")) return "NOS_IN";
    if (raw.Contains("energy drained from")) return "NOS_OUT";
    if (raw.Contains("target locks broken") || raw.Contains("<b>jammed</b>")) return "JAM_IN";
    if (Regex.IsMatch(raw, "(repaired|boosted) by")) return "REP_IN";
    if (Regex.IsMatch(raw, "(repaired|boosted) to")) return "REP_OUT";
    if (raw.Contains("capacitor transmitted")) return "CAP_XFER";
    if (raw.Contains("(combat) <color=0xffcc0000>") && raw.Contains(">from<")) return "IN_DMG";
    if (raw.Contains("(combat) <color=0xff00ffff>")) return "OUT_DMG";
    if (raw.Contains("Your ") && raw.Contains(" misses ")) return "YOU_MISS";
    if (raw.Contains("(combat)")) return "COMBAT_OTHER";
    return "NON_COMBAT";
}
var Expected = new Dictionary<string,string> {
    ["IN_DMG"]="Damage", ["TACKLE_ON_YOU"]="Debuff", ["NEUT_IN"]="Debuff", ["NOS_IN"]="Debuff", ["JAM_IN"]="Debuff",
};

var mode = args.Length > 0 ? args[0] : "detect";
var logDir = Environment.GetEnvironmentVariable("LOGS") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "EVE", "logs", "Gamelogs");
int newest = args.Length > 1 && mode == "detect" && int.TryParse(args[1], out var nn) ? nn : 10;

if (mode == "detect")
{
    var tmp = Path.Combine(Path.GetTempPath(), "nagatest-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(tmp);
    var mon = new CombatLogMonitor { LogDirectory = tmp, DamageSeconds = 60, PointSeconds = 60, CapSeconds = 60, EcmSeconds = 60 };
    var est = new LogTankEstimator();
    var profile = new ShipProfile { Id = "p", ShieldHp = 1e9, ArmorHp = 1e9, HullHp = 1e9 };
#if NEWAPI
    mon.RescanInterval = TimeSpan.Zero;
    mon.OnCombatEvent = (c, e) => est.Consume(c, profile, e);
#else
    mon.OnNewLogLine = (c, l) => est.Consume(c, profile, l);
#endif
    var stats = new SortedDictionary<string, Dictionary<string,int>>();
    int expDmg = 0, expRep = 0; long sw = 0; int polls = 0;
    var chars = new HashSet<string>();
    foreach (var src in new DirectoryInfo(logDir).GetFiles("*_*_*.txt").OrderByDescending(f => f.Length).Take(newest).Select(f => f.FullName).OrderBy(x => x))
    {
        string[] all; try { all = File.ReadAllLines(src, Encoding.UTF8); } catch (IOException) { continue; }
        int hdr = Array.FindIndex(all, 1, l => l.StartsWith("-----")) + 1;
        var character = all.Take(hdr).Select(l => Regex.Match(l, @"Listener:\s*(.+)$")).FirstOrDefault(m => m.Success)?.Groups[1].Value.Trim() ?? "";
        chars.Add(character);
        var dst = Path.Combine(tmp, Path.GetFileName(src));
        File.WriteAllText(dst, string.Join("\r\n", all.Take(hdr)) + "\r\n");
        mon.Poll(); // first sight: header, seek to end
        using var w = new StreamWriter(new FileStream(dst, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { AutoFlush = true };
        foreach (var line in all.Skip(hdr))
        {
            var cat = Cat(line);
            if (cat == "NON_COMBAT" || cat == "OUT_DMG" || cat == "MISS_YOU" || cat == "YOU_MISS") { if (Random.Shared.Next(20) != 0) continue; } // sample bulk lines for speed
            if (cat == "IN_DMG") expDmg++; if (cat == "REP_IN" && !line.Contains("<b>0</b>")) expRep++; // 0-HP reps (target already full) are not counted
            mon.ClearAlerts();
            w.Write(line + "\r\n");
            var t = Stopwatch.GetTimestamp(); mon.Poll(); sw += Stopwatch.GetTimestamp() - t; polls++;
            var got = mon.GetAlert(character).ToString();
            if (!stats.TryGetValue(cat, out var d)) stats[cat] = d = new();
            d[got] = d.GetValueOrDefault(got) + 1;
        }
    }
    Console.WriteLine($"{"category",-18} {"expected",-8} results");
    int ok = 0, bad = 0;
    foreach (var (cat, d) in stats)
    {
        var exp = Expected.GetValueOrDefault(cat, "None");
        int good = d.GetValueOrDefault(exp); ok += good; bad += d.Values.Sum() - good;
        Console.WriteLine($"{cat,-18} {exp,-8} " + string.Join(", ", d.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")) + (good == d.Values.Sum() ? "  OK" : $"  WRONG {d.Values.Sum()-good}/{d.Values.Sum()}"));
    }
    Console.WriteLine($"Alert accuracy: {ok}/{ok+bad} = {100.0*ok/(ok+bad):0.0}%");
    int dmg = 0, rep = 0;
    foreach (var c in chars) { var s = est.Summary(c, profile); var m = Regex.Match(s, @"damage (\d+), repairs (\d+)"); if (m.Success) { dmg += int.Parse(m.Groups[1].Value); rep += int.Parse(m.Groups[2].Value); } }
    Console.WriteLine($"HP estimator: damage events counted {dmg}/{expDmg}, incoming repairs counted {rep}/{expRep}");
    Console.WriteLine($"Avg Poll() with 1 active file: {sw * 1e6 / Stopwatch.Frequency / polls:0.0} us over {polls} polls");
    Directory.Delete(tmp, true);
}
else if (mode == "bench")
{
    // Realistic Gamelogs folder: N historical files + 3 active clients.
    int n = int.Parse(args[1]);
    var tmp = Path.Combine(Path.GetTempPath(), "nagabench-" + n); if (Directory.Exists(tmp)) Directory.Delete(tmp, true); Directory.CreateDirectory(tmp);
    var sample = File.ReadAllText(Directory.GetFiles(logDir, "*.txt").OrderBy(x => x).Last()); // small real file
    var old = DateTime.UtcNow.AddDays(-30);
    for (int i = 0; i < n; i++) { var p = Path.Combine(tmp, $"20261001_{i:000000}_1288855542.txt"); File.WriteAllText(p, sample); File.SetLastWriteTimeUtc(p, old); File.SetCreationTimeUtc(p, old); }
    var active = Enumerable.Range(0, 3).Select(i => Path.Combine(tmp, $"20261122_13000{i}_99{i}.txt")).ToArray();
    foreach (var a in active) File.WriteAllText(a, sample);
    var mon = new CombatLogMonitor { LogDirectory = tmp };
    var t0 = Stopwatch.GetTimestamp(); mon.Poll(); var first = Stopwatch.GetElapsedTime(t0);
    var line = "[ 2026.11.22 13:30:00 ] (combat) <color=0xffcc0000><b>535</b> <color=0x77ffffff><font size=10>from</font> <b><color=0xffffffff>Isotope RT[O.E.G](Svipul)</b><font size=10><color=0x77ffffff> - 280mm Howitzer Artillery II - Hits\r\n";
    const int ticks = 200; long total = 0;
    for (int k = 0; k < ticks; k++)
    {
        File.AppendAllText(active[k % 3], line);
        var t = Stopwatch.GetTimestamp(); mon.Poll(); total += Stopwatch.GetTimestamp() - t;
    }
    var alloc0 = GC.GetAllocatedBytesForCurrentThread();
    for (int k = 0; k < 50; k++) mon.Poll();
    var alloc = (GC.GetAllocatedBytesForCurrentThread() - alloc0) / 50;
    string extra = "";
#if NEWAPI
    mon.RescanInterval = TimeSpan.Zero; var tr = Stopwatch.GetTimestamp(); for (int k = 0; k < 50; k++) mon.Poll();
    var rf = typeof(CombatLogMonitor).GetField("_nextScanAt", BindingFlags.NonPublic|BindingFlags.Instance)!;
    var t9 = Stopwatch.GetTimestamp(); for (int k = 0; k < 50; k++) { rf.SetValue(mon, 0L); mon.Poll(); } 
    extra = $"  forced-rescan+poll={Stopwatch.GetElapsedTime(t9).TotalMilliseconds / 50:0.000} ms" + $"  rescan+poll={Stopwatch.GetElapsedTime(tr).TotalMilliseconds / 50:0.000} ms (every 5 s)  tracked={mon.TrackedFileCount}";
#endif
    Console.WriteLine($"files={n + 3,5}  first poll={first.TotalMilliseconds,8:0.0} ms  steady poll={total * 1000.0 / Stopwatch.Frequency / ticks,7:0.000} ms  alloc/poll={alloc / 1024.0,8:0.0} KB{extra}");
}
else if (mode == "tank")
{
    var mon = new TankStatusMonitor();
    Directory.CreateDirectory(mon.DirectoryPath);
    for (int i = 0; i < 6; i++) File.WriteAllText(Path.Combine(mon.DirectoryPath, $"c{i}.json"), $"{{\"Character\":\"Pilot {i}\",\"Shield\":50,\"Armor\":100,\"Hull\":100,\"TimestampUtc\":\"{DateTime.UtcNow:O}\"}}");
    mon.Poll();
    var alloc0 = GC.GetAllocatedBytesForCurrentThread(); var t = Stopwatch.GetTimestamp();
    for (int k = 0; k < 200; k++) mon.Poll();
    Console.WriteLine($"TankStatusMonitor 6 feeds: {Stopwatch.GetElapsedTime(t).TotalMilliseconds / 200:0.000} ms/poll, {(GC.GetAllocatedBytesForCurrentThread() - alloc0) / 200 / 1024.0:0.0} KB/poll; Pilot 3 => {mon.GetPercentages("Pilot 3", null)}");
}
#if NEWAPI
if (mode == "scenario")
{
    var dir = Path.Combine(Path.GetTempPath(), "nagascen-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
    string Header(string? who) => "------------------------------------------------------------\r\n  Gamelog\r\n" + (who != null ? $"  Listener: {who}\r\n" : "") + "  Session Started: 2026.11.22 13:27:08\r\n------------------------------------------------------------\r\n";
    const string Hit = "[ 2026.11.22 13:30:00 ] (combat) <color=0xffcc0000><b>535</b> <color=0x77ffffff><font size=10>from</font> <b><color=0xffffffff>Isotope RT[O.E.G](Svipul)</b><font size=10><color=0x77ffffff> - 280mm Howitzer Artillery II - Hits\r\n";
    const string Scram = "[ 2026.10.16 23:25:35 ] (combat) <color=0xffffffff><b>Warp scramble attempt</b> <color=0x77ffffff><font size=10>from</font> <color=0xffffffff><b>S0MEB0DY ELSE [N8RTH]&lt;WOMP&gt; (Proteus)'..i..'</b> <color=0x77ffffff><font size=10>to <b><color=0xffffffff></font>you!\r\n";
    // History that must NOT alert: an old session for Alpha already containing a hit.
    var oldAlpha = Path.Combine(dir, "20261121_100000_1.txt"); File.WriteAllText(oldAlpha, Header("Alpha") + Hit);
    var preLogin = Path.Combine(dir, "20261122_132653.txt"); File.WriteAllText(preLogin, Header(null));
    var events = new List<string>();
    var m = new CombatLogMonitor { LogDirectory = dir, RescanInterval = TimeSpan.Zero, DamageSeconds = 60, PointSeconds = 60, CapSeconds = 60, EcmSeconds = 60 };
    m.OnCombatEvent = (c, e) => events.Add($"{c}:{e.Kind}:{e.Label}");
    m.Poll(); m.Poll();
    Console.WriteLine($"1. startup: history ignored -> events={events.Count} alpha={m.GetAlert("Alpha")} (expect 0, None)");
    File.AppendAllText(oldAlpha, Hit); m.Poll();
    Console.WriteLine($"2. new line in existing session -> {string.Join(",", events)} alert={m.GetAlert("Alpha")} (expect Alpha:IncomingDamage, Damage)");
    events.Clear(); Thread.Sleep(1100);
    var newBeta = Path.Combine(dir, "20261122_140000_2.txt");
    File.WriteAllText(newBeta, Header("Beta") + Scram); // created after startup, combat in the very first lines
    m.Poll(); m.Poll();
    Console.WriteLine($"3. client logs in after startup -> {string.Join(",", events)} ewar='{m.GetEwarLabel("Beta")}' (expect Beta:Ewar:SCRAM)");
    events.Clear();
    var newAlpha = Path.Combine(dir, "20261122_150000_1.txt"); File.WriteAllText(newAlpha, Header("Alpha")); m.Poll(); m.Poll();
    File.AppendAllText(oldAlpha, Hit); File.AppendAllText(newAlpha, Hit); m.Poll();
    Console.WriteLine($"4. Alpha relogs -> old session dropped: events={string.Join(",", events)} tracked={m.TrackedFileCount} (expect one Alpha event, tracked=2)");
    events.Clear();
    using (var w = new FileStream(newBeta, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
    { var b = Encoding.UTF8.GetBytes(Hit); w.Write(b, 0, 40); w.Flush(); m.Poll(); w.Write(b, 40, b.Length - 40); w.Flush(); m.Poll(); }
    Console.WriteLine($"5. line split across two writes -> {string.Join(",", events)} (expect Beta:IncomingDamage:DAMAGE once)");
    // 6. Layered rings: each new log line bumps that layer's Sequence (restarts its flash).
    const string Neut = "[ 2026.10.21 01:36:55 ] (combat) <color=0xffe57f7f><b>10 GJ</b><color=0x77ffffff><font size=10> energy neutralized </font><b><color=0xffffffff>Mosquito EV-600-I</b><color=0x77ffffff><font size=10> - Mosquito EV-600-I</font>\r\n";
    m.ClearAlerts(); var fx = new List<ActiveEffect>();
    File.AppendAllText(newBeta, Scram + Neut); m.Poll(); m.GetActiveEffects("Beta", fx);
    var first = string.Join(" ", fx.Select(f => $"{f.Effect}#{f.Sequence}"));
    File.AppendAllText(newBeta, Scram); m.Poll(); m.GetActiveEffects("Beta", fx);
    Console.WriteLine($"6. scram+neut then scram again -> [{first}] then [{string.Join(" ", fx.Select(f => $"{f.Effect}#{f.Sequence}"))}] (expect [Point#1 Cap#1] then [Point#2 Cap#1])");
    // 8. Activity tracking for idle auto-minimize: any new line counts; silent characters have none.
    var before = DateTime.UtcNow.AddSeconds(-1);
    File.AppendAllText(newBeta, "[ 2026.11.23 07:00:00 ] (notify) Some notification\r\n"); m.Poll();
    var betaActivity = m.GetLastActivity("Beta");
    Console.WriteLine($"8. activity: Beta after a (notify) line = {(betaActivity > before ? "recent" : "missing")}, unknown character = {(m.GetLastActivity("Nobody") == null ? "none" : "?")} (expect recent, none)");
    var hold = new CombatLogMonitor();
    Console.WriteLine($"7. default hold seconds: damage {hold.DamageSeconds}, point {hold.PointSeconds}, web {hold.WebSeconds}, cap {hold.CapSeconds}, ecm {hold.EcmSeconds} (expect 4, 15, 15, 15, 15)");
    Directory.Delete(dir, true);
}
#endif

#if NEWAPI
if (mode == "intel")
{
    // 1. Matcher on real intel lines: what each line resolves to.
    var map = EveMap.LoadEmbedded();
    var engine = new IntelEngine(map);
    Console.WriteLine($"map: {map.SystemCount} systems; Jita->Perimeter {map.WithinJumps(map.Find("Jita")!.Value, 1).ContainsKey(map.Find("Perimeter")!.Value)}; Jita->Amarr within 5: {map.WithinJumps(map.Find("Jita")!.Value, 5).ContainsKey(map.Find("Amarr")!.Value)}");
    foreach (var probe in new[] { "ZXB-VC* +6 IronHeads1", "1dq1 neut", "Jita clr", "ZXB-VC despike....clear", "New Caldari gate camp", "https://dscan.info/v/1f83384e6edf", "T5ZI-S*  Blanchard2237  咒逐级*", "1VS 5", "ESS?" })
        Console.WriteLine($"  '{probe}' -> [{string.Join(", ", map.FindSystems(probe).Select(id => map.Name(id)))}]{(EveMap.IsClearReport(probe) ? " (clear)" : "")}");

    // 2. Replay real chat logs through the monitor: Local gives the current system, intel lines alert.
    var chatDir = Environment.GetEnvironmentVariable("CHATLOGS") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "EVE", "logs", "Chatlogs");
    var tmp = Path.Combine(Path.GetTempPath(), "nagaintel-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(tmp);
    var monitor = new ChatLogMonitor { Directory = tmp, RescanInterval = TimeSpan.Zero };
    var messages = new List<ChatMessage>();
    var systemsSeen = new List<string>();
    monitor.OnIntelMessage = m => messages.Add(m);
    monitor.OnSystemChanged = (who, sys) => systemsSeen.Add($"{who}:{sys}");
    var intelFiles = Directory.GetFiles(chatDir, "*Intel*.txt");
    monitor.SetIntelChannels(intelFiles.Select(f => System.Text.RegularExpressions.Regex.Match(Path.GetFileName(f), @"^(.+)_\d{8}_\d{6}").Groups[1].Value).Distinct());
    var local = Directory.GetFiles(chatDir, "Local_*.txt").OrderBy(f => f).Last();
    File.WriteAllBytes(Path.Combine(tmp, Path.GetFileName(local)), File.ReadAllBytes(local));
    monitor.Poll();
    Console.WriteLine($"Local log -> current systems: {string.Join(", ", monitor.CurrentSystems.Select(kv => kv.Key + " in " + kv.Value))} ({systemsSeen.Count} system changes read)");
    // Intel files are copied in as "new" logs (created after watching started) and replayed from the start.
    Thread.Sleep(1100);
    // Written as fresh files (new creation time); each gets its own character id so all are replayed.
    int n = 0;
    foreach (var f in intelFiles)
    {
        var name = System.Text.RegularExpressions.Regex.Replace(Path.GetFileName(f), @"_(\d+)\.txt$", $"_9000{n++}.txt");
        File.WriteAllBytes(Path.Combine(tmp, name), File.ReadAllBytes(f));
    }
    monitor.Poll(); monitor.Poll();
    var byChannel = messages.GroupBy(m => m.Channel).Select(g => $"{g.Key}: {g.Count()}");
    Console.WriteLine($"intel lines read: {messages.Count} ({string.Join(", ", byChannel)}); duplicates across characters suppressed");
    var character = monitor.CurrentSystems.Keys.First();
    foreach (var home in new[] { monitor.CurrentSystems[character], "ZXB-VC", "1DQ1-A", "Jita" })
    {
        var counts = string.Join("  ", Enumerable.Range(0, 6).Select(j =>
            $"{j}j:{messages.Count(m => engine.Evaluate(m, new Dictionary<string, string> { ["me"] = home }, j).Count > 0)}"));
        Console.WriteLine($"  if you sat in {home,-8}: alerts by range  {counts}");
    }
    var sample = messages.Select(m => engine.Evaluate(m, new Dictionary<string, string> { ["me"] = "ZXB-VC" }, 3)).Where(h => h.Count > 0).Take(5);
    foreach (var h in sample) Console.WriteLine($"    e.g. {h[0].ReportedSystem} ({h[0].Jumps}j from ZXB-VC) <- [{h[0].Message.Channel}] {h[0].Message.Sender}: {h[0].Message.Text}");
    // 3. Live append: a new line written after startup is picked up, a clr line is not an alert.
    var liveFile = Directory.GetFiles(tmp, "*Intel*.txt").OrderBy(f => f).Last();
    var enc = new System.Text.UnicodeEncoding(false, false);
    messages.Clear();
    File.AppendAllText(liveFile, "﻿[ 2026.11.23 14:00:00 ] Test Pilot > ZXB-VC*  Hostile Guy nv\r\n﻿[ 2026.11.23 14:00:05 ] Test Pilot > ZXB-VC clr\r\n", enc);
    monitor.Poll();
    Console.WriteLine($"live append: {messages.Count} new lines; alerts for a character in ZXB-VC: {messages.Count(m => engine.Evaluate(m, new Dictionary<string, string> { ["me"] = "ZXB-VC" }, 0).Count > 0)} (expect 2 lines, 1 alert)");
    Directory.Delete(tmp, true);
}
#endif

#if NEWAPI
if (mode == "modules")
{
    // Replays real game logs and reports what the module tracker would light up.
    var catalog = ModuleCatalog.LoadEmbedded();
    Console.WriteLine($"catalogue: {catalog.ItemCount} items in {catalog.Entries.Count(e => e.IsGroup)} groups");
    foreach (var q in new[] { "dark blood armor", "heavy assault launcher", "hobgoblin", "scrambler", "solace" })
        Console.WriteLine($"  search '{q}': {string.Join(" | ", catalog.Search(q, 4))}");
    var outgoing = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    var failures = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    var tracker = new ModuleTracker(catalog);
    var lit = new Dictionary<string, int>();
    foreach (var src in Directory.GetFiles(logDir, "*.txt"))
        foreach (var line in File.ReadLines(src))
        {
            if (CombatLogMonitor.Parse(line) is not { } e) continue;
            if (e.Kind == CombatEventKind.OutgoingModule) outgoing[e.Label] = outgoing.GetValueOrDefault(e.Label) + 1;
            else if (e.Kind == CombatEventKind.ModuleFailure) failures[e.Label] = failures.GetValueOrDefault(e.Label) + 1;
            else continue;
            var keys = e.Kind == CombatEventKind.OutgoingModule ? catalog.ActivatedBy(e.Label) : catalog.FailedBy(e.Label);
            foreach (var k in keys) lit[k] = lit.GetValueOrDefault(k) + 1;
        }
    int known = outgoing.Where(kv => catalog.ActivatedBy(kv.Key).Count > 0).Sum(kv => kv.Value), total = outgoing.Values.Sum();
    Console.WriteLine($"outgoing module lines: {total}; mapped to a catalogue entry: {known} ({100.0 * known / Math.Max(1, total):0.0}%)");
    foreach (var kv in outgoing.Where(kv => catalog.ActivatedBy(kv.Key).Count == 0).OrderByDescending(kv => kv.Value).Take(8))
        Console.WriteLine($"  unmapped: {kv.Key} x{kv.Value}");
    Console.WriteLine($"failure notices: {failures.Values.Sum()}; mapped: {failures.Where(kv => catalog.FailedBy(kv.Key).Count > 0).Sum(kv => kv.Value)}");
    foreach (var name in new[] { "All heavy assault missile launchers", "Heavy Assault Missile Launcher II", "Imperial Navy Praetor", "All combat drones", "Focused Medium Pulse Laser II",
                                 "Medium Solace Scoped Remote Armor Repairer", "All warp scramblers and disruptors", "Multispectrum Shield Hardener II", "Dark Blood Large Armor Repairer" })
    {
        var entry = catalog.Entries.FirstOrDefault(x => x.Name == name);
        Console.WriteLine($"  {name,-45} [{entry?.Kind}] events: {(entry == null ? "-" : lit.GetValueOrDefault(entry.Key).ToString())}");
    }
    // State machine: lit, then warn after going quiet, then back to idle after the warn window.
    var t0 = DateTime.UtcNow;
    var ham = catalog.Entries.First(x => x.Name == "All heavy assault missile launchers");
    var tm = new NagaPreview.Models.TrackedModule { Key = ham.Key, ActiveSeconds = 10, WarnIfInactive = true, WarnSeconds = 15 };
    tracker.Consume("Me", new CombatEvent(CombatEventKind.OutgoingModule, 0, TankLayer.Unknown, "Inferno Rage Heavy Assault Missile"), t0);
    Console.WriteLine($"state: +2s {tracker.GetState("Me", tm, t0.AddSeconds(2))}, +12s {tracker.GetState("Me", tm, t0.AddSeconds(12))}, +16s {tracker.GetState("Me", tm, t0.AddSeconds(16))}, +6min {tracker.GetState("Me", tm, t0.AddMinutes(6))} (expect Active, Idle, Warning, Idle)");
    var rep = catalog.Entries.First(x => x.Name == "Dark Blood Large Armor Repairer");
    var rm = new NagaPreview.Models.TrackedModule { Key = rep.Key, ActiveSeconds = 10 };
    tracker.Consume("Me", CombatLogMonitor.Parse("[ 2026.11.23 10:00:00 ] (notify) Dark Blood Large Armor Repairer requires 400.0 units of charge. The capacitor has only 12.0 units.")!.Value, t0);
    Console.WriteLine($"local rep: +1s {tracker.GetState("Me", rm, t0.AddSeconds(1))}, +30s {tracker.GetState("Me", rm, t0.AddSeconds(30))} (expect Warning, Unknown)");
}
#endif

#if NEWAPI
if (mode == "order")
{
    // Client order (v0.11): learning, sorting, moving, preview place swapping, module view maths.
    int fails = 0;
    void Check(string what, bool ok) { Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}"); if (!ok) fails++; }
    var order = new List<string>();
    Check("learn sorts new names A-Z", ClientOrdering.Learn(order, new[] { "Zed", "alpha", "Mike" }) && string.Join(",", order) == "alpha,Mike,Zed");
    Check("learn ignores known names (any case)", !ClientOrdering.Learn(order, new[] { "ZED", "Alpha" }) && order.Count == 3);
    Check("learn appends newcomers at the end", ClientOrdering.Learn(order, new[] { "Bravo" }) && order[^1] == "Bravo");
    var clients = new List<EveClient>
    {
        new(1, 10, "EVE - Bravo"), new(2, 11, "EVE"), new(3, 12, "EVE - alpha"), new(4, 13, "EVE - Zed"), new(5, 9, "EVE"), new(6, 14, "EVE - Mike")
    };
    var sorted = ClientOrdering.Sort(clients, order);
    Check("sort follows the order, character select last by PID",
        string.Join(",", sorted.Select(c => c.DisplayName + c.ProcessId)) == "alpha12,Mike14,Zed13,Bravo10,EVE9,EVE11");
    var before = order.ToList();
    Check("move Bravo to the top", ClientOrdering.Move(order, "bravo", 0) && string.Join(",", order) == "Bravo,alpha,Mike,Zed");
    Check("move clamps past the end", ClientOrdering.Move(order, "Bravo", 99) && order[^1] == "Bravo");
    Check("move to the same place is a no-op", !ClientOrdering.Move(order, "Bravo", order.Count - 1));
    Check("move unknown name is a no-op", !ClientOrdering.Move(order, "Nobody", 0));
    // Places: alpha (0,0) Mike (1,0) Zed (2,0) Bravo (3,0); Bravo dragged to the top takes (0,0), the rest shift right.
    order = new List<string> { "alpha", "Mike", "Zed", "Bravo" };
    var places = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["alpha"] = 0, ["Mike"] = 1, ["Zed"] = 2, ["Bravo"] = 3 };
    var oldOrder = order.ToList();
    ClientOrdering.Move(order, "Bravo", 0);
    var moved = ClientOrdering.Reassign(oldOrder, order, places);
    Check("drag to top: previews swap places", moved["Bravo"] == 0 && moved["alpha"] == 1 && moved["Mike"] == 2 && moved["Zed"] == 3);
    places.Remove("Mike");   // a character with no saved place keeps none
    var moved2 = ClientOrdering.Reassign(new[] { "Bravo", "alpha", "Mike", "Zed" }, new[] { "Zed", "alpha", "Mike", "Bravo" }, places);
    Check("characters without a place are skipped", !moved2.ContainsKey("Mike") && moved2["Zed"] == 3 && moved2["Bravo"] == 2 && moved2["alpha"] == 0);
    var big = Enumerable.Range(1, 40).Select(i => $"Pilot {i:00}").ToList();
    var bigOrder = new List<string>();
    ClientOrdering.Learn(bigOrder, big);
    ClientOrdering.Move(bigOrder, "Pilot 40", 0);
    var bigSorted = ClientOrdering.Sort(big.Select((n, i) => new EveClient(i + 1, (uint)(100 + i), "EVE - " + n)), bigOrder);
    Check("40 clients: no cap, Pilot 40 first, Pilot 39 last", bigSorted.Count == 40 && bigSorted[0].DisplayName == "Pilot 40" && bigSorted[^1].DisplayName == "Pilot 39");
    var view = new RackView { X = 0.9, Y = -1, Width = 0.5, Height = double.NaN };
    view.Normalize();
    Check("module view area is kept inside the client", view.X == 0.5 && view.Y == 0 && view.Width == 0.5 && view.Height == 0.22);
    var src = DwmHelper.SourceRect(new RackView(), new Native.Size { Width = 2560, Height = 1440 });
    Check($"default area on 2560x1440 = ({src.Left},{src.Top})-({src.Right},{src.Bottom})", src.Left == 896 && src.Top == 1123 && src.Right == 2048 && src.Bottom == 1440);
    // "Show only this area" (v0.12.5): grow the chosen area to the preview's shape, centred, inside the client.
    var screen = new Native.Size { Width = 2560, Height = 1440 };
    var fill = DwmHelper.FillSourceRect(new RackView(), screen, 238.0 / 114.0);
    double fillAspect = (fill.Right - fill.Left) / (double)(fill.Bottom - fill.Top);
    Check($"fill: wide rack area grows taller to the preview shape and stays on screen ({fill.Left},{fill.Top})-({fill.Right},{fill.Bottom})",
        fill.Left == 896 && fill.Right == 2048 && fill.Bottom == 1440 && Math.Abs(fillAspect - 238.0 / 114.0) < 0.01);
    var tall = DwmHelper.FillSourceRect(new RackView { X = 0.45, Y = 0.3, Width = 0.1, Height = 0.4 }, screen, 16.0 / 9.0);
    double tallAspect = (tall.Right - tall.Left) / (double)(tall.Bottom - tall.Top);
    Check($"fill: tall area grows wider, centred ({tall.Left},{tall.Top})-({tall.Right},{tall.Bottom})",
        Math.Abs(tallAspect - 16.0 / 9.0) < 0.01 && tall.Top == 432 && tall.Bottom == 1008 && Math.Abs((tall.Left + tall.Right) / 2.0 - 1280) <= 1);
    var corner = DwmHelper.FillSourceRect(new RackView { X = 0.9, Y = 0.0, Width = 0.1, Height = 0.02 }, screen, 1.0);
    Check($"fill: area in a corner is pushed back inside ({corner.Left},{corner.Top})-({corner.Right},{corner.Bottom})",
        corner.Left >= 0 && corner.Top == 0 && corner.Right == 2560 && corner.Bottom - corner.Top == corner.Right - corner.Left);
    var whole = DwmHelper.FillSourceRect(new RackView { X = 0, Y = 0, Width = 1, Height = 1 }, screen, 4.0);
    Check($"fill: whole screen at a wider shape stays within the client ({whole.Left},{whole.Top})-({whole.Right},{whole.Bottom})",
        whole.Left == 0 && whole.Top >= 0 && whole.Right == 2560 && whole.Bottom <= 1440);
    // "Resize the preview to this area" (v0.13.1): the window takes the area's shape, longest side = preview's longest side.
    var local = new RackView { X = 0.0, Y = 0.1, Width = 181.0 / 2560, Height = 1023.0 / 1440, FillPreview = true, ResizePreview = true };
    double localAspect = local.AspectOn(2560, 1440) ?? 0;
    Check($"resize: Local list area shape = {localAspect:0.000} (181 x 1023 px)", Math.Abs(localAspect - 181.0 / 1023) < 0.001);
    var tallFit = DwmHelper.FitWindowSize(localAspect, Math.Max(480, 270), 2, 22, 1687, 940, 40);
    Check($"resize: Local list at 480x270 preview -> {tallFit} (480 tall, picture ~81 wide)",
        tallFit is { } t1 && t1.Height == 480 && Math.Abs((t1.Width - 2) / (t1.Height - 22) - localAspect) < 0.01);
    var tinyFit = DwmHelper.FitWindowSize(localAspect, Math.Max(240, 145), 2, 22, 1687, 940, 40);
    Check($"resize: very narrow picture stops at 40 px wide -> {tinyFit}", tinyFit is { } t2 && t2.Width == 42 && t2.Height == 240);
    double rackAspect = new RackView().AspectOn(2560, 1440) ?? 0;
    var wideFit = DwmHelper.FitWindowSize(rackAspect, 240, 2, 22, 1687, 940, 40);
    Check($"resize: wide module rack ({rackAspect:0.00}) at 240x145 -> {wideFit} (240 wide, short)",
        wideFit is { } w1 && w1.Width == 240 && w1.Height < 145 && Math.Abs((w1.Width - 2) / (w1.Height - 22) - rackAspect) < 0.05);
    var capped = DwmHelper.FitWindowSize(0.2, 1200, 2, 22, 1687, 940, 40);
    Check($"resize: never taller than the screen -> {capped}", capped is { } c1 && c1.Height <= 940 && c1.Height >= 930);
    Check("resize: nonsense shape is ignored", DwmHelper.FitWindowSize(double.NaN, 240, 2, 22, 1687, 940, 40) == null && DwmHelper.FitWindowSize(0, 240, 2, 22, 1687, 940, 40) == null);
    var copy = local.Clone(); copy.AreaAspect = localAspect;
    var bad = new RackView { AreaAspect = double.PositiveInfinity }; bad.Normalize();
    Check("resize: setting survives Clone, bad saved shape is cleared", copy.Clone() is { ResizePreview: true, FillPreview: true } c2 && c2.AreaAspect == localAspect && bad.AreaAspect == 0);
    Console.WriteLine(fails == 0 ? "order tests: all passed" : $"order tests: {fails} FAILED");
}
#endif

#if NEWAPI
if (mode == "deep")
{
    // v0.13 Abyssal / WH alerts: classification, last known-space tracking from a Local log, anchored intel.
    int fails = 0;
    void Check(string what, bool ok) { Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}"); if (!ok) fails++; }
    var map = EveMap.LoadEmbedded();
    var engine = new IntelEngine(map);
    foreach (var (name, want) in new[] { ("Jita", SpaceKind.KnownSpace), ("ZXB-VC", SpaceKind.KnownSpace), ("Turnur", SpaceKind.KnownSpace),
                                         ("J123456", SpaceKind.Wormhole), ("j654321", SpaceKind.Wormhole), ("Thera", map.Find("Thera") != null ? SpaceKind.KnownSpace : SpaceKind.Wormhole),
                                         ("AD123", SpaceKind.Abyssal), ("▲▼◆", SpaceKind.Abyssal) })
        Check($"classify {name} -> {engine.Classify(name)}", engine.Classify(name) == want);

    // A Local log: known space, then into a wormhole and deeper. The last known-space system must stick.
    var tmp = Path.Combine(Path.GetTempPath(), "nagadeep-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(tmp);
    var body = new StringBuilder("\r\n\r\n\n\n        ---------------------------------------------------------------\n\n          Channel ID:      local\n          Channel Name:    Local\n          Listener:        Test Pilot\n          Session started: 2026.11.24 20:00:00\n        ---------------------------------------------------------------\n\n");
    foreach (var (t, sys) in new[] { ("20:00:05", "ZXB-VC"), ("20:01:05", "1DQ1-A"), ("20:02:05", "J123456"), ("20:03:05", "J654321") })
        body.Append($"﻿[ 2026.11.24 {t} ] EVE System > Channel changed to Local : {sys}\r\n");
    File.WriteAllText(Path.Combine(tmp, "Local_20261124_200000_99.txt"), body.ToString(), new UnicodeEncoding(false, true));
    var monitor = new ChatLogMonitor { Directory = tmp, RescanInterval = TimeSpan.Zero, IsKnownSpace = n => map.Find(n) != null };
    monitor.Poll();
    Check($"Local log: now in {monitor.CurrentSystems.GetValueOrDefault("Test Pilot")}, last known space {monitor.LastKnownSpace.GetValueOrDefault("Test Pilot")}",
        monitor.CurrentSystems.GetValueOrDefault("Test Pilot") == "J654321" && monitor.LastKnownSpace.GetValueOrDefault("Test Pilot") == "1DQ1-A");

    var anchor = "1DQ1-A";
    var origin = map.Find(anchor)!.Value;
    var oneJump = map.WithinJumps(origin, 1).First(p => p.Value == 1).Key;
    var far = map.Find("Jita")!.Value;
    ChatMessage Msg(string text) => new("I. Test Intel", "Test Pilot", "", "Scout", text);
    var wh = new[] { new IntelOrigin("Test Pilot", anchor, 1, SpaceKind.Wormhole, "J654321", MatchVia: true) };
    var h0 = engine.Evaluate(Msg($"{anchor} +2 neut"), wh);
    Check("report in the entry system alerts (0 jumps, wormhole, via J654321)", h0.Count == 1 && h0[0].Jumps == 0 && h0[0].Kind == SpaceKind.Wormhole && h0[0].Via == "J654321");
    var h1 = engine.Evaluate(Msg($"{map.Name(oneJump)} red"), wh);
    Check($"report 1 jump from the entry system ({map.Name(oneJump)}) alerts at 1 jump", h1.Count == 1 && h1[0].Jumps == 1);
    Check("report far away (Jita) does not alert", engine.Evaluate(Msg("Jita gate camp"), wh).Count == 0);
    var hv = engine.Evaluate(Msg("J654321* hostile Loki on scan"), wh);
    Check("report naming the wormhole you're in alerts", hv.Count == 1 && hv[0].ReportedSystem == "J654321" && hv[0].Jumps == 0);
    Check("J6543210 is not the same wormhole", engine.Evaluate(Msg("J6543210 hostile"), wh).Count == 0);
    Check("clear reports never alert", engine.Evaluate(Msg($"{anchor} clr"), wh).Count == 0);
    var zero = new[] { new IntelOrigin("Test Pilot", anchor, 0, SpaceKind.Abyssal, "▲▼") };
    Check("abyssal at 0 jumps: entry system only", engine.Evaluate(Msg($"{anchor} neut"), zero).Count == 1 && engine.Evaluate(Msg($"{map.Name(oneJump)} neut"), zero).Count == 0);
    Check("old call (known space, current system) still works", engine.Evaluate(Msg($"{anchor} neut"), new Dictionary<string, string> { ["me"] = anchor }, 1).Count == 1);
    Console.WriteLine(fails == 0 ? "deep tests: all passed" : $"deep tests: {fails} FAILED");
}

if (mode == "killboard")
{
    // v0.14 Killboard intel: pacing (1 request/s, 6 s after a 404), pauses, gap/backlog skips, 15-minute
    // deletion, parsing and range matching. Runs on a simulated clock: no network.
    int fails = 0;
    void Check(string what, bool ok) { Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}"); if (!ok) fails++; }
    var t0 = new DateTime(2026, 12, 5, 18, 0, 0, DateTimeKind.Utc);
    string KillJson(long id, int system, DateTime time, int ship = 22456, bool npc = false, int attackers = 3, double value = 45_200_000) =>
        "{\"killmail_id\":" + id + ",\"hash\":\"abc\",\"esi\":{\"killmail_id\":" + id + ",\"attackers\":[{\"character_id\":1,\"final_blow\":true}],\"killmail_time\":\"" +
        time.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) + "\",\"solar_system_id\":" + system + ",\"victim\":{\"ship_type_id\":" + ship +
        ",\"position\":{\"x\":1,\"y\":2,\"z\":3}}},\"zkb\":{\"locationID\":1,\"totalValue\":" + value.ToString(CultureInfo.InvariantCulture) + ",\"npc\":" + (npc ? "true" : "false") +
        ",\"solo\":false,\"attackerCount\":" + attackers + ",\"labels\":[\"pvp\"]},\"uploaded_at\":1796229006,\"sequence_id\":" + id + "}";
    FetchResult Seq(long n) => new(200, "{\"sequence\":" + n + "}");
    FetchResult NotFound() => new(404, null);

    // Runs the real download loop against a script until it has made maxRequests requests.
    (List<(DateTime At, string File, int Status)> Log, KillboardFeed Feed, Func<DateTime> Now, Action<DateTime> SetNow)
        Run(Func<string, DateTime, FetchResult> script, int maxRequests)
    {
        var now = t0;
        var log = new List<(DateTime, string, int)>();
        var cts = new CancellationTokenSource();
        var feed = new KillboardFeed(
            fetch: (url, token) =>
            {
                var file = url[KillboardFeed.BaseUrl.Length..];
                var r = script(file, now);
                log.Add((now, file, r.Status));
                if (log.Count >= maxRequests) cts.Cancel();
                return Task.FromResult(r);
            },
            delay: (span, token) => { token.ThrowIfCancellationRequested(); now += span; return Task.CompletedTask; },
            now: () => now);
        feed.RunAsync(cts.Token).GetAwaiter().GetResult();
        return (log, feed, () => now, v => now = v);
    }

    bool Paced(List<(DateTime At, string File, int Status)> log, out string worst)
    {
        double minGap = double.MaxValue, minAfter404 = double.MaxValue;
        for (int i = 1; i < log.Count; i++)
        {
            var gap = (log[i].At - log[i - 1].At).TotalSeconds;
            minGap = Math.Min(minGap, gap);
            if (log[i - 1].Status == 404) minAfter404 = Math.Min(minAfter404, gap);
        }
        worst = $"closest requests {minGap:0.0} s apart, {(minAfter404 == double.MaxValue ? "no 404s" : $"{minAfter404:0.0} s after a 404")}";
        return minGap >= 1.0 && (minAfter404 == double.MaxValue || minAfter404 >= 6.0);
    }

    // 1) Normal running: newest kill, then "no new kill yet" (404) a few times, then new kills.
    int calls1001 = 0;
    var run1 = Run((file, now) => file switch
    {
        "sequence.json" => Seq(1000),
        "1000.json" => new FetchResult(200, KillJson(1000, 30000142, now)),
        "1001.json" => ++calls1001 < 3 ? NotFound() : new FetchResult(200, KillJson(1001, 30000144, now)),
        _ => NotFound()
    }, 14);
    Check($"pacing: {run1.Log.Count} requests; " + (Paced(run1.Log, out var w1) ? w1 : "TOO FAST: " + w1), Paced(run1.Log, out _));
    Check("starts at the newest kill (no backlog download)", run1.Log[0].File == "sequence.json" && run1.Log[1].File == "1000.json");
    var span1 = (run1.Log[^1].At - run1.Log[0].At).TotalSeconds;
    Check($"never more than 1 request a second on average ({run1.Log.Count} in {span1:0} s)", run1.Log.Count - 1 <= span1);
    Check($"two kills held ({run1.Feed.Snapshot().KillsHeld})", run1.Feed.Snapshot().KillsHeld == 2);

    // 2) A kill file that never appears while newer ones exist: skipped after 3 misses.
    var run2 = Run((file, now) => file switch
    {
        "sequence.json" => Seq(now == t0 ? 2000 : 2005),   // newer kills exist after the start
        "2000.json" => NotFound(),
        "2001.json" => new FetchResult(200, KillJson(2001, 30000142, now)),
        _ => NotFound()
    }, 8);
    int seqCheck = run2.Log.FindIndex(1, l => l.File == "sequence.json");
    Check($"gap: after 3 misses it checks the newest number, then moves on (skipped {run2.Feed.Snapshot().SkippedBehind})",
        run2.Log.Take(4).Skip(1).All(l => l.File == "2000.json") && seqCheck == 4 && run2.Log.Any(l => l.File == "2001.json") && run2.Feed.Snapshot().SkippedBehind >= 1);
    Check("gap: " + (Paced(run2.Log, out var w2) ? w2 : "TOO FAST: " + w2), Paced(run2.Log, out _));

    // 3) Falling far behind: skips to the newest kill instead of catching up.
    var run3 = Run((file, now) => file == "sequence.json"
        ? Seq(now == t0 ? 5000 : 5000 + 60 + 1000)
        : new FetchResult(200, KillJson(long.Parse(file[..^5]), 30000142, now)), 64);
    int check3 = run3.Log.FindIndex(1, l => l.File == "sequence.json");
    Check($"backlog: after {KillboardFeed.BacklogCheckEvery} downloads it checks, finds 1000 behind and jumps to the newest (skipped {run3.Feed.Snapshot().SkippedBehind})",
        check3 == 1 + KillboardFeed.BacklogCheckEvery && run3.Log[check3 + 1].File == "6060.json" && run3.Feed.Snapshot().SkippedBehind == 1000);
    Check("backlog: " + (Paced(run3.Log, out var w3) ? w3 : "TOO FAST: " + w3), Paced(run3.Log, out _));

    // 4) zKillboard says slow down: Retry-After is honoured; without it 5 min, then 10 min. Network errors: 30 s, then 60 s.
    int asked = 0;
    var run4 = Run((file, now) => file == "sequence.json" ? Seq(7000) : ++asked == 1 ? new FetchResult(429, null, TimeSpan.FromSeconds(120)) : new FetchResult(200, KillJson(7000, 30000142, now)), 3);
    Check($"429 with Retry-After 120 s: waits {(run4.Log[2].At - run4.Log[1].At).TotalSeconds:0} s", (run4.Log[2].At - run4.Log[1].At).TotalSeconds >= 120);
    var run5 = Run((file, now) => file == "sequence.json" ? Seq(8000) : new FetchResult(403, null), 4);
    double p1 = (run5.Log[2].At - run5.Log[1].At).TotalMinutes, p2 = (run5.Log[3].At - run5.Log[2].At).TotalMinutes;
    Check($"403 without Retry-After: pauses {p1:0} min, then {p2:0} min", p1 >= 5 && p2 >= 10);
    var run6 = Run((file, now) => file == "sequence.json" ? Seq(9000) : new FetchResult(0, null, null, "network down"), 4);
    double e1 = (run6.Log[2].At - run6.Log[1].At).TotalSeconds, e2 = (run6.Log[3].At - run6.Log[2].At).TotalSeconds;
    Check($"network errors: waits {e1:0} s, then {e2:0} s", e1 >= 30 && e2 >= 60);
    Check($"while paused the state says so ({run5.Feed.Snapshot().State}: {run5.Feed.Snapshot().Problem})", run5.Feed.Snapshot().State == KillFeedState.Paused);

    // 5) Deletion: every kill goes 15 minutes after it was downloaded; old, NPC and duplicate kills are never kept.
    var run7 = Run((file, now) => file switch
    {
        "sequence.json" => Seq(100),
        "100.json" => new FetchResult(200, KillJson(100, 30000142, now)),
        "101.json" => new FetchResult(200, KillJson(101, 30000142, now - TimeSpan.FromMinutes(20))),   // happened 20 min ago
        "102.json" => new FetchResult(200, KillJson(102, 30000142, now, npc: true)),                  // NPCs killed it
        "103.json" => new FetchResult(200, KillJson(100, 30000142, now)),                             // same kill again
        "104.json" => new FetchResult(200, "{ not json"),
        _ => NotFound()
    }, 7);
    var received = run7.Log.First(l => l.File == "100.json").At;
    Check($"keeps only the fresh, player-made, readable kill once (held {run7.Feed.Snapshot().KillsHeld})", run7.Feed.Snapshot().KillsHeld == 1);
    run7.SetNow(received + TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(1));
    Check("still held 14:59 after download", run7.Feed.Snapshot().KillsHeld == 1);
    run7.SetNow(received + TimeSpan.FromMinutes(15));
    var drained = new List<KillRecord>();
    run7.Feed.DrainFresh(drained);
    Check($"deleted 15:00 after download (held {run7.Feed.Snapshot().KillsHeld}, handed out {drained.Count})", run7.Feed.Snapshot().KillsHeld == 0 && drained.Count == 0);
    var run8 = Run((file, now) => file == "sequence.json" ? Seq(300) : file == "300.json" ? new FetchResult(200, KillJson(300, 30000142, now)) : NotFound(), 3);
    run8.Feed.Stop();
    Check("turning it off deletes everything at once", run8.Feed.Snapshot().KillsHeld == 0 && run8.Feed.Snapshot().State == KillFeedState.Off);

    // 6) Parsing a real-shaped R2Z2 file.
    var k = KillboardFeed.Parse(KillJson(140301903, 30002943, new DateTime(2026, 12, 2, 16, 26, 54, DateTimeKind.Utc), ship: 670, attackers: 1, value: 10000), t0);
    Check($"parse: {k}", k is { KillId: 140301903, SystemId: 30002943, ShipTypeId: 670, Attackers: 1, Npc: false } r && r.Value == 10000 && r.KillTimeUtc == new DateTime(2026, 12, 2, 16, 26, 54, DateTimeKind.Utc) && r.KillTimeUtc.Kind == DateTimeKind.Utc);
    Check("parse: rubbish and missing fields give nothing", KillboardFeed.Parse("[]", t0) == null && KillboardFeed.Parse("{\"killmail_id\":5}", t0) == null && KillboardFeed.Parse("", t0) == null);
    Check("sequence number", KillboardFeed.ParseSequence("{\"sequence\":100822299}") == 100822299 && KillboardFeed.ParseSequence("{}") == null && KillboardFeed.ParseSequence("oops") == null);
    Check($"User-Agent is not blank: {KillboardFeed.UserAgent}", KillboardFeed.UserAgent.StartsWith("NagaPreview/0.14"));

    // 7) Names and range matching.
    var map = EveMap.LoadEmbedded();
    var names = KillboardNames.LoadEmbedded();
    Check($"names: {names.ShipCount} ships, {names.SystemCount} off-map systems; 670={names.Ship(670)}, 22456={names.Ship(22456)}, 31000005={names.System(31000005)}, J100001={names.SystemId("j100001")}",
        names.Ship(670) == "Capsule" && names.Ship(22456) == "Sabre" && names.System(31000005) == "Thera" && names.SystemId("j100001") == 31001753);
    int jita = map.Find("Jita")!.Value, amarr = map.Find("Amarr")!.Value;
    int next = map.WithinJumps(jita, 1).First(p => p.Value == 1).Key;
    KillRecord Kill(int system, int ship = 22456) => new(1, system, t0, t0, ship, 5, 3e7, false);
    var here = new[] { new IntelOrigin("Pilot", "Jita", 1) };
    var m1 = KillboardMatcher.Match(Kill(next), here, map, names);
    Check($"kill 1 jump away ({map.Name(next)}) matches at 1 jump", m1.Count == 1 && m1[0].Jumps == 1 && m1[0].SystemName == map.Name(next) && m1[0].ShipName == "Sabre");
    Check("kill in Amarr (far) doesn't match", KillboardMatcher.Match(Kill(amarr), here, map, names).Count == 0);
    Check("range 0: own system only", KillboardMatcher.Match(Kill(jita), new[] { new IntelOrigin("Pilot", "Jita", 0) }, map, names).Count == 1 &&
                                      KillboardMatcher.Match(Kill(next), new[] { new IntelOrigin("Pilot", "Jita", 0) }, map, names).Count == 0);
    var wh = new[] { new IntelOrigin("Pilot", "Jita", 1, SpaceKind.Wormhole, "J100001", MatchVia: true) };
    var m2 = KillboardMatcher.Match(Kill(31001753), wh, map, names);
    Check("kill in the wormhole you're in matches (0 jumps, your wormhole)", m2.Count == 1 && m2[0].InYourWormhole && m2[0].Jumps == 0);
    var m3 = KillboardMatcher.Match(Kill(next), wh, map, names);
    Check("in a wormhole, kills near the last known-space system match with that as the anchor", m3.Count == 1 && m3[0].Anchor == "Jita" && !m3[0].InYourWormhole);
    Check("another wormhole doesn't match", KillboardMatcher.Match(Kill(31000005), wh, map, names).Count == 0);
    Check("capsule is recognised", KillboardMatcher.Match(Kill(jita, 670), here, map, names)[0].IsCapsule);
    Check($"ISK and age text: {KillboardMatcher.Isk(45_200_000)}, {KillboardMatcher.Isk(1_330_000_000)}, {KillboardMatcher.Age(t0, t0.AddSeconds(50))}, {KillboardMatcher.Age(t0, t0.AddMinutes(3.5))}",
        KillboardMatcher.Isk(45_200_000) == "45.2M ISK" && KillboardMatcher.Isk(1_330_000_000) == "1.33B ISK" && KillboardMatcher.Age(t0, t0.AddSeconds(50)) == "just now" && KillboardMatcher.Age(t0, t0.AddMinutes(3.5)) == "3 min ago");

    // 8) Sound settings.
    var sounds = new Dictionary<string, AlertSoundSetting>(StringComparer.OrdinalIgnoreCase)
    {
        ["intel"] = new() { Choice = "bogus", Volume = 250 },
        ["tank"] = new() { Choice = "custom", CustomFile = null }
    };
    SoundCatalog.Normalize(sounds);
    Check($"sounds: every alert gets one; unknown/missing ones fall back ({sounds["intel"].Choice}, {sounds["tank"].Choice}, {sounds["killboard"].Choice}); volume clamped to {sounds["intel"].Volume}",
        sounds.Count == 3 && sounds["intel"].Choice == "win:hand" && sounds["tank"].Choice == "win:exclamation" && sounds["killboard"].Choice == "builtin:ping" && sounds["intel"].Volume == 100);
    Check($"sound list: {SoundCatalog.Choices.Count(c => SoundCatalog.IsBuiltIn(c.Id))} built-in, {SoundCatalog.Choices.Count(c => SoundCatalog.IsWindows(c.Id))} Windows, custom",
        SoundCatalog.Choices.Count(c => SoundCatalog.IsBuiltIn(c.Id)) == 5 && SoundCatalog.Choices.Any(c => c.Id == SoundCatalog.Custom));
    Console.WriteLine(fails == 0 ? "killboard tests: all passed" : $"killboard tests: {fails} FAILED");
}

if (mode == "stability")
{
    // v0.14.1: crash log (dedupe, size cap, fatal detection, restart limit) and a simulated huge fight through the
    // real CombatLogMonitor: 500 attackers, 200,000 damage lines, EWAR, broken lines, chunks cut mid-line.
    int fails = 0;
    void Check(string what, bool ok) { Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}"); if (!ok) fails++; }
    var tmp = Path.Combine(Path.GetTempPath(), "nagastab-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tmp);
    var clock = new DateTime(2026, 12, 13, 18, 0, 0);
    CrashLog.Folder = Path.Combine(tmp, "data");
    CrashLog.Now = () => clock;

    Exception Boom(string message) { try { throw new ArgumentOutOfRangeException("x", message); } catch (Exception ex) { return ex; } }
    var e1 = Boom("first");
    Check("first error is written", CrashLog.Write("drawing alerts for Pilot", e1));
    Check("the same error again within a minute is not written again", !CrashLog.Write("drawing alerts for Pilot", e1) && !CrashLog.Write("drawing alerts for Pilot", e1));
    clock = clock.AddSeconds(61);
    Check("after a minute it is written again, noting the repeats", CrashLog.Write("drawing alerts for Pilot", e1) && File.ReadAllText(CrashLog.PathName).Contains("2 more time(s)"));
    Check($"caught count {CrashLog.Caught}, last: {CrashLog.LastSummary}", CrashLog.Caught == 4 && CrashLog.LastSummary!.Contains("ArgumentOutOfRangeException"));
    File.AppendAllText(CrashLog.PathName, new string('x', (int)CrashLog.MaxBytes + 10));
    CrashLog.Write("reading a game log line", Boom("second"));
    Check("crash.log never grows past 1 MB (old one kept as crash.old.log)", new FileInfo(CrashLog.PathName).Length < 100_000 && File.Exists(Path.Combine(CrashLog.Folder, "crash.old.log")));
    var render = new InvalidOperationException("UCEERR_RENDERTHREADFAILURE (Exception from HRESULT: 0x88980406)");
    var com = new System.Runtime.InteropServices.COMException("render", unchecked((int)0x88980406));
    Check("graphics-thread failures are recognised as fatal; ordinary errors are not",
        CrashLog.IsFatal(render) && CrashLog.IsFatal(com) && CrashLog.IsFatal(new InvalidOperationException("outer", render)) && !CrashLog.IsFatal(e1) && !CrashLog.IsFatal(new NullReferenceException()));
    Check("automatic restart: 3 allowed in 10 minutes, the 4th refused", CrashLog.TryClaimRestart() && CrashLog.TryClaimRestart() && CrashLog.TryClaimRestart() && !CrashLog.TryClaimRestart());
    clock = clock.AddMinutes(11);
    Check("allowed again 10 minutes later", CrashLog.TryClaimRestart());

    // The parser bug fixed in v0.14.1.
    Check("'Your misses ...' with no weapon no longer throws", CombatLogMonitor.Parse("[ 2026.12.13 18:00:00 ] (combat) Your misses X completely") == null);

    // Huge fight through the real monitor.
    var logs = Path.Combine(tmp, "Gamelogs"); Directory.CreateDirectory(logs);
    var monitor = new CombatLogMonitor { LogDirectory = logs, RescanInterval = TimeSpan.Zero };
    var errors = new List<Exception>();
    monitor.OnLineError = errors.Add;
    long events = 0;
    monitor.OnCombatEvent = (_, _) => events++;
    monitor.Poll();   // initial scan of the empty folder
    var path = Path.Combine(logs, "20261213_180000_99.txt");
    var header = "------------------------------------------------------------\r\n  Gamelog\r\n  Listener: Test Pilot\r\n  Session Started: 2026.12.13 18:00:00\r\n------------------------------------------------------------\r\n";
    var rng = new Random(5);
    string[] names = Enumerable.Range(0, 500).Select(i => i % 7 == 0 ? $"Ærøskøbing Pilot {i} ☆ [ÅÄÖ.]&lt;WÜRST&gt; (Loki)" : $"Hostile Pilot {i} [CORP{i % 30}]&lt;ALLY&gt; (Muninn)'fleet {i}'").ToArray();
    var body = new StringBuilder();
    int damageLines = 0, ewarLines = 0, broken = 0;
    for (int i = 0; i < 200_000; i++)
    {
        var t = $"[ 2026.12.13 18:{(i / 3000) % 60:00}:{(i / 50) % 60:00} ] (combat) ";
        int r = rng.Next(100);
        if (r < 90) { body.Append(t).Append($"<color=0xffcc0000><b>{rng.Next(1, 4000)}</b> <color=0x77ffffff><font size=10>from</font> <b><color=0xffffffff>{names[rng.Next(names.Length)]}</b><font size=10><color=0x77ffffff> - 720mm Howitzer Artillery II - Penetrates\r\n"); damageLines++; }
        else if (r < 95) { body.Append(t).Append($"<color=0xffffffff><b>Warp scramble attempt</b> <color=0x77ffffff><font size=10>from</font> <color=0xffffffff><b>{names[rng.Next(names.Length)]}</b> <color=0x77ffffff><font size=10>to <b><color=0xffffffff></font>you!\r\n"); ewarLines++; }
        else if (r < 98) { body.Append(t).Append($"<color=0xffe57f7f><b>{rng.Next(50, 900)} GJ</b><color=0x77ffffff><font size=10> energy neutralized </font><b><color=0xffffffff>{names[rng.Next(names.Length)]}</b><color=0x77ffffff><font size=10> - Heavy Energy Neutralizer II</font>\r\n"); ewarLines++; }
        else { body.Append(t).Append(rng.Next(3) switch { 0 => "Your misses X completely", 1 => "<<<<b>>", _ => "<color=0xffcc0000><b>" }).Append("\r\n"); broken++; }
    }
    var bytes = Encoding.UTF8.GetBytes(header + body);
    var sw = Stopwatch.StartNew();
    Exception? thrown = null;
    try
    {
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) fs.Write(bytes, 0, Encoding.UTF8.GetByteCount(header));
        int pos = Encoding.UTF8.GetByteCount(header), polls = 0;
        monitor.Poll();
        while (pos < bytes.Length)
        {
            int n = Math.Min(bytes.Length - pos, rng.Next(1, 400_000));   // a poll's worth of log, cut anywhere (mid-line, mid-character)
            using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) fs.Write(bytes, pos, n);
            pos += n; polls++;
            monitor.Poll();
        }
        sw.Stop();
        Console.WriteLine($"  {damageLines + ewarLines + broken:N0} lines ({bytes.Length / 1048576.0:0.0} MB) in {polls} polls: {sw.Elapsed.TotalMilliseconds:0} ms = {(damageLines + ewarLines + broken) / sw.Elapsed.TotalSeconds:N0} lines/s");
    }
    catch (Exception ex) { thrown = ex; }
    Check($"huge fight: nothing thrown{(thrown != null ? " (" + thrown.GetType().Name + ": " + thrown.Message + ")" : "")}", thrown == null);
    Check($"every damage and EWAR line counted ({events:N0} events of {damageLines + ewarLines:N0})", events == damageLines + ewarLines);
    Check($"broken lines ignored without errors ({broken} broken, {errors.Count} errors, {monitor.SkippedLines} skipped)", errors.Count == 0 && monitor.SkippedLines == 0);
    var fx = new List<ActiveEffect>(); monitor.GetActiveEffects("Test Pilot", fx);
    var labels = new List<string>(); monitor.GetEwarLabels("Test Pilot", labels);
    Check($"alerts after the fight: {string.Join(", ", fx.Select(f => f.Effect))}; labels {string.Join(" ", labels)} (one per kind, however many attackers)",
        fx.Any(f => f.Effect == CombatEffect.Damage) && labels.SequenceEqual(new[] { "SCRAM", "NEUT" }));
    Check($"handled in well under a second per 10,000 lines ({sw.Elapsed.TotalMilliseconds / 20:0.0} ms per 10k)", sw.Elapsed.TotalMilliseconds / 20 < 1000);

    // A handler that throws (e.g. the tank estimator) skips that line instead of stopping the reader.
    monitor.OnCombatEvent = (_, e) => { if (e.Amount > 3000) throw new InvalidOperationException("handler failed"); };
    var more = new StringBuilder();
    for (int i = 0; i < 1000; i++) more.Append($"[ 2026.12.13 19:00:00 ] (combat) <color=0xffcc0000><b>{(i % 2 == 0 ? 3500 : 100)}</b> <color=0x77ffffff><font size=10>from</font> <b><color=0xffffffff>X</b><font size=10><color=0x77ffffff> - Gun - Hits\r\n");
    File.AppendAllText(path, more.ToString());
    try { monitor.Poll(); thrown = null; } catch (Exception ex) { thrown = ex; }
    Check($"a failing handler is skipped per line, the reader keeps going ({monitor.SkippedLines} skipped, {errors.Count} reported)", thrown == null && monitor.SkippedLines == 500 && errors.Count == 500);
    try { Directory.Delete(tmp, true); } catch (IOException) { }
    Console.WriteLine(fails == 0 ? "stability tests: all passed" : $"stability tests: {fails} FAILED");
}

if (mode == "logtime")
{
    // Linux port: a log's start time comes from its file name, because Linux file systems often report the last
    // write as the creation time (an old chat log would otherwise look new and replay old intel).
    int fails = 0;
    void Check(string what, bool ok) { Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}"); if (!ok) fails++; }
    var fs = new DateTime(2026, 12, 18, 23, 0, 0, DateTimeKind.Utc);
    Check("game log name", LogFileTime.FromName("20261218_174500_90000001.txt") == new DateTime(2026, 12, 18, 17, 45, 0, DateTimeKind.Utc));
    Check("chat log name with channel", LogFileTime.FromName("I. Ftn Intel_20261201_020304_90000001.txt") == new DateTime(2026, 12, 1, 2, 3, 4, DateTimeKind.Utc));
    Check("channel name with digits in it", LogFileTime.FromName("Corp 12345678_20261201_020304_90000001.txt") == new DateTime(2026, 12, 1, 2, 3, 4, DateTimeKind.Utc));
    Check("pre-login log (no character id)", LogFileTime.FromName("20261218_174500.txt") == new DateTime(2026, 12, 18, 17, 45, 0, DateTimeKind.Utc));
    Check("no date in the name", LogFileTime.FromName("notes.txt") == null);
    Check("impossible date is ignored", LogFileTime.FromName("20261341_996060_1.txt") == null);
    Check("the earlier of name and file system wins", LogFileTime.Created("20261218_174500_1.txt", fs) == new DateTime(2026, 12, 18, 17, 45, 0, DateTimeKind.Utc));
    Check("a real creation time earlier than the name is kept", LogFileTime.Created("20261219_174500_1.txt", fs) == fs);
    Check("no date in the name keeps the file system time", LogFileTime.Created("x.txt", fs) == fs);
    Console.WriteLine(fails == 0 ? "logtime tests: all passed" : $"logtime tests: {fails} FAILED");
}
#endif
