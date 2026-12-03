# Veyra City: a 10-minute test on your laptop

For the RTX 3050 laptop, after session 2B (T1 to T7, W1 to W3, C1 and C3). Each step says what to press and what to look for.
Note anything that looks wrong, with the step number and roughly where you were.

## Before you start (1 min)

1. Plug in the charger and close other heavy apps (a browser with many tabs, another game).
2. Start the Release build with the frame-rate readout (top left: FPS and milliseconds per frame):

   ```powershell
   & "D:\VeyraCity\Builds\Release\VeyraCity.exe" -veyraOverlay
   ```

3. Main menu: **Settings**.
   - Graphics quality **Medium**, Resolution **1920x1080**, V-Sync **Off**.
   - With V-Sync on, the game is capped at your screen's 144 Hz. Off shows the real frame rate.
4. **Back**, then **Free roam**.

The mouse is hidden while you drive (it aims the turret). **Esc** pauses and brings it back.

## 1. Settings change cleanly (1 min)

- **Do:** Esc → Settings → Graphics quality: try **Low**, **High**, then back to **Medium**.
- **Look for:**
  - One short pause at each change, then a different frame rate.
  - No pink or missing materials.
  - On Medium the picture stays sharp, not blurry. Low is softer: it renders fewer pixels.

## 2. Distant traffic (2 min)

- **Do:** drive on a main road at city speed (**W** throttle, **A / D** steer, **S** brake, **Space** handbrake, **Left Shift** nitro).
  Look 200 to 300 m ahead now and then.
- **Look for:**
  - Far cars sit on the road: none floats above it or sinks into it.
  - About a dozen moving cars around you on Medium, and parked cars at the kerb, never in a lane.
  - Frame rate mostly **60 or more**.

## 3. Westhaven (D5) streets and trees (2 min)

- **Do:** press **M** for the map and **right-click** a street in Westhaven (west side of the city) to set a waypoint.
  Close the map (**M**) and follow the GPS line. On the way, drive slowly (under 30 km/h) into one roadside tree.
- **Look for:**
  - The tree stops the car: no bounce into the air and no driving through it.
  - Street trees evenly spaced, with no bald stretches.
  - Wet or night roads look like dark asphalt, never pale like snow.
- **Optional:** pass through a tunnel (the Kestrel tunnel on the Veyra Ring motorway, R1). It has walls, a ceiling and lights, and no sky or trees inside.

## 4. A fight with hostiles (3 min)

- **Do:**
  1. Esc → **Fight hostiles**, then Resume.
  2. Press **X** for assault form.
  3. Aim the roof turret with the **mouse**, all the way round. Hold **left mouse** (or **F**) to fire.
  4. **T** locks the nearest hostile, **Z / B** switch targets, and **T** again releases the lock.
  5. **C** looks back.
  - Gamepad: right stick aims, **X** fires, **D-pad Down** switches to assault form, **D-pad Left / Right** switch targets.
- **Look for:**
  - Hostile cars come at you from any side and shoot.
  - Hostiles slow for crossing traffic at junctions instead of ploughing through it.
  - Traffic stops behind a stopped or wrecked hostile instead of driving into it.
  - Your shots land where the reticle is, including behind you.
  - The frame rate during the fight stays around 60 or more.
- **Known:**
  - A short stall when a hostile appears or when you respawn (BUG-198).
  - Balance (C3b, your yes): a hostile now takes about 29 hits, 6 to 9 s of locked fire, so one full energy cell no longer kills it.
    Say whether the fights now feel right.

## 5. Tell me (1 min)

- The lowest frame rate you saw in each step, and where.
- Any freeze longer than a blink, and what had just happened.
- Anything floating, sinking, see-through or pink.
- How the fights felt: too easy, about right, or too hard.
