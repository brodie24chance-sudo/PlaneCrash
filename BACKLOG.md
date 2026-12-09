# Queued: do after the DC-10 is finished

The user's request, word for word:

> i want you to make the ui nicer, add a pause menu a failure menu where i cant select parts on the plane and do stuff to them by toggleing "select" mode in the failures menu make it highlight the part add better engine gauges ui please make fan blades rip through the cowling and sometimes in to the fusealge and add a bunch of stuff fix the trees so they actually damage the plan and make the terrian react more to the plane and just make graphics better fix the game all of that make it so landing gear isnt that strong on anything but the runway make it crouple on grass if landed to hard make sure the planes dont wiggle alot renforce alot of the plane make the runway able to be damaged like the terrain add asphalt damage all of that make the vfx way better do this all after your done with the dc 10

## Broken out ("cant select" read as "can select")

- [x] Nicer UI overall
- [x] Pause menu
- [x] Failures menu: a "select" mode toggle, click a part on the plane, it highlights, apply failures to it
- [x] Better engine gauges
- [x] Fan blades rip through the cowling, sometimes into the fuselage; "add a bunch of stuff" (more failure types)
      - J key, or Failures > click an engine: throw a blade, burst the disc, surge, tear off inlet (my extras)
      - about 1 throw in 3 goes into the fuselage; a burst disc on the DC-10 tail engine cuts the hydraulics
      - also happens by itself sometimes (engine struck in flight, or an engine fire burning out)
      - a hit cuts only a few members, so the plane holds together afterwards (tested 10 s in level flight)
- [x] Trees actually damage the plane
      - trunks are solid and snap when overloaded; a wing loses what is outboard of the strike; treetops only drag
      - tree strikes do not use the ground-impact joint limits (those lever a whole wing off for any hit)
- [x] Terrain reacts more to the plane (craters, furrows, wheel ruts on grass)
- [x] Runway can be damaged like the terrain: scrapes, cracks, holes on heavy non-wheel strikes (17 m/s and up)
- [x] Landing gear weaker anywhere but the runway; crumples on grass if landed too hard
      - runway, apron and taxiways count as paved; folding is in `SoftField.cs`
      - grass: survives a touchdown up to about 3 m/s sink, legs fold at about 4, DC-10 legs rip off from there
      - paved results are unchanged
- [x] Planes wiggle less; reinforce much of the airframe
      - flexing dies away between hits; what is left of a damaged plane goes rigid again
      - wind no longer strips the whole airframe after one part breaks off
      - breaking strengths in crashes were NOT raised (the user wanted rough crashes to break up)
- [x] VFX, first pass: paler dust, fewer black clods, darker debris, bigger tank fireball, longer engine-fire smoke
      - compare shots with `PlaneCrash.EditorTools.VfxShots.Run("Captures/x")` in Play mode
      - fixed an error on stopping Play, and DC-10 white skin breaking off as charred scraps
- [x] VFX, second pass: flames are one tongue (stretched `Jets` system), smoke trail joins up, 22 volumes
- [x] Ground and trees: grass tufts near the ground (`GrassView`, Burst), dry/lush patches, no mowing stripes,
      three kinds of tree with ragged crowns and a plainer far version
      - frame cost about unchanged (`VfxShots.Measure`, `Captures/perf_before` vs `perf_after2`); grass up to 2 ms
        when the camera moves fast. Tree contact (`Brush`) is only 0.1 ms, so it was left alone.
      - crashes still run at roughly 25-30 fps in the editor; the effects/grass/trees are a small part of that
      - from far off the smoke trail can still be seen to be made of puffs
      - all `PlaneCrash/*` shaders are now in Always Included (they are found by name, so a build needs this)

## Next (asked 2026-12-08): model and add the de Havilland Comet and the DC-8

Pictures sent: Comet 1 prototype G-ALVG (bare metal, square windows, four engines buried in the wing roots) and
DC-8s (Delta series; NASA DC-8-72 with four big turbofans). My picks: Comet 1 and the NASA DC-8-72.

- [x] Both modelled (`build_dc8.py`, `build_comet.py`, shared `jetkit.py`; export with `export_jet.py` while that
      plane's .blend is open) and flying (`Dc8.cs`, `Comet.cs`). N cycles Airliner, DC-10, DC-8, Comet.
      - Tested: stand, take-off, cruise, landing, crashes, every failure button. Airliner and DC-10 crash results
        unchanged.
      - Comet: held nose-high early it will not leave the ground cleanly (stall + choked intakes, as at Rome 1952).
        Its fuselage break strengths are lower than the others so rough crashes break it.
      - Flight figures are tuned by feel from published numbers, not validated like the DC-10 notes.

## Done: the DC-9 (asked 2026-12-08, "do the dc9 next")

Pictures sent: a DC-9 in white with a red cheatline, red arrow on the fin and "DC-9" on the engine pod (captioned
DC-9-15F), plus TWA, Hawaiian and Delta DC-9s. My pick: short DC-9-10 series in the red-stripe colours of the top
picture. Two rear-mounted engines and a T-tail, which no plane in the game had.

- [x] Modelled (`build_dc9.py`, `dc9.blend`, export with `export_jet.py`) and flying (`Dc9.cs`). N cycles to it after
      the Comet.
      - New in `Jet.cs`: `tee` (tailplane on the fin; it leaves with the fin) and `aft` engines (on the rear fuselage;
        they flame out if the fuselage breaks just ahead of them). Only one fuselage break fits behind the wing.
      - Tested: stand, take-off (keys and stick), cruise, landing, crashes, every engine failure, tearing off fin,
        tailplane, wing and both fuselage halves. Airliner, DC-10, DC-8 and Comet results unchanged (`Gate.Run`).
      - A flat belly arrival, even at about 10 m/s, leaves it whole (the DC-8 does the same); a nose-down one breaks it.
      - Flight figures are tuned by feel from published numbers. Not tried in a built player.

## Known leftovers

- Engine rip-off (K): checked by eye on the DC-10, not on the airliner.
- A whole torn-off wing hitting the ground still breaks some structure on the flying plane (no explosion). Cause not found.
- Airliner: the retracted-wheel drag and the phantom push are fixed, so it now flies about 7 m/s faster at the
  same throttle (half throttle 138 m/s, full 161).

- Menus (done): select mode turns on when the failures panel opens. Gamepad Start opens the pause menu (it used to
  switch planes). Engine N1 / EGT / fuel flow / vibration are estimates from throttle and damage, not simulated.
  Airliner slat failures are visual only.
- A wing break at 240 kt now takes just that wing; above about 300 kt more still comes apart.
- 2x screenshots (ScreenCapture superSize) drop the part highlight; use 1x.

## Revamp (asked 2026-12-08, branch feature/revamp)

The user's issues: N was the only way to change plane (cycling), you start mid-flight, and the UI looked primitive.

- [x] Start menu (`Lobby.cs`): aircraft cards with pictures, details and comparison bars, start position
      (Runway / Final approach / In flight), volume, Fly. The chosen aircraft waits on the runway behind it.
      - Pictures are photographs of each aircraft on the runway in `Resources/UI/Planes`. Retake them after a model
        change: launch a build with `-portraits <folder>` and copy the PNGs in. (An off-screen camera rendering
        live came out black in the built player, so this is done once instead.)
      - Arrows / A D choose, Enter flies; gamepad d-pad and A.
      - Pause menu "Change aircraft" goes back to it. N still cycles, R restarts at the chosen start position.
- [x] Runway start: standing at the south end (z -1400), idle, take-off flap, brakes held in the menu.
      Final approach: 3 degree slope, gear down, flap 2, 76 m/s.
- [x] New look (`Ui.cs`, `Hud.cs`): Inter and Roboto Mono (copied from the Unity install, licences beside them),
      frosted panels with soft shadows, artificial horizon, heading tape, redrawn engine dials, master-warning bars,
      full-screen pause menu.
- `ShotTour.cs`: launch a build with `-shots <folder>` to photograph each screen and log each approach start.
- Fixed: `PlaneCrash/Glass` and `PlaneCrash/Blur` were not in Always Included Shaders, so the helicopter failed to
  build in a built game. Both added.
- Tested in a built player at 1600x900: every aircraft from every start, no exceptions. Hands off on the approach
  the attitude hold flattens out and climbs back after about 12 s; the player is expected to fly it down.
