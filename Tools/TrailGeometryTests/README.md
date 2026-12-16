# Trail and refraction regression checks

Build the runtime first, then run this console harness against that build and
your installed RimWorld 1.7 assemblies. It exercises the actual runtime code
through reflection without starting the game or allocating GPU resources.

```powershell
dotnet run --project Tools/TrailGeometryTests -- "<runtime-assemblies>" "<RimWorld-1.7-directory>" "<0Harmony.dll>"
```

Alternatively, set `RIMWORLD_DIR` and `HARMONY_PATH`. The runtime assemblies
default to this repository's `1.7/Assemblies` folder.

The default run also draws open and closed lines in all five texture modes.
It checks UVs against a rectangle with unequal edge lengths, the closing
seam with and without rounded corners, repeated endpoints, two-point loops,
lighting and buffer reuse. Use `--snapshots` as the fourth argument to compare
the older, shared set of supported paths across releases.

Checks cover strip/corner/cap winding for straight and left/right paths,
refraction exclusion from Bloom while retaining the scene pass, layer masks,
and canonical scene-grab texture resolution through material creation, clones,
property copies, Shader changes and additional-pass synchronization.
Particle trail checks also cover lifetime as a fraction of particle starting
lifetime, separate aging of existing/new samples, and expired-point removal.
The actual runtime's empty particle collision/trigger dispatch is warmed and called
10000 times through a cached delegate, requiring zero managed allocation. A nonempty
collision record list is also dispatched and must remain available to the query API.

The harness checks CPU geometry and resource bindings. GPU appearance still
requires an in-game check.

For byte comparisons, run the same Release harness once per runtime in a fresh
process. Use `--bench` instead of `--snapshots` to add timings in A, B, B, A
order. Compare the PARTICLES and STRIPS digests between like modes. Only
`--snapshots` adds independent draws outside a batch, switches the fallback
mesh between layouts, and checks UI and debug capture exclusions.

```powershell
$env:DOTNET_TieredCompilation = '0'
dotnet build Tools/TrailGeometryTests -c Release
dotnet Tools/TrailGeometryTests/bin/Release/net10.0/TrailGeometryTests.dll "<runtime-assemblies>" $env:RIMWORLD_DIR $env:HARMONY_PATH --snapshots
```

Particle samples draw a prefix and a mesh or trail into a real batch and flush
native CPU storage. MEM reports retained numeric renderer buffers, managed page
buffers and native CPU bytes. SWITCH samples those capacities again after
reversing the prefix layout. Strip and line timings end before submission.
Strip snapshots include raw channels, fallback mesh bounds and uploaded bytes.
Each case warms for at least 512 iterations and 150 ms, then requires zero
thread allocations over five timed blocks. Compare block medians and check
repeat variation before interpreting a change.

Use `--hot-check` for the particle dispatch, atlas, Sprite, custom space,
noise, velocity limit, Trigger and camera order fixtures. Compare RENDER and
SIM across the two runtime directories. The mixed fixture runs 48 lab roots
for 320 ticks with one CPU fixture material and counts changes to the final
vertex layout of each renderer between nonempty draws.

For timings use `--hot-reference` with the older runtime and `--hot` with the
candidate. The reference uses the former LINQ camera loop with the same
visitor in place of GPU rendering. Both modes report bytes per operation and
require zero allocations except baseline camera and Trigger code and the
Sprite material refresh. The latter prints the separate property copy and
texture binding allocations. Trigger timing includes clearing events and
processing one particle, with nested dispatch and query/writeback checked
outside the timing loop. Subemitter allocations cover the full Simulate call.

When both runtimes already have the camera visitor, use `--hot` on both.
This includes positive-zero rotation, stretch, horizontal and vertical
billboards. `--hot-check` also verifies rollback after an invalid atlas.
`--bench` includes both constant and varying trail appearance, aging a live
prefix with zero elapsed time, and advancing 128 particles with world-space
trails, size-dependent lifetime and expiry. `--snapshots` also logs the page
capacity after two different warm-ups with identical final inputs.

Use `--detail` with a particle analysis build only. The CPU fixture reuses
the lab's 48-root mixed and four-root trail configurations. It warms each
for 360 fixed ticks and samples 620 ticks at 60 Hz. Each DETAIL line contains
the lab snapshot as JSON. Scope timings include instrumentation and are
only for locating work. Compare release costs in separate processes.

Use `--math` to compare VECTORS and MATHRESULT hashes across two runtimes
and time blocks of 1024 vectors. It checks normalization bit patterns for
edge cases and random inputs, including signed zero, nonfinite values and
the threshold. Runtimes with the folded gradient index must also print
`PASS 16777216 gradient indices`. Each low-24-bit input is checked with
both all-zero and all-one upper bytes. Use `--focus` for just the prepared
quad layouts and three noise qualities during tuning. Compare FOCUS hashes
between separate processes as with the full runs.
