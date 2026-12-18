# EVE game log: combat-line grammar

Verified against real logs (November 2026). Source: `Documents\EVE\logs\Gamelogs`.

File name `YYYYMMDD_HHMMSS_<charId>.txt` is one character session. `YYYYMMDD_HHMMSS.txt` with no `Listener` line is a pre-login log and is ignored. Encoding is UTF-8/ASCII with CRLF. The header is two dashed rules around `Gamelog`, then `Listener: <name>` and `Session Started:`.

Every value is wrapped in `<color=0x..>`, `<b>` and `<font size=10>` markup, and names use `&lt;`/`&gt;` entities. Strip tags before matching. Patterns after stripping (the text after `(combat) `):

| Meaning | Pattern | Raw colour |
|---|---|---|
| Incoming damage | `535 from <attacker> - <weapon> - Hits` (NPCs: `N from X - Hits`) | 0xffcc0000 |
| Outgoing damage | `463 to <target> - <weapon> - Hits` | 0xff00ffff |
| Miss on you / your miss | `X misses you completely - ...` / `Your ... misses X completely` | - |
| Tackle on you | `Warp scramble attempt from X to you!`, `Warp disruption attempt from X to you!` | - |
| Your tackle / third-party | `... attempt from you to X`, `... from A to B` | - |
| ECM on you | `You're jammed by X - module`, `Your target locks broken by X - Burst Jammer II` | - |
| Neut on you | `36 GJ energy neutralized X - module` | 0xffe57f7f (yours: 0xff7fffff) |
| Nos on you / yours | `-12 GJ energy drained to X` / `+12 GJ energy drained from X` | - |
| Incoming reps | `416 remote armor repaired by X`, `300 remote shield boosted by X` (0 = overrep) | 0xffccff66 |
| Outgoing reps / cap | `... repaired to X`, `remote capacitor transmitted to/by` | - |

**Not present in logs:** webs, damps, target painters, tracking/guidance disruptors, local reps, shield regen, the tank layer of incoming damage, and the *end* of any effect.

**Line spacing.** Not every module cycle is logged. Neut/nos lines arrive every ~3-15 s, point/scram lines every ~15-50 s. Effects therefore need a hold window after each line (default 15 s; damage 4 s).

Implemented in `NagaPreview/Services/CombatLogMonitor.cs` (layered alerts: red damage, yellow point/scram, purple web, orange neut/nos, cyan ECM). The regression harness in `LogReplayTest/` reached 100% alert accuracy on about 15,000 replayed events.

## Your own modules (Active Alerts)

Which name the log gives for a module you are running:

- Turrets, smartbombs, drones, fighters: their own name, as the weapon on your hit and miss lines.
- Missile launchers: the **missile** (charge) name, never the launcher. A launcher is matched through the charges it can fire.
- Remote armor/shield/hull reps, cap transfers: `... to <target> - <module>`.
- Your neuts: `... energy neutralized <target> - <module>` (colour 0xff7fffff). Your nos: `+N GJ energy drained from <target> - <module>`.
- Points and scrams: only `Warp scramble/disruption attempt from you to X`, with no module name.

Failure notices are `(notify)` lines that name the module: `X requires N units of charge`, `X has run out of charges`, `External factors are preventing your X from responding`, `... is too far away to use your X on`.

Local armor repairers, shield boosters, hardeners, prop mods, damage controls, webs and similar never log a line while working, so the log can only show them failing.

Replay of the real logs used for testing: 41,689 outgoing module lines, all mapped to a catalogue entry (2,373 items in 72 groups, from EVE static data). 133 failure notices, of which 128 named a catalogue module.
