# EVE chat log format and intel matching

Verified against real logs (November 2026). Source: `Documents\EVE\logs\Chatlogs`.

File name: `<Channel name>_YYYYMMDD_HHMMSS_<characterID>.txt`. Channel names can contain spaces, dots and `&`. Encoding is UTF-16LE with BOM. Header lines end in LF, message lines in CRLF, and every message line starts with an extra U+FEFF character.

Header:

```
  Channel ID:      local
  Channel Name:    Local
  Listener:        <character name>
  Session started: 2026.11.23 12:20:48
```

Message line: `[ 2026.11.23 13:45:59 ] Sender Name > text` (timestamps are EVE time, UTC).

- **Current system:** the Local log line `EVE System > Channel changed to Local : ZXB-VC`, written on every jump.
- **Not logged:** Local membership, joins and leaves, standings. "Hostile in local" can therefore only come from intel reports.
- **Intel lines** use full system names, often with `*` from drag-links (`T5ZI-S*`), plus pilot names, ship names and dscan links. `clr` / `clear` marks clear systems.

## Map data

CCP SDE `mapSolarSystems` and `mapSolarSystemJumps` (through the wanderer-industries/wanderer-assets mirror): 5,268 gated systems and 6,991 gates, embedded in the app as `Data/eve-map.txt`.

## Matching

A report counts when a line names a system: full names, drag-link names, multi-word names (`New Caldari`) and the unique first part of null-sec names (`1dq1`, `T5ZI`). Lines with `clr`/`clear` do not alert and links are ignored. A line that several of your characters see in the same channel is handled once.

Replay of 1,378 real intel lines with a character in ZXB-VC: alerts at 0 / 1 / 2 / 3 / 4 / 5 jumps = 8 / 29 / 74 / 114 / 138 / 204.

Code: `Services/ChatLogMonitor.cs`, `EveMap.cs`, `IntelEngine.cs`. Test: `LogReplayTest -- intel`.
