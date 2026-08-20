# The first soak — 2026-08-19 16:11 to 2026-08-20 04:11

Twelve hours, all 14 cameras, both tiers. Kept because CLAUDE.md's storage sizing, the trigger
audit's grace period and the Reolink SSRC finding all cite numbers from this run, and a number in
a document that cannot be checked is a number people eventually stop believing.

| File | What it is |
|---|---|
| `samples.csv` | one sample a minute: CPU, working set, private bytes, handles, threads, established TCP connections, GB on disk, file counts, free space |
| `run-summary.log` | the run's own log with the routine per-frame traffic stripped out — every event, verdict, warning and rotation |
| `session-summary.log` | the closing tally: clips, bytes and events per camera, and the trigger audit's final verdicts |

The full log with every motion line is not kept: it is 24,000 lines and 2 MB, and everything in it
that was not routine is in `run-summary.log`.

**What this run established**, all written up in CLAUDE.md under "The soak test":

- Nothing leaks. Memory ended *below* where it started, handles never exceeded the opening 722,
  and TCP connections sat at 37 for twelve hours.
- 189 GB/day measured, against a configured retention that wants 5.4 TB and a disk with 1.7 TB
  free.
- `cam-32` delivered **15.7 million** foreign RTP packets on one twelve-hour session — the Reolink
  stale-session replay is continuous, not a reconnect transient.
- The trigger audit condemned `.21` and `.22` before their sparse detectors had fired, which is
  what raised the grace to 30 minutes and added a withdrawable verdict.
- Five defects, each fixed and committed the same night; the git log for 2026-08-19/20 is the
  account of them.
