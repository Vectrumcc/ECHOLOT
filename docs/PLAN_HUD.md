# Plan: the displays belong to the ship and to the helmet

Working document of the branch `cloud/hud`, for the Godot port only. **It is deleted in H6, before the branch goes into `main`.**
Read first: `CLAUDE.md`, `apps/godot/README.md`, the style at the end of `docs/ENGINE.md`, and `docs/CREW.md` for everything with a crew.

## 1. Goal

Today a flat interface lies over the picture, although the cockpit has six working displays. In the cockpit:
- subtitles cover the three middle displays, and prompts lie on the row of buttons above them,
- objective, warnings and Listener are shown twice, flat and on a display,
- the objective on the mission display is small, and its hint is cut to one line (22 units, about 9 px at 1280×720).

Afterwards the pilot reads the ship's displays, and whoever walks outside reads the helmet.

**The rule**
1. *Readings* live on a device: a display of the ship, or the helmet.
2. *What needs an answer now* appears for a moment on the glass (windscreen or visor) and then stays on the device.
3. *Markers* belong to the world and stay exactly on their points.

**Decided by the owner**
- The outside view of the ship and the third person on foot keep the flat displays.
- Touchscreens keep the flat displays.
- Subtitles stay, on the windscreen above the dashboard.
- Order: cockpit displays first. The helmet begins as a small version, whose speed is measured on the slowest computer before it is finished.

**Not part of this:** `apps/web/`, menus, map, logbook, photo mode, new models, flight and story logic.

## 2. What exists

| What | Where |
|---|---|
| Pages of the six displays, no Godot in them | `core/Game/Displays/CockpitPages*.cs`, drawn on `ICanvas` |
| Displays as pictures, one drawn per frame at most | `game/Entities/Ship/CockpitScreens.cs`, `Cockpit.cs`, `CockpitRig.cs` |
| Values for them | `core/Game/ShipTelemetry.cs` |
| Flat displays and who shows them when | `game/Ui/GameUi.cs` (`ShowHud`, `ShowInstruments`, `ShowFilm`), `HudParts.cs`, `Instruments.cs`, `IceParts.cs` |
| Values, places, markers | `core/Ui/Readouts.cs`, `HudLayout.cs`, `Markers.cs`, `IceReadout.cs`, `UiState.cs` |
| Helmet: rim, mist, scratches, golden visor | `game/Render/Post/VisorStage.cs`, `shaders/post/visor.glsl`; values in `Eva` (`HeadLagX/Y`, `VisorFog`, `VisorGold`) |
| Displays of the capsule | `core/Game/Displays/CapsulePages.cs` |

Display numbers: 0 flight, 1 navigation, 2 systems, 3 surface, 4 mission (far left), 5 receiver (box on the dashboard, right).

## 3. Tasks

Every task: tests first, see them fail, build, see them pass, look at the pictures, commit `HUD H1: …`, push.

### H1. Who shows what
1. `Settings`: "Displays / Anzeigen" with "Integrated / Integriert" (default) and "Classic / Klassisch". Written to the file only if it differs from the default, like `Relay`. It gets a `SettingGroup` of its own beside `SettingsPage.Together`, because `Settings_MatchWeb` compares `Groups()` with the browser version. Not offered on a touchscreen.
2. One class in `core/Ui` decides for every display where it goes: flat, on a display of the ship, on the glass, or in the helmet. `GameUi` asks it and has no conditions of its own spread over the file.
3. It answers *flat* for: classic, touch (`Metrics.Touch`), outside view and third person, a picture from a sensor head (`AtHead`), power on board below 1 (start of the story), and a display that cannot be read (4).
4. **A display counts only if it can be read.** With a field of view of 50° or a narrow window the outer displays leave the picture. So the corners of the display are projected for the head at rest, with the present field of view and window. If less than about 90 % of it is in the picture, its contents stay flat. This is calculated when window, setting or seat change, not from the momentary direction of the head, or displays would jump while looking around. Companions on other seats get the same test with their own eye point.
5. Core has no ship model: whether the displays have power comes through `HudSources`, and without that source the answer is *flat*. So existing tests and the test bench stay as they are.
6. **Classic is today's game, exactly.** That includes the pages of the displays: `CockpitPages` keeps the old pages, `DisplayTests` go on comparing them with the goldens, and `Shot` uses them, because `review.sh` compares `cockpit_moon` and `cockpit_orbit` with the browser version.

### H2. The displays of the cockpit
Only in the integrated version. The look stays: B612 Mono, the colours of `CockpitPages.Ink`, thin lines.

| Contents | Goes to | Notes |
|---|---|---|
| Objective and hint | 4 mission | The largest thing on the page. Objective at least 36 units, hint at least 28 and never cut. Keys as small frames, as in the flat version. Date, pulse and time of the light make room and get smaller |
| Notes, entries in the logbook, radio | 4 mission | The last messages, newest first. The text that is being spoken does not have to fit in full, the subtitle has it |
| Warnings | 0 flight | All of them, not only the first. The lamps "caution" and "master" stay as they are |
| Reception, "fading", "noise only", words while placing a post | 5 receiver | `Readouts.Reception` has the texts |
| Cruise: from, to, day, date, distance to go, progress | 1 navigation | A layout of its own during the cruise, with the key for fast forward |
| Ice sample and its note | 3 surface | Only while collecting. Sight and ring around the piece stay in the picture |

- What is new lights up: the display gets a frame in signal orange for about 4 s. No blinking.
- These also appear on the glass for about 5 s when they are new: an objective, a warning, a note of the kind "warn", and a note with a key in it. All other notes go to the display alone. If the head is turned away from the display when they arrive, they appear on the glass too.
- **Lean in:** holding `KeyY` moves the head closer to the displays, so that the whole row fills the picture; the head comes back when it is let go. Only the camera moves: steering, `Flight.Eye`, the net and the bot do not notice, and without the key not a single bit of the view changes. The key stands in the help, outside the lists that `ControlsPage_MatchesWeb` compares. All buttons of a gamepad are taken, so it has none.
- Every objective, hint and note of the story, alone and with a crew, German and English, has to fit. A test goes through all of them with `ListeningCanvas`.

### H3. The windscreen
1. Subtitles and prompts stand above the dashboard. In the recorded picture (62°, 16:9) its edge lies at 60 % of the height and the middle window is about 560 of 1280 px wide at the bottom. The place is calculated from points in the cabin, field of view and window, not written down as a number.
2. The line of a subtitle becomes narrower there. `UiState.PageLength` has to follow when the place changes, not only when the window does, so that no page needs more than two lines. `Ui_SubtitlesFit` covers it.
3. On the glass there are no dark boxes: letters with a halo, at most a very soft shade. They must be readable in front of a sunlit moon and in front of black.
4. Markers and names of planets stay above the dashboard. What lies below it is held at that edge with its arrow, as today at the edge of the picture. They keep clear of subtitle and prompts.
5. If the head is turned so far that the windscreen is gone, subtitle and prompts stand where they are today.
6. Film scenes with black bars, titles, choices and the credits do not change.

### H4. The helmet, small version, and then stop
Only `SuitPart` (air, gas, pressure, temperature) and `SuitRightPart` (way to the ship, gravity, lamp, visor), in first person. They replace the flat ones in the integrated version; everything else on foot stays flat until H5.

1. The parts are drawn into a small transparent `SubViewport` (`Disable3D`), again only when a value has changed. A curved grid of triangles with that texture shows them, in the interface layer, **after** the final pass: sharp at every resolution of the 3D picture, and without influence on the exposure.
2. The grid leans with the helmet: it follows `HeadLagX/Y` in the direction in which `visor.glsl` moves the rim. Mist from the breath softens the lower edge, the golden visor tints. The numbers stay readable all the time, at no less than 70 % of their strength.
3. Low oxygen: the display flickers briefly when the level is reached, at most three times and never faster than three times per second. The number itself never disappears.
4. No new full-screen pass, no allocations per frame.
5. **Make it measurable.** `Perf` switches the interface off (`g.Ui?.Hud(false)`). Add `--displays classic,integrated`, which leaves it on and measures each scene both ways. Without the option `Perf` behaves as today. Scenes for it: `moon`, `station`, `triton`, `cockpit`.
6. **Stop here.** Speed counts on the Intel UHD 620 only. Proposed limit there: at 1280×720 and quality "niedrig" the integrated version may take 0.5 ms more than classic (median). Above 1 ms another way has to be found. The owner measures and orders H5 and H6.

### H5. The helmet, complete (after the measurement)
Objective with hint, Listener, notes and prompts in the helmet. Subtitles in its lower part. New things light up as in the cockpit. Markers stay flat and exactly on their points: a curved or lagging marker would point to the wrong place. The fights with a prospector keep their prompts where they are.

### H6. Capsule, crew, end
1. Capsule, view from inside: depth, pressure, heading, speed, way and lamp on its two displays, subtitles on the glass. From outside flat.
2. Crew: names, own part, calls, countdown and repair, each by the rule of section 1. What does not fit a device stays flat.
3. `apps/godot/README.md`: a part about where displays go, an entry under "Where the port differs from the browser version", and what is not tested.
4. Delete this file.

## 4. Looking at it without a graphics card

The test bench `dev/hud.tscn` (`game/dev/HudLab*.cs`) draws the interface with OpenGL, also on a machine without a graphics card. The 3D game cannot be drawn there. So H1 adds to the bench:
- `--displays classic|integrated`, default classic, so that existing states stay the same.
- A state that shows all six pages side by side, for: flight, landing, cruise, ice, warnings, long objective, self-test.
- **A state "cabin":** the recorded picture `goldens/shots/cockpit_moon.webp` or `cockpit_orbit.webp` as the background, the new pages laid over its displays, and the interface above. The corners come from the meshes `screen_0` … `screen_5` of `ship/cockpit.glb`, the camera from `goldens/views.json` (62°, 1280×720). That camera already contains the small nod that `ShipView.Update` adds in the cockpit. The background has old German contents outside of the displays, that is all right.
- States for the helmet, over a bright and over a dark background.

`Canvas2D` should work with OpenGL, but `MipPicture` needs a `RenderingDevice` and stays empty there: the bench takes the picture of the viewport itself. This has not been tried. If it does not work, find another way to see the pages and say so.

## 5. Traps
- `GameUi.ShowHud` also serves touch and crew. After every task: `Ui_Displays`, `Ui_TouchSizes`, `Ui_KeyboardCrew`.
- All displays share one canvas and take turns, at most one page per frame (`DisplayTurns`). A page that changes in every frame starves the others.
- Displays are only updated while the cockpit is seen. What arrives while the player is outside must be there on return.
- `Cockpit` gets objective and radio through the events `objective` and `say`, but notes, warnings with their texts and the words of the Listener only exist in `UiState` and `Readouts`.
- Texts are never kept in static fields, because the language changes while the program runs.
- `Markers.Put` contains fixed distances for the flat displays. They must not apply where nothing flat stands.
- `cloud/login` is a branch by somebody else that also changes `GameUi.cs` and `Menus.cs`: keep changes there small and leave that branch alone.
- A test may only be loosened with a reason in the commit message.
