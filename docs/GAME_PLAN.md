# Plane Crash: first playable

Asked for (voice, 7 Dec 2026): a playable Unity game. Terrain. A fully soft-body airliner that crumples,
digs into the ground and tears apart, with wires flapping where it splits. Working engines. Start in the
air with gear up; gear can be lowered, animated.

## Approaches considered
- **A. Node-and-beam soft body all the time (chosen).** Same idea BeamNG uses. Crumpling, bending wings and
  mid-air break-up all come from one system. Cost: the solver has to stay stable in flight.
- B. Rigid body until first impact, then swap to soft. Cheaper, but a visible swap and no flexing in flight.
  Fallback only if A proves unstable.
- C. Rigid pieces joined by breakable joints. Rejected: it does not bend, which is the point of the game.

## How it works
- Physics: own XPBD solver, many small substeps, Burst compiled. Beams yield (stay bent) and snap.
- Plane: the Blender airliner, exported to Unity. Every vertex follows a few nodes; skin tears where nodes part.
- Flight: lift and drag per wing and tail panel, so damage changes how it flies. Simple fly-by-wire.
- Ground: own height field and chunked mesh (not Unity Terrain), with 0.5 m deformation tiles for furrows.
- Gear: wheel nodes on beams whose lengths animate; nose gear folds forward, mains fold inboard.

## Not in this version
Part building/editor, other planes, missions, damage to individual systems, multiplayer.

## Known approximations
Mass, wing area and thrust are A320-like round numbers, not certified data.
