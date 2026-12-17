# The Windows Direct3D 11 runtime in SCP: Containment Breach

Median FPS rose by 51.2% and p99 frame time fell by 29.8% in the short test. Over ten minutes, p99 fell from 4.337 to 3.308 ms. The median fell faster, so the p99-to-median ratio rose from 1.744 to 2.026. The highest segment median for working set during the ten-minute session was 1,854.1 MiB. Peak private bytes reached 3,091.5 MiB. At least one memory counter increased between consecutive returns to the menu. No measured gameplay frame exceeded 33 ms in the long run.

The baseline is [`53655f5`](https://github.com/marcelo761/blitzcs/commit/53655f5). The updated build is [`d15f3b2`](https://github.com/marcelo761/blitzcs/commit/d15f3b2).

## Three fresh 30-second runs

| Version | FPS | p50 ms | p95 ms | p99 ms | Max ms | p99/p50 | >33 ms | WS MiB | Private MiB |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Original Blitz3D | 140.52 (139.25–156.74) | 7.116 | 9.258 | 11.281 | 42.397 | 1.585 | 3 | 1411.7 | 1470.3 |
| Baseline | 328.18 (318.15–328.94) | 3.047 | 4.331 | 5.282 | 28.143 | 1.681 | 0 | 1429.1 | 2630.9 |
| Updated | 496.23 (483.47–512.93) | 2.015 | 3.009 | 3.707 | 17.416 | 1.826 | 0 | 1422.7 | 2630.6 |

## Ten minutes with three returns to the menu

| Version | FPS | p50 ms | p95 ms | p99 ms | Max ms | p99/p50 | >33 ms | WS MiB | Private MiB |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Original Blitz3D | 182.63 | 5.476 | 7.715 | 9.235 | 55.104 | 1.687 | 12 | 1434.5 | 1498.6 |
| Baseline | 402.07 | 2.487 | 3.668 | 4.337 | 201.226 | 1.744 | 5 | 2441.6 | 3707.5 |
| Updated | 612.52 | 1.633 | 2.655 | 3.308 | 31.208 | 2.026 | 0 | 1854.1 | 3086.3 |

| Version | MiB | Start | Return 1 | Return 2 | Return 3 | Δ 1→2 | Δ 2→3 |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Original Blitz3D | WS | 233.56 | 389.81 | 412.80 | 433.88 | 22.99 | 21.09 |
| Original Blitz3D | Private | 233.78 | 410.18 | 434.17 | 458.57 | 24.00 | 24.39 |
| Baseline | WS | 127.33 | 1466.89 | 2426.30 | 2100.33 | 959.41 | -325.97 |
| Baseline | Private | 207.67 | 1633.00 | 2637.27 | 2349.03 | 1004.27 | -288.23 |
| Updated | WS | 128.06 | 760.79 | 809.39 | 813.71 | 48.60 | 4.32 |
| Updated | Private | 208.73 | 908.48 | 961.78 | 973.43 | 53.30 | 11.65 |

### Each 200-second segment

| Segment | FPS | p50 ms | p95 ms | p99 ms | Max ms | >33 ms | WS MiB | Private MiB |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Original Blitz3D 1 | 183.70 | 5.444 | 7.731 | 9.391 | 55.104 | 9 | 1411.0 | 1472.7 |
| Original Blitz3D 2 | 182.03 | 5.494 | 7.663 | 9.137 | 49.079 | 1 | 1423.4 | 1486.7 |
| Original Blitz3D 3 | 182.18 | 5.489 | 7.751 | 9.196 | 53.465 | 2 | 1434.5 | 1498.6 |
| Baseline 1 | 414.46 | 2.413 | 3.527 | 4.164 | 38.617 | 2 | 1479.5 | 2699.3 |
| Baseline 2 | 401.21 | 2.492 | 3.673 | 4.326 | 201.226 | 2 | 2441.6 | 3707.5 |
| Baseline 3 | 390.02 | 2.564 | 3.783 | 4.476 | 34.001 | 1 | 2194.6 | 3501.8 |
| Updated 1 | 647.19 | 1.545 | 2.550 | 3.179 | 31.208 | 0 | 1511.5 | 2723.4 |
| Updated 2 | 613.20 | 1.631 | 2.637 | 3.283 | 28.807 | 0 | 1799.4 | 3024.8 |
| Updated 3 | 580.55 | 1.722 | 2.763 | 3.430 | 28.803 | 0 | 1854.1 | 3086.3 |

### Frame spikes around the audio event

These are the longest frames between seconds 60 and 62 of each 200-second segment, in milliseconds. The same time window can contain unrelated work. Only the separate traces identify a call stack.

| Build | First | Second | Third | Median of maxima |
| --- | ---: | ---: | ---: | ---: |
| Original Blitz3D | 51.636 | 49.079 | 53.465 | 51.636 |
| Baseline | 34.528 | 34.919 | 34.001 | 34.528 |
| Updated | 31.208 | 28.807 | 28.803 | 28.807 |

### Peak process memory and slow frames

| Version | Peak WS MiB | Peak private MiB | Frames | >2× p50 |
| --- | ---: | ---: | ---: | ---: |
| Original Blitz3D / 30 s | 1422.5 | 1479.5 | 12858 | 28 |
| Baseline / 30 s | 1509.4 | 2737.5 | 28155 | 118 |
| Updated / 30 s | 1432.8 | 2639.0 | 42467 | 236 |
| Original Blitz3D / 600 s | 1438.7 | 1502.2 | 106481 | 176 |
| Baseline / 600 s | 2489.6 | 3757.4 | 229700 | 774 |
| Updated / 600 s | 1857.5 | 3091.5 | 341155 | 3760 |

## Measurement method

The three builds ran locally on Windows 11 Pro x64 (10.0.26300), an Intel Core i5-10400F, 24 GiB RAM and a Radeon RX 6600 with driver 32.0.21045.29003. The desktop was 1920×1080 at 59 Hz. Tests used .NET SDK 10.0.405 and windowed 1280×720 output. The original Blitz3D executable used the same assets.

SCP: Containment Breach 1.3.11 ran on Safe with seed `93uq2s`, the intro and VSync disabled and the in-game volumes at zero. SDL3 and Godot used dummy audio output. The original executable uses FMOD and has no SDL dummy backend. The same movement sequence held W, moved the camera by 60, 60, −40, −80 and 30 units at 250 ms intervals, then used S for 600 ms. Input was adapted to the mouse API of each host. A focus loss during the run invalidated the sample. Seed and difficulty were checked against images of the reference UI.

Each short test started a new process, played for 30 seconds, then returned to the menu. Each long test played three 200-second segments in a single process and returned to the menu after each segment. No loading, menu or diagnostic frames enter gameplay scores.

PresentMon 2.6.1 recorded `msBetweenPresents` for the game PID. Only complete intervals inside a gameplay window count. This measures application presents including ones the compositor drops. Runs require one swap chain, no reported event loss, consistent QPC timestamps and full coverage. FPS is 1,000 divided by the median interval in ms. The short table uses the median of three runs per metric, the FPS range, the largest maximum and the total count over 33 ms. The long test pools all gameplay frames. The p99/p50 column uses the measured ratios before rounding.

WS is process working set. Private bytes measure private committed memory. They overlap. Each gameplay segment uses its median memory sample. The long table reports the highest of the three segment medians. Menu samples exclude the first four seconds after each return. The peak table uses the single largest gameplay sample. Individual timings depend on CPU scheduling, driver state and the game events triggered on this route.

The Windows x64 GUI build used the Direct3D 11 runtime with the SCP compatibility catalog, SDL3 and libsndfile. The test compiled the original BASIC sources without game-specific edits.

## Changes measured separately

Each row compares one patch with its control, using three runs per side. Short tests last 30 seconds unless a row states otherwise. Later experiments share a control and change one compiled component at a time. The ranges show run-to-run variation. The p99 and memory columns show before → after. Adding the differences between rows would overstate the result.

| Commit | Change | FPS before | FPS after | p99 ms | WS MiB | Private MiB |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| [`1c97a47`](https://github.com/marcelo761/blitzcs/commit/1c97a471d2dc75515a8faf4589d689c6fdb18a15) | Traverse ordered roots for visible entities | 328.18 (318.15–328.94) | 466.81 (446.23–470.99) | 5.282 → 3.825 | 1429.1 → 1423.4 | 2630.9 → 2630.4 |
| [`96af5c2`](https://github.com/marcelo761/blitzcs/commit/96af5c210e4ca4040883ad89c530ac21f6842d33) | Decode into the final PCM buffer and check once, 74 s | 480.77 (446.23–509.62) | 510.28 (499.65–512.24) | 3.810 → 3.662 | 1387.9 → 1438.1 | 2609.0 → 2651.4 |
| [`581170e`](https://github.com/marcelo761/blitzcs/commit/581170eeb7b21e5b2e0f18b6567a3d26fd9f4647) | Direct channel updates without closures | 452.40 (441.74–460.01) | 463.64 (447.20–475.30) | 3.837 → 3.836 | 1431.4 → 1455.1 | 2636.2 → 2670.6 |
| [`8936a6b`](https://github.com/marcelo761/blitzcs/commit/8936a6b05d8f82e095e3eb4c6fdb68445efb8d50) | Preserve collision lists on repeated Show/Hide | 456.90 (441.66–471.14) | 457.69 (450.45–469.83) | 3.784 → 3.779 | 1438.3 → 1467.8 | 2645.3 → 2686.1 |
| [`72857e8`](https://github.com/marcelo761/blitzcs/commit/72857e8f9aa30ec229154a46849acf6ede06f1ca) | Skip narrow phase for rejected pairs | 456.90 (441.66–471.14) | 458.22 (450.08–466.35) | 3.784 → 3.788 | 1438.3 → 1442.1 | 2645.3 → 2657.2 |
| [`df391f1`](https://github.com/marcelo761/blitzcs/commit/df391f1c39d6fc23a10448eebec5dcd2e523084e) | Reuse sampled animation keys | 456.90 (441.66–471.14) | 470.89 (459.52–479.24) | 3.784 → 3.813 | 1438.3 → 1448.7 | 2645.3 → 2659.6 |

### Level unloads

[Reclaim a large decode cache](https://github.com/marcelo761/blitzcs/commit/d15f3b226e8cc07b6a367e4240e1d58f04bef3c6) at a full entity and texture clear. The path requires at least 4,096 mesh entities, 512 MiB on the managed heap and 48 MiB in the decoded image cache. Dropping only the cache references lets live images keep their buffers. A blocking compaction runs at this transition. Loading the next world can require decoding files again. These costs fall outside the gameplay window.

Three independent processes per version, each with three 30-second plays and returns to the menu. The control and candidate ran in alternating order. FPS combines the three plays in each process. The tables show medians across processes and the worst observed frame.

| Version | FPS | p50 ms | p95 ms | p99 ms | Max ms | p99/p50 | >33 ms | WS MiB | Private MiB |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Control | 439.14 (438.67–441.50) | 2.277 | 3.293 | 3.978 | 25.087 | 1.745 | 0 | 2185.4 | 3427.7 |
| With d15f3b2 | 446.05 (444.05–447.07) | 2.242 | 3.239 | 3.899 | 26.288 | 1.739 | 0 | 1773.9 | 2998.5 |

| Version | MiB | Start | Return 1 | Return 2 | Return 3 | Δ 1→2 | Δ 2→3 |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Control | WS | 126.82 | 1421.72 | 2179.82 | 2490.69 | 758.11 | 310.86 |
| Control | Private | 208.01 | 1587.69 | 2369.57 | 2676.74 | 781.88 | 307.17 |
| With d15f3b2 | WS | 126.92 | 761.82 | 815.48 | 816.89 | 53.66 | 1.41 |
| With d15f3b2 | Private | 209.42 | 911.45 | 970.21 | 977.55 | 58.75 | 7.34 |

### Generated BASIC code

| Commit | Change | FPS before | FPS after | p99 ms | WS MiB | Private MiB |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| [`1c82c75`](https://github.com/marcelo761/blitzcs/commit/1c82c75f481c3f8ba2ad988545f513a3f529d1c1) | Ordinal dispatch for literal string Select | 453.31 (444.98–462.87) | 463.50 (460.85–463.78) | 3.795 → 3.816 | 1399.4 → 1425.9 | 2603.1 → 2634.8 |
| [`ef8697e`](https://github.com/marcelo761/blitzcs/commit/ef8697e24c3cb74450f861fa5190e2f578e0b92f) | Reuse repeated string field labels | 456.90 (441.66–471.14) | 464.11 (445.60–468.68) | 3.784 → 3.739 | 1438.3 → 1455.0 | 2645.3 → 2662.8 |
| [`bac6448`](https://github.com/marcelo761/blitzcs/commit/bac644889fff9180daed75104b88b18abe921c98) | Skip deleted-node bookkeeping in live For Each lists | 456.90 (441.66–471.14) | 466.47 (464.66–481.72) | 3.784 → 3.734 | 1438.3 → 1398.6 | 2645.3 → 2609.2 |

The string dispatch comparison used the ordered-root engine. Later compiler and collision comparisons shared that engine, the two audio changes and literal string dispatch. The compiler also targets Godot. These are the separate short Godot measurements for the same compiler changes.

| Commit | Change | FPS before | FPS after | p99 ms | WS MiB | Private MiB |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| [`1c82c75`](https://github.com/marcelo761/blitzcs/commit/1c82c75f481c3f8ba2ad988545f513a3f529d1c1) | Ordinal dispatch for literal string Select | 246.79 (245.18–252.49) | 246.96 (243.50–247.09) | 6.192 → 6.204 | 1646.8 → 1642.3 | 2901.0 → 2894.8 |
| [`ef8697e`](https://github.com/marcelo761/blitzcs/commit/ef8697e24c3cb74450f861fa5190e2f578e0b92f) | Reuse repeated string field labels | 265.15 (261.27–267.28) | 267.13 (262.02–277.88) | 5.918 → 5.698 | 1585.3 → 1583.6 | 2833.5 → 2831.9 |
| [`bac6448`](https://github.com/marcelo761/blitzcs/commit/bac644889fff9180daed75104b88b18abe921c98) | Skip deleted-node bookkeeping in live For Each lists | 265.15 (261.27–267.28) | 268.98 (266.50–270.98) | 5.918 → 5.943 | 1585.3 → 1581.4 | 2833.5 → 2832.6 |

## Isolated CPU measurements

Medians and ranges of seven paired repetitions on the same machine. The table times a single operation in a repeated workload. These values do not predict a frame rate.

| Operation | Before | After | Check |
| --- | ---: | ---: | ---: |
| Pan and volume on 128 channels, 200,000 pairs | 274.11 (272.08–380.07) ns | 60.67 (60.32–111.18) ns | 240 → 0 B per pair |
| 128 redundant visibility requests per update | 38.383 (35.949–43.875) µs | 18.702 (18.204–25.458) µs | 768 → 0 B per update |
| 12 moving sources, 640 distant targets | 427.462 (427.072–432.424) µs | 341.604 (338.831–344.036) µs | 0 B in both runs |
| Evaluate one MTF2 pose over the full playback range | 25.509 (25.371–26.013) µs | 12.327 (12.303–12.617) µs | Identical pose data |
| Literal string Select, 74 names and one miss, 900,000 dispatches | 126.13 (125.60–317.01) ns | 5.51 (5.31–5.72) ns | 0 B in both runs |
| Same names, 900,000 formatted labels after warm-up | 29.54 (28.56–37.96) ns | 22.80 (22.50–22.95) ns | 53,856,000 → 0 B per batch |
| 40,000 iterations of a 256-object list, per object | 12.96 (8.01–14.08) ns | 6.72 (6.38–6.92) ns | 0 B in both runs |

Local and model matrices and key flags agreed on 12 models. For MTF2 the middle third of the clip went from 21.453 to 18.493 µs. The overload with no clip range slowed from 11.753 to 12.196 µs. On SCP-049 the corresponding times for the full range, middle third and no range were 18.808 → 9.392, 16.374 → 13.499 and 9.142 → 9.187 µs.

The label cache holds at most 512 entries per thread and ignores labels over 256 characters. Arguments still execute in source order. Allocation savings depend on reusing the same immutable strings.

## CPU work behind slow frames

In the initial `BLITZCS_ENGINE_PROFILE` logs, mean frame time was 3.288 ms with 0.753 ms outside the adapter, 0.246 ms in `UpdateWorld`, 1.905 ms in `RenderWorld` and 0.316 ms in presentation. The game thread allocated about 59,371 bytes per frame. Of 21 frames above 6.0942 ms, 16 spent most of their excess time outside the adapter and five in rendering. No garbage collection coincided with these frames.

Walking the existing ordered roots lowered CPU time spent gathering lights from 0.6464 to 0.1033 ms per frame with the same median of four lights. Total `RenderWorld` time fell from 1.9054 to 1.2877 ms. These are averages from 76 and 98 windows of 120 frames. In the second run, nine of the ten remaining spikes were primarily outside the adapter.

A separate 66-second trace on the updated traversal with unload compaction sampled 34,055 game-thread stacks. `RenderWorldCore` appeared in 48.37% including CPU preparation and submission, `UpdateWorld` in about 7.4%, `UpdateNPCs` in 7.30% and `UpdateEvents` in 6.76%. Inclusive samples overlap. Allocation sampling estimated 503.41 MiB of strings, including 256.47 MiB in item updates and 147.61 MiB in event updates including string conversions.

An event around second 61 synchronously loaded audio. Three paired 74-second runs measured the slowest frame in seconds 60–62. Direct decoding lowered its median from 34.57 ms (34.34–35.48) to 29.74 ms (29.13–30.70). The number over 33 ms in that window fell from three to zero. PCM matched byte for byte on 24 clips. The longer event test is separate from both standard scores. A 201 ms outlier in a later segment of the baseline long test had a different timestamp and its cause remains unconfirmed.

### Allocations and event stacks

Both samples cover about 66 seconds of active play and include the audio event. The earlier trace used ordered scene roots and an experimental level unload. The updated trace includes all accepted changes. Stack percentages include waiting. Allocation ticks estimate cumulative MiB. A zero means no matching sample. Rows with an operation in the stack can overlap, including work on other threads. String attribution uses the innermost BASIC function after skipping its string conversion helper.

| Sample | Earlier | Updated |
| --- | ---: | ---: |
| Duration in s | 66.03 | 66.02 |
| BASIC thread samples | 34055 | 33774 |
| UpdateEvents, % | 6.76 | 5.92 |
| UpdateRooms, % | 1.84 | 2.21 |
| UpdateNPCs, % | 7.30 | 5.33 |
| UpdateWorld, % | 7.35 | 4.52 |
| GatherEnabled, % | 0.99 | 0.09 |
| ProcessCollisions, % | 4.63 | 3.90 |
| ForgetCollisionState, % | 1.37 | 1.60 |
| BASIC thread, MiB | 701.33 | 166.65 |
| Strings, MiB | 503.41 | 36.69 |
| Strings attributed to UpdateEvents, MiB | 147.61 | 15.45 |
| Strings attributed to UpdateItems, MiB | 256.47 | 10.87 |
| AudioDecoder.Decode in stack, MiB | 62.95 | 64.50 |
| RebuildCollisionCache in stack, MiB | 10.37 | 1.83 |
| ForgetCollisionState in stack, MiB | 0.30 | 0.20 |
| BB.updateevents in stack, MiB | 184.59 | 55.21 |

## Where memory goes

A separate run of each build recorded the first gameplay segment after a forced collection. These snapshots use different sampling times from the process memory measurements above. CPU pixels, mesh capacity, collision data and PCM are components of the managed heap. Used mesh bytes are part of capacity. The remainder is an estimate by subtraction. The dedicated GPU counter, render targets and texture totals can overlap. A dash means that the provider did not report that value.

| Category in MiB | Baseline | Updated |
| --- | ---: | ---: |
| Live managed heap | 674.32 | 673.12 |
| CPU pixels and decode cache | 95.61 | 95.61 |
| Locked buffers | 0.00 | 0.00 |
| CPU mesh capacity | 240.46 | 240.46 |
| CPU mesh data | 200.59 | 200.59 |
| Collision triangles | 38.18 | 38.18 |
| PCM audio | 9.41 | 8.19 |
| Audio stream buffers | 0.16 | 0.16 |
| Remaining managed data | 290.49 | 290.51 |
| GC committed | 898.47 | 870.68 |
| Heap fragmentation | 153.24 | 135.11 |
| Private bytes outside the GC | 1798.10 | 1797.38 |
| GPU textures | 1085.40 | 1084.26 |
| Identified GPU mesh data | 8.98 | 8.98 |
| Viewport color buffers, minimum | 3.52 | 3.52 |
| Dedicated process GPU memory | 1257.32 | 1256.82 |

| Count | Baseline | Updated |
| --- | ---: | ---: |
| Meshes | 22224 | 22223 |
| Surfaces | 9983 | 9982 |
| Vertex stores | 9983 | 9982 |

Texture bytes on the GPU are estimates from sizes, RGBA8 levels and mipmaps. The decoded texture cache is part of CPU memory. The color buffer figure is a lower bound. A repeated filename is insufficient proof that two mutable textures can share storage.

Image handles can survive a world clear. In a separate three-level Godot diagnostic, the game retained 128, 196 and 264 image handles at consecutive menus. Releasing these automatically could invalidate later BASIC calls. Private bytes also include native commitments and allocator or driver reservations. An increase in this counter alone cannot identify which objects are live.
