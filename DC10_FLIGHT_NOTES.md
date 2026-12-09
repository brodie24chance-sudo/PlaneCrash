# How the DC-10 flies

Research notes behind the in-game DC-10. The game model is a **DC-10-30** (centre gear, 50 m span).
The best primary data is for the shorter-ranged **-10**, so weight, thrust and area come from -30
figures and only ratios (lift, drag, stall behaviour) are borrowed from the -10 reports.

## In plain words

- It is **not fly-by-wire**. The pilot moves the surfaces directly (through hydraulics) and sets a
  trim. Left alone it holds a trimmed **speed**, not a flight path: pitch sets speed, power sets
  climb or descent.
- If it is disturbed it rocks slowly up and down (the **phugoid**), about a minute per cycle in
  cruise. With working elevators the pilot damps this without noticing.
- The **slats** on the front of the wing matter enormously. They roughly add 60% to the lift the
  wing can make before it stalls with takeoff flap.
- Two engines hang low under the wings and one sits high in the tail, so power changes push the
  nose around much less than on a twin.

## Numbers

| What | Value | Variant | From |
|---|---|---|---|
| Wing area | 367.7 m2 | -30 | aerospaceweb |
| Wing area / aspect ratio | 358.7 m2 / 6.8 | -10 | NASA CR-166404 |
| Engines | 3 x CF6-50C, 227 kN each | -30 | Wikipedia, aerospaceweb |
| Max landing weight | 182.8 t | -30 | Boeing |
| Approach speed at that weight | 149 kt | -30 | Boeing |
| Average landing weight / approach speed | 136 t / 130 kt | -10 | NASA CR-166404 |
| Approach sink rate | 690 ft/min (3.5 m/s) | -10 | NASA CR-166404 |
| Design-limit touchdown sink | 10 ft/s (3 m/s) | -10 | NASA CR-166404 |
| Best lift/drag, landing flaps | about 7 | -10 | NASA CR-166404 |
| Lift-curve slope, landing flaps | 4.9 per radian | -10 | NASA CR-166404 |
| Pitch inertia at 136 t | 14.9 million kg m2 | -10 | NASA CR-166404 |
| Takeoff at 172 t, flaps 10 | V1 139, VR 145, V2 153 kt | -10 | NTSB AAR-79-17 |
| Rotation rate / liftoff | 1.5 deg/s, 10 deg nose up, about 1,800 m roll | -10 | NTSB AAR-79-17 |
| Stall speed, slats out | 124 kt (172 t, flaps 10) | -10 | NTSB AAR-79-17 |
| Stall speed of a wing that lost its outboard slats | 159 kt | -10 | NTSB AAR-79-17 |

## Controls and hydraulics

- Inboard and outboard ailerons, two-part elevators, two-part rudder.
- Leading-edge slats, inboard and outboard flaps, five spoiler panels per wing, and a movable
  horizontal stabiliser for trim (NTSB AAR-90-06).
- The outboard ailerons are locked in neutral at high speed (Wikipedia, UA232).
- Three separate hydraulic systems, one driven by each engine. There is **no manual backup**.
- Spoiler panels by system: No. 1 drives panels 2 and 4, No. 2 drives 1 and 5, No. 3 drives 3
  (NTSB AAR-79-17).

## The two accidents that show how it behaves

**American 191, Chicago 1979.** The left engine and pylon tore off on takeoff and cut hydraulic
lines. The left outboard slats are held out only by trapped fluid, so the airflow pushed them back
in. That wing now stalled at 159 kt while the other still flew. As the aircraft slowed to the
normal engine-out speed it rolled left at about 4 deg/s, past 90 degrees. The NTSB simulator runs
found that keeping extra speed might have saved it.

**United 232, Sioux City 1989.** The tail engine's fan disc burst and cut all three hydraulic
systems. Every control froze. The aircraft kept trying to turn right and bobbed in the phugoid.
The crew steered and damped it with the two wing engines only, and arrived at 215 kt, sinking
1,620 ft/min, with no flaps.

## How the game model measures up

Measured by `Assets/Game/Editor/Dc10Tests.cs`, run in Unity. Game weight is 160.5 t. Speeds are
indicated airspeed.

| Check | Real aircraft (scaled to 160 t) | Game |
|---|---|---|
| Stall, clean | no figure found | 151 kt |
| Stall, takeoff flap with slats | about 118-120 kt | 120 kt |
| Stall, landing flap | about 107 kt (from approach speed / 1.3) | 105 kt |
| Lift/drag, landing flap | about 7 | 7.8 |
| Lift/drag, clean | about 17 (general figure) | 17.9 |
| Takeoff, flap 10 | rotate 1.5 deg/s, 10 deg, about 1,800 m at 172 t | 1,190 m, 156 kt, 10 deg, up to 4.9 deg/s |
| Left engine lost, slowed down | rolled left past 90 deg (AA191) | rolls over when pulled up to slow (began about 168 kt); stays upright held at 170-190 kt |
| Tail engine lost | frozen controls, steered with throttles (UA232) | same, turns slowly right, holds about 250-265 kt |
| Landing flown with on/off keys | | 3.4 m/s touchdown at 135 kt, nothing broken |
| Hard touchdown, 8 m/s | | tears off the main and centre gear |

## Flying it

- The trim follows a held key. If it keeps raising the nose after takeoff, tap **S** to trim down,
  or ease the throttle back: it is light here and climbs steeply on full power.
- With the hydraulics gone, **Q / E** turn it and the throttle makes it climb or sink. The stick
  does nothing.
- After losing a wing engine with flaps out, keep above 180 kt and pitch gently. The STALL warning
  comes on at about 170 kt, or earlier if you pull hard.

## Choices of mine, not from a source

These make it playable or fill gaps. Change any of them if you know better.

- Outboard ailerons unlock whenever the slats are out (only "locked at high speed" is sourced).
- Flap steps shown as UP / 10 / 22 / 50. The game has four notches. Full travel takes 11 s and
  the slats stay out until the flaps are up.
- Stalling angles were tuned until the stall speeds matched. A stretch of wing that has lost its
  slats with the flaps down stalls early and all at once, which is what makes the AA191 roll happen.
- Spoilers help with roll, pop up by themselves on touchdown, and Space also applies reverse
  thrust on the ground.
- A keyboard has no trim wheel, so the trim follows a held key, with much more nose-up travel
  than nose-down. The control column takes about half a second to reach full travel.
- While the flaps are moving and the stick is free, the nose is trimmed to hold the flight path.
- A light damper calms the phugoid while the hydraulics work, and the ailerons hold the bank
  you leave it in.
- When the hydraulics go, the elevator freezes at the trim it had plus a little extra, to make up
  for the missing tail weight.
- The gear breaks off between 5 and 8 m/s of sink (the real design limit is 3 m/s).
- Clean best lift/drag of about 17, engine spool time of about 6 s and the thrust fall-off with
  speed are general jet-transport knowledge, not DC-10 test data.

## Not found

Control surface travel angles, V-speeds for the -30, and a measured roll rate. The FAA lessons
pages and code7700 refused automated reading.

## Sources

- [NTSB AAR-79-17, American 191](https://libraryonline.erau.edu/online-full-text/ntsb/aircraft-accident-reports/AAR79-17.pdf)
- [NTSB AAR-90-06, United 232](https://libraryonline.erau.edu/online-full-text/ntsb/aircraft-accident-reports/AAR90-06.pdf)
- [NASA CR-166404, airline landing flare data](https://ntrs.nasa.gov/citations/19830001777)
- [Wikipedia: McDonnell Douglas DC-10](https://en.wikipedia.org/wiki/McDonnell_Douglas_DC-10)
- [Wikipedia: American Airlines Flight 191](https://en.wikipedia.org/wiki/American_Airlines_Flight_191)
- [Wikipedia: United Airlines Flight 232](https://en.wikipedia.org/wiki/United_Airlines_Flight_232)
- [aerospaceweb: DC-10](https://aerospaceweb.org/aircraft/jetliner/dc10)
- [Boeing: approach speeds](https://www.boeing.com/content/dam/boeing/boeingdotcom/commercial/airports/faqs/arcandapproachspeeds.pdf)
