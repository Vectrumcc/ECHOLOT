# ECHOLOT: rules for agents

A monorepo with two versions of the game: `apps/web/` in the browser (TypeScript, three.js) and `apps/godot/`, its port to Godot 4.8 with C#. `server/relay/` is the relay of the port for the internet; it compiles the relay class in `apps/godot/core/Crew/Net`. The npm workspace starts in the main folder: `npm install`, `npm run build`, `npm start`.

Paths such as `src/`, `public/`, `tests/` and `credits/` in documents and comments start at `apps/web/`. The port reads its texts, credits and pictures from there.

**For the port, read first:** `docs/PLAN_GODOT.md` (sections 1, 3, 4, 6, 7, 10 and your task), `apps/godot/README.md`, and the parts of `docs/ENGINE.md` about your systems. In a cloud session also `apps/godot/cloud/README.md`.

## Rules for the port
- Never change `apps/web/` for the port: the browser version is the reference. Never touch or push `main`.
- One branch per task. Plain commit messages ("Godot port C1: …"), no AI attribution, no session links. No pull requests unless asked.
- Every task follows the same cycle: write the named tests, see them fail, port the files, see them pass, commit.
- A system of the browser version becomes a class with `IGameSystem`. Logic goes to `apps/godot/core` (no Godot there), pictures to `apps/godot/game`. What the picture needs is a plain property.
- Use `GameTask` for every async method of the game, never `Task`. `Math.random()` becomes `g.Rng.Next()`, called in the same order.
- `DVec3` is a value type. `a.add(b)` in TypeScript changes `a`: watch for aliases such as `const p = s.pos`.
- Allocate nothing per frame in `Update` and `Late`. The slowest computer to support has an Intel UHD 620, so judge every full-screen pass by that.
- Co-op is built (`apps/godot/core/Crew`, `apps/godot/core/Story/Coop`). `docs/CREW.md` is its contract. Whatever you change must work alone and with a crew: `apps/godot/cloud/crew.sh` runs the long tests.
- Import with `apps/godot/tools/import.sh`, never with `godot --import`.
- No invented results. If something failed or was not run, say so. A test may only be loosened with a reason in the report.
- No personal data and no details of anybody's computer in the repository: it is public.
