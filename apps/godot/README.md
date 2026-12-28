# ECHOLOT in Godot: working notes

Axes, units and system behaviour are fixed by `docs/ENGINE.md`, playing together by `docs/CREW.md`.
`src/`, `public/` and `tests/` (in `apps/web/`) are the reference and are never changed.

## Layout
`core/` simulation without Godot · `tests/` xUnit · `game/` the Godot project · `goldens/` reference data from the browser version · `scripts/` everything you run: build, tests, checks, several players · `tools/` converters for the assets, exporters for the reference data. The relay as a program of its own is in `server/relay/`.

## Commands (from the repository root)
```bash
dotnet test apps/godot/tests --filter <Name>             # logic
dotnet build apps/godot/Echolot.sln                      # everything
node apps/godot/tools/assets.mjs                         # fills apps/godot/game/assets (needed once, and after asset changes)
apps/godot/scripts/import.sh                               # import after new assets or changed .glsl/.glslinc files
apps/godot/scripts/gpu-lock.sh apps/godot/scripts/offscreen.sh godot --display-driver wayland --path apps/godot/game -- --shot <view> <out.png>
apps/godot/scripts/gpu-lock.sh apps/godot/scripts/offscreen.sh godot --display-driver wayland --path apps/godot/game -- --check <Name>
```
- `gpu-lock.sh` lets only one Godot or browser window render at a time. Hold it only while rendering, never while building.
- `offscreen.sh` gives the window an invisible display on the real GPU. Frame times for the gates are measured in a visible window instead.
- `--check` runs one of the tests that need the engine and exits with 0 or 1.
- `--check`, `--shot`, `--autoplay`, `--crew` and `--quit-after` play without an account. They stand in `game/Main.Tests.cs`, which an `ExportRelease` build leaves out together with `game/Checks` and `game/dev` (`game/Echolot.csproj`). A finished game only knows `--perf`, in which nobody can play. Scripts that need the switches in an exported build take one made with `scripts/build.sh Linux test`; it is never given away.
- Without any of them the game wants to be signed in, at `echolot-login.vectrum.cc`. `-- --login http://127.0.0.1:8080` takes a login service of your own instead (`server/login/README.md`), also only in builds for tests.
- `--autoplay auto --watch` lists long frames and the pipelines compiled in them.

## How the picture is built
**Rendering rules** (binding for everyone who writes shaders):
1. `U.*` from `shared.ts` become `global uniform`s with the same names. The lamp arrays become `uLampPos0/1` and so on. The post effect gets the same values in one uniform buffer.
2. Direct sunlight goes into `light()` as `SPECULAR_LIGHT += radiance * ATTENUATION`, using `uSunColor` and not `LIGHT_COLOR`. Everything else goes into `EMISSION`. This keeps the original formulas and still receives Godot's shadows *(spike)*.
3. Godot's standard materials get the same light level through calibration: a white surface facing the sun at 1 AU must have luminance 10/π = 3.183.
4. Vulkan's screen Y runs the other way: `rayDir()` flips it, once, in `depth.glslinc`.
5. Depth stays `near/z`, 0 = infinity. No shader writes `DEPTH`.
6. Exactly one light in the scene, the sun. The two lamps are uniforms that every lit shader reads (`shaders/globals.gdshaderinc`), because Godot's spotlights fail without a far plane (S1). Models use our own `shaders/standard.gdshader`, never Godot's `StandardMaterial3D`. Everything else glows through emission.
7. The post effect has two parts (S4). Before Godot's transparent pass: atmosphere and the former `ScreenPass`es water 5, plumes 8, squall 9, clouds 10. After it: ship effects 14, visor 90, bloom, meter, final, FXAA. Transparent things are drawn between them and appear in front of clouds.
8. In C#, always `GetColorTexture(false)` and `GetDepthTexture(false)`. Without the argument the multisampled texture comes back.
9. Depth is resolved by us (sample 0). Godot's average is wrong at every outline.

- `Main` builds the `GameCore` and calls `Step`. `Render/RenderHost` is its `IFrameHost`: camera, sun, global uniforms, then every `IRenderPart` in the order it was added. New parts get their own class and are added in `Main`; they do not change `RenderHost`.
- The camera stands at (0, 0, 0). Nodes are moved only with `RenderHost.Place(node, truePos)`.
- Only in the engine's own space the camera stands up to a few metres beside the origin (`RenderHost.Shift`, `uScene`), so that Godot's shadow grid lies still on the ground (`core/World/ShadowGrid`, check `ShadowsStandStill`). In shaders: `vRel = (MODEL_MATRIX * vec4(VERTEX, 1.)).xyz - uScene`, own positions in view space are `mat3(VIEW_MATRIX) * vRel`, and shadow passes need `VIEW_MATRIX * vec4(vRel + uScene, 1.)`.
- Shaders include `shaders/globals.gdshaderinc` (light, lamps) and work in scene axes with the camera at 0, see above. Own lighting: everything but the sun goes to `EMISSION`; the sun goes to `SPECULAR_LIGHT` in `light()`, times `ATTENUATION`. Values from `fragment()` reach `light()` through varyings. Avoid names Godot already uses (`E`, `PI`, `TAU`).
- Models: `await ModelMaterials.Load("props/x.glb")` gives a copy with our materials (variants of `shaders/standard.gdshader`, the look of three.js). A material with effects of its own names a shader for its material name; that shader includes `standard.gdshaderinc` and gets the same maps.
- three.js casts shadows with the back of things. Models with open walls need `CastShadow = DoubleSided`, or the sun shines through.
- Pictures drawn at run time (cockpit displays): `Render/Canvas2D` has the methods of the browser's canvas, `Render/MipPicture` keeps the result with mip levels.
- `dev/ship.tscn` repeats scenes recorded by `tools/shipweb.mjs` in linear light, `dev/compare_hdr.py` compares them number by number.
- Ground: `core/World/TileTree` and `RockField` decide (no Godot), `Render/Terrain` and `Render/Rocks` draw, `Render/Surface` loads and frees. Materials that lie on the ground include `shaders/surf.gdshaderinc` (reflection, light from the sky, far shadows) and take the look with `Terrain.ApplyLook`.
- No body has a ground shader of its own: `core/World/GroundLook` packs the entry of `looks.json` into uniforms (checked against `goldens/looks.json`). `Terrain.Materials` (`Render/GroundMaterials`) owns every material made of the ground. Places take theirs there: `Make(Patch/Cave, face)`, `MakeCliff(face, turn, look, edge)`, back with `Drop`; it keeps them in step with the quality level. Shaders of their own on the ground get `ApplyLook` (map, tint), `ApplyGrain` (`uDetA`, `uDetN`, `uSizes` …) and `Follow` (`uPix`). Light inside of caves: `core/World/Sites/OccVolume` with `GroundMaterials.SetVolume`, in other shaders `site_volume.gdshaderinc`. Draw the kinds a place uses once in its `Prepare` (`GroundMaterials.ShaderOf`, both quality levels).
- `--check AllGroundsLoad` (headless) loads pictures, materials and rocks of all eleven bodies and looks for uniforms that nobody sets.
- Casters: Godot draws all four shadow splits in every frame, so large things need tight boxes. `Render/SunShadows.Splits` tells what reaches a split, `Render/Chunks` divides large meshes.
- `godot --gpu-profile … --check GroundCost` prints triangles, draw calls and times of the ground. `dotnet test --filter "Category!=Slow"` leaves out the 45 s descent.
- **After the scene:** `Render/Post/EcholotPost` is the port of `pipeline.ts`. Order: stars (-10), atmosphere (0), stages below 14, Godot's transparent objects, stages from 14 on, bloom, meter, final, edge smoothing. A new full-screen stage implements `IPostStage` and is added with `host.Post.AddStage(order, stage)`. If it only dims the picture and adds light, it draws with `PassBlend.Veil` (colour = colour * T + L) and needs no copy of the scene; otherwise it asks for `PostFrame.Copy()`.
- Post shaders are `.glsl` files in `shaders/post`. They share the uniform buffer of `common.glslinc`; `Render/Post/PostUniforms` fills it in the same order. Rows run downwards there: `vUv` (0, 0) is the upper left corner. Read depth with `depth.glslinc`.
- **Always import with `scripts/import.sh`.** The engine does not notice when an included file changed and goes on with the old shader: wrong numbers, no error.
- Transparent objects behind an atmosphere are drawn after it, so they apply the haze themselves: include `behind_air.gdshaderinc` and `Attach` the material to `Render/AirVeil`, which also knows the clouds in front.
- Distant bodies: `Render/FarBodies` draws every body as a ball. A body with a picture of its own gets an `IBodyView` through `SetView` (`EarthView`, `GasView`). Rings and aurora belong into its `Node`.
- Light from the surroundings for models comes from `Render/EnvSky`; the finest shadows from `View.FineShadows` (2.5 m in the cockpit, 12.5 outside, 9 on foot).
- The program ends only through `Main.Quit`: answers of the GPU and loading threads that are still in the engine while it shuts down would crash it. So work on threads goes through `Assets.Run`, never `Task.Run`. On Linux `LastResort` then ends the process without the engine's own shutdown, which hangs or crashes now and then. `scripts/quit.sh` tests it.
- A C# class derived from an engine resource (such as `PostEffect`) must let go of whatever leads back to it when the session closes. No garbage collector sees such a circle, and the whole session stays in memory (check `SessionsComeAndGo`).
- What is first drawn during play is drawn once behind the loading screen, or the picture stops while the driver compiles: `WarmUp`, for the ground `GroundWarmUp`.
- Shaders and fonts of the project come from `Assets.Keep`, never from `GD.Load` (the reason is written there).
- What all sessions share is loaded with `Shared<T>` (`Render/Assets.cs`), not kept as a static `GameTask`: a task of a session that has ended never finishes.
- `--shot view out.png` also takes `--times` (GPU time per stage), `--quality niedrig` and `--exposure recorded`; `--shot all folder` takes all views.
- `Render/Assets` loads files on threads and returns `GameTask`s.
- **Sound:** `core/Audio` calculates everything itself, sample by sample like Chromium's WebAudio (`goldens/webaudio.json.gz`, `goldens/audioengine.json.gz`, recorded by `tools/audioweb.mjs`). `AudioEngine` (game thread, behind `IAudioEngine`) decides and sends commands, `Mixer.Render` (sound thread) carries them out and allocates nothing. `game/AudioOut/MixerOutput` owns both the engine and the thread. Audio time is `IAudioEngine.Now`; without a sound card it follows the game, and with `--headless` always. Long music is unpacked while it plays (`MusicStream`), everything else is loaded whole. `Loudness` measures finished sound in LUFS and dBTP.
- **Sound direction:** the system `sound` (`Sound`: events; `Score`: music; `Foley`: ship, suit, places; `ActionSounds`: fights, storm, building; `Heart`: beat) is the only one that plays anything. Whoever wants to be heard sends an event or has a property that `GameEar` reads. It draws from a generator of its own, and it moves the visible beat (`Rhythm.Shift`) into the bars of the music. A changed or new sound shows in `Sound_MatchesWeb` (tapes `goldens/sound-*.json.gz`: what the game showed, what was asked of the engine) and in `Loudness_MatchesWeb` (the same tapes through the real engine and the real recordings). Buttons are heard through `GameUi.SoundOf`.
- NVorbis finds places only in the middle of a file: seek through `VorbisPcm`, never through `VorbisReader.SeekTo`.
- A thread that lasts as long as a session starts with `Assets.Thread` and ends by itself when `Assets.Stopping` is set.
- **Interface:** `core/Ui` decides (texts, layout, map, markers, readings), `game/Ui` draws. `GameUi` owns three layers: hud, film, screens. A screen is a `MenuScreen` and gets key codes of the browser; a page of a menu is a `Pane` of `Block`s. Sizes are in rem of `src/ui/style.css` (`Metrics`). Pictures in `assets/ui` are not imported: read them with `Assets.ReadImage`.
- `dev/hud.tscn` shows every state of the interface without the rest of the game (`dev/HudLab`): `-- --out dir --lang de,en menu map …` writes pictures. A new screen or display gets a state there; `--check Ui_AllTextsFit` and `--check Ui_KeyboardOnly` (both headless) then look at it.
- Texts are never kept in static fields: the language can change while the program runs, and only the interface is built anew.
- Places of the story: `Entities/Sites`. What is calculated from the ground (`core/World/Sites`, on a thread) is separate from what is drawn; how to add one is described at `SiteBase`.
- Systems that belong to the picture are added in `Main.AddPictureSystems`. `dev/site.tscn` rebuilds the scenes of `tools/site_scenes.json` that `tools/siteweb.mjs` has taken in the browser version.
- `apps/godot/scripts/check.sh` runs everything that needs no graphics card, among it the checks that work with `godot --headless` (shaders, models, ship geometry, sound). On a fresh machine first `apps/godot/scripts/setup-ubuntu.sh`, on a fresh clone `apps/godot/scripts/prepare.sh`.
- `apps/godot/scripts/crew-tests.sh` runs the long tests of the co-op part (whole games with two to four players), suite by suite; `crew-tests.sh kampf eis` runs only these.
- Measured patterns and traps: `docs/GODOT_MEASUREMENTS.md`.

## The account
Nobody plays without having signed in once. The login service is `server/login/`, its readme describes the interface. `core/Account` decides (no Godot there), `game/Ui/Menus.Account.cs` shows the pages, with the texts of `core/Ui/AccountTexts.cs`.
- `PlayerAccount` is the only object, for as long as the program runs. A thread of its own makes all requests, one after the other. The pages read `IAccount.Stand` and send a `Wish`; nothing on the thread of the game waits for the network. `IAccount.MayPlay` is the only thing that opens the main menu, and every way into a game starts there.
- Signing in: `SignInListener` waits on a free port of `127.0.0.1` for one valid request, the browser does the rest. Then the token lies in `echolot.account.v1.json`, readable only for the player. A missing or damaged file counts as a first start.
- Saves: the game writes to an `IStorage` as before. `AccountStorage` passes the three keys of the saves to `LocalSaves`, which keeps them in `accounts/<number of the account>/` together with a note: which version the service had last, and what has not been uploaded yet. Settings, language, relay and the key for the seat stay with the computer.
- Only one running game uses the account of a folder: `FolderLock` holds `echolot.running` open, and the system lets go of it when the program ends. A second one shows a page of its own and touches neither the saves nor the session.
- A save counts as played when it was saved, also after hours without a connection. If the clock shows that the computer slept (`LookAtClock`), saves count as played before that, until the service has confirmed the turn again. The browser version follows the same rule.
- `PlayerAccount.Reconcile` is the table of who wins if both sides have changed. The browser version has the same one in `src/account/sync.ts`: change both or none. `node tests/together.mjs` in `apps/web` takes journeys from every stage through both versions and the real service and compares them field by field.
- A field of a save that this version does not know is kept (`SaveFile.Rest`). A save with a higher `v` or an unknown mission closes the game with "Please update ECHOLOT" instead of being overwritten.
- `--check AccountWay` plays the way from the first page to the save on the service and back, against `tests/Account/FakeService.cs`. `node apps/godot/tools/account.mjs` does the same against the real service, with its pages in Chrome; what it needs stands at its head.
- What the service stores about players, and for how long: `server/login/README.md`. On this computer lie the token, the masked e-mail and the saves, until the player signs out.

## Rules for code
- Ordinary readable C#: one statement per line, English names and comments. The TypeScript is dense; do not copy its layout, only its behaviour, numbers and order of evaluation.
- Keep names of systems, events, ids, settings and save fields. Name the source file at the top of each class (`// Port of src/world/height.ts`).
- True positions are `DVec3` in the axes of the reference body. Only `Place` turns them into Godot vectors.
- No allocations per frame. No packages beyond NVorbis and xUnit. Warnings are errors.
- `Echolot.Core` is always compiled with optimisation, so speed tests are meaningful in Debug.

## Where the port differs from the browser version
On purpose; do not "correct" these:
- Shadows on open ground on Miranda, Ganymede and Europa. The port agrees with shadows calculated from the heights; the browser version shows streaks that nothing casts.
- The autopilot also levels a nose steeper than about 82° before the touchdown (`Flight.Balance`, test `Autoland_LevelsASteepNose`). `NoseLikeWeb` switches that off for comparisons with recordings.
- Heights do not depend on the call before, as they do in the browser version. Far shadow casters are up to three times coarser, because Godot draws every split in every frame.
- After a crash the ship stands on the ground at once. Free look is on the right mouse button. Old boot prints lie flat, the golden visor shows in third person, and prompts do not cover the subtitle while landing.
- Europa's small map has a factor of its own, so that the hue does not jump between ball and terrain.

Kept as in the browser version: the flood light of the cabin walls, which a naming mistake hides there (`WallLights = 1` in `CockpitRig.cs` would show it), and a step of 5.5 m in the ground of Callisto near 14.0° N, 56.0° W.

Known flaws: faint stripes at the lower right of the view `enceladus_ground`; shadows begin a little farther from their objects; no disc of the sun in Titan's haze; a bright line at the horizon in the storm at Ligeia; now and then "Attempting to use an uninitialized RID" when a session ends while loading, without effect (`SessionsComeAndGo`).

Not tested yet: how it sounds, a real gamepad, Windows, the speed on an Intel UHD 620 (the slowest computer to support), playing together on two computers, coming back from the browser at the real address of the login service.
