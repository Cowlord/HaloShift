# HaloShift 1.7.2.0 — "Remote Cursor"

Patch name: **Remote Cursor**

## Fixed

- **Cursor invisible/frozen over Steam Remote Play** — Mouse movement is now
  injected as absolute positions (`MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK`)
  normalized across the whole virtual desktop, instead of relative-only deltas
  that Remote Play doesn't track.

- **New software cursor overlay** — While Mouse mode is active, a click-through,
  always-on-top arrow follows the real cursor. Because it's a normal composited
  window it appears in the captured stream on the TV, which the hardware cursor
  never did. It subclasses `WM_NCHITTEST` to return `HTTRANSPARENT` and
  re-asserts `WS_EX_TRANSPARENT`, so it can never eat clicks or steal focus.

- **Clicks landing at a stale position** — Every button event now rides in the
  same `SendInput` batch as absolute-position move events carrying the cursor's
  real coordinates, so downstream consumers (Remote Play / Big Picture) resolve
  clicks at the correct spot.

- **Idle position going stale** — When the stick is idle in Mouse mode, the
  cursor now makes a slow, subtle 2px orbit around its resting point, keeping
  the remote-side position continuously synced. Pauses during click-drags and
  stops instantly when the stick moves. Tunable via `WIGGLE_RADIUS` /
  `WIGGLE_STEP_DEG` in `ModeManager.cs`.

## Changed

- **Mode-toggle hold time increased to 2 seconds** — Reduces accidental toggles
  in games (e.g. Ready or Not) that bind actions to holding the View button.
  Was previously ~0.7s despite docs saying 1.5s.

## Notes

- The real cursor on the host still renders normally; on the TV you may see the
  frozen Remote Play cursor sprite alongside the working overlay cursor — this
  is cosmetic only.
