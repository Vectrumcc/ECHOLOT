# ECHOLOT

*[Deutsche Fassung](README.md)*

A space game in the browser. March 2080: you are Mika Arndt, alone aboard the *Kormoran*. A telescope on the far side of the Moon hears a rhythm in Jupiter's radio noise, and you follow it from the Moon to Triton. Or there are two, three or four of you on board. The Sun, planets and moons stand, tilt and shine according to real data. Only the story, the ship and the life forms are invented.

The story takes about an hour. After that the whole system is open to explore.

## Starting

You need [Node.js](https://nodejs.org) version 18 or later and an up-to-date Chrome or Edge. In the game package it comes ready-built in `dist/`; nothing is installed.

```bash
node start.mjs
```

The browser opens by itself. A double click works too: `start.bat` (Windows), `start.command` (macOS), `start.sh` (Linux). Opening `dist/index.html` directly does not work, because browsers then block the game data from loading.

The first time you sign in, and for that you need the internet; see [Account and saves](#account-and-saves).

Headphones and full screen (F11) are worth it. If it stutters, choose **Settings → Quality → Low**.

### From this repository

The repository contains all the game data in `apps/web/public/`, but no ready-built `dist/`. Build it once yourself, in the main folder:

```bash
npm install && npm run build
npm start
```

This is how it is divided:

| Folder | Content |
|---|---|
| `apps/web/` | the game in the browser (TypeScript, three.js), which this page is about |
| `apps/godot/` | the same game as a program for the computer (Godot 4.8, C#), see its [README](apps/godot/README.md) |
| `server/relay/` | the relay through which crews of the Godot version meet on the internet, see its [README](server/relay/README.md) |
| `server/login/` | sign-in and saves of both versions, see its [README](server/login/README.md) |
| `docs/` | contracts and pictures; paths such as `src/` in them start at `apps/web/` |

### "The game failed to start" with `[object Event]`

This usually means game data is missing; in that case the browser is not to blame, even though the message suggests it. Check that `public/` is complete, then build again. The original source package `echolot-quellen.zip` lacks this folder: use this repository or the game package `echolot-spiel.zip` instead.

First press Ctrl+C to quit any ECHOLOT that is still running, otherwise the old one opens again.

## Account and saves

To play you need an account: an e-mail address and a password. When you create it you get a mail with six digits. After that your journey goes on where you stopped on every computer, in the browser and in the program for the computer.

- **Without internet** you can go on playing once you have signed in on this computer. Your progress is saved here and synced the next time you start with a connection. In the browser this works with your own copy (`node start.mjs`): it remembers on this computer for 90 days who was signed in.
- **On two computers at once** you can't play. Whoever joins goes on; the other one saves first and says so. A second tab counts too.
- **Earlier saves** can be brought back on the page of your account. There you also change your e-mail address and password, download your data or delete the account.
- **Signing out** removes the saves from this computer. They stay in your account.

On the server are your e-mail address, your password as a hash, your language, where you are signed in, the day you last played, and your saves. Nothing else: no statistics and no addresses of computers. Settings stay on your device. After two years without a visit the account is deleted, with a mail 30 days before. The [README of the login service](server/login/README.md) says more.

## Playing together

Two to four people fly one ship through the same story; three works best. One person steers, the others listen, measure and search at three sensor heads on the outside of the ship. On the ground everybody gets out. You can swap places at any time, and friends can join in the middle of the journey.

In the main menu one person chooses **Fly together → Open a ship**. The game shows a code of five characters. The others enter it under **Fly together**, choose a character and press **Ready**. Then you cast off.

**In the browser** this works on a [server](#on-a-server): everybody opens the same address, signs in and plays, wherever they are. With the downloaded browser game you play alone.

**With the program for the computer** (`apps/godot/`) you find each other over the internet with the code, or on the same network with **At home**.

Good to know:

- The journey is saved in every player's account. Next time you can pick it in the lobby. A journey somebody started alone can be taken along as a copy.
- If the connection breaks, reloading the page takes you straight back. If somebody leaves, the others fly on.
- Everybody needs the same version of the game. A new version on the server interrupts the journey; the saved state stays.
- English and German can be mixed in one crew.
- The game has no voice chat. Some radio lines are heard by one person only: tell the others. If you are in the same room, switch that on in the lobby; those lines then appear as subtitles only.
- So far, playing together has been tested on a single computer only, with several browser windows and with test players. An evening with real people is still to be tried.

## On a server

The `Dockerfile` in the main folder builds the browser version and runs `start.mjs` on port 4280. Put a proxy in front of it that handles https and lets WebSockets through.

| Setting | Meaning |
|---|---|
| `PUBLIC_URL` | the address everybody opens the game at, for example `https://echolot.example.com`, without a path. Without it, only playing alone works |
| `LOGIN_URL` | the login service (`server/login`), `https://echolot-login.vectrum.cc` by default. One of your own needs this address in its setting `WEB_URL` |
| `PORT` | port, 4280 by default |
| `LISTEN` | address the game listens on. The Dockerfile sets `0.0.0.0`, otherwise it is `127.0.0.1` |

```bash
docker build -t echolot .
docker run -d --restart unless-stopped -p 127.0.0.1:4280:4280 -e PUBLIC_URL=https://echolot.example.com echolot
```

**With [ServerOS](https://serveros.com):**

1. Point the domain's DNS at the server.
2. On the machine's page choose **Deploy service → Your own code** and enter the address of this repository.
3. Set the port to 4280 and add the setting `PUBLIC_URL`. With a login service of your own, add `LOGIN_URL`. The health check has the path `/healthz`.
4. Enter the same domain under **Address**.

Good to know:

- Run a single instance: ships live in memory, so people on different instances can't find each other.
- Without a sign-in `start.mjs` hands out not a single file of the game. If the login service can't be reached, everybody who has been there since this program was started plays on; new people have to wait.
- At most 28 people can play together at the same time.
- The image is about 800 MB.

## Language

The game speaks English and German: voices, subtitles, menus, logbook and cockpit. On the first start it follows your browser's language. You can switch on the loading screen, in the main menu and in the settings. The game reloads for this; your progress is kept.

## Controls

F1 shows the overview in the game, with the keys of your keyboard. A gamepad works as well.

| In the ship | |
|---|---|
| Mouse | point the nose |
| W / S, A / D | thrust forward and back, sideways |
| Space / C | climb and descend, take off |
| Q / E | roll |
| Shift, X | full thrust, brake to a stop |
| V | cockpit or outside camera |
| G, **B** | landing gear, autoland |
| **T**, M | autopilot to the destination or cruise, system map |

| On foot | |
|---|---|
| W A S D, Shift | walk, walk faster |
| Space | jump |
| **F** | use, step outside, climb aboard |
| L, O, V | helmet lamp, sun visor, outside view |

| Everywhere | |
|---|---|
| hold **R** or the left mouse button | aim and scan; the same beam shuts down prospectors and shatters ice |
| N, J, P | Listener, logbook, photo mode |
| **T** | autopilot to the destination, also on foot and in the capsule; on the way back straight to the ladder |
| **Enter** | next radio line; held: skip the whole conversation |
| Esc | pause; in a crew the menu, while the others fly on |

| Together | |
|---|---|
| **1** | take the controls |
| **2**, **3**, **4** | sensor head on the mast, belly, stern |
| V | back from the head to the cabin |
| Space at a head | give power |
| K, U | set a mark, call something to the others |
| I | catch up with the others |
| **F** near friends | help up, share air |

In the diving capsule the ship's keys apply; **E** sends a sonar ping.

## What is in it

- **Story:** eleven chapters from Earth orbit via the Moon, Venus, Mars, Jupiter, Europa, Enceladus, Titan and Uranus to Triton and back, with a turning point under Europa's ice and two endings. Every radio line is voiced and subtitled.
- **Solar system:** the Sun, eight planets, 21 moons, Ceres and Pluto in real size, tilt and position for the date in the game. You can land on eleven worlds: Mercury, the Moon, Mars, Io, Europa, Ganymede, Callisto, Enceladus, Titan, Miranda and Triton. Venus and Jupiter you visit in their upper clouds, the rest from orbit.
- **Ship:** the *Kormoran* with hatch, ladder and a fully modelled cockpit; its screens show the values of the flight model.
- **On foot:** walking and jumping follow the gravity of the place. The diving capsule takes you under Europa's ice.
- **Prospectors:** abandoned mining robots that hammer the ground and listen for water, which includes you. Jump over the dust ring and hold the scanner beam on the open horn. There are no weapons, and you never fight a living thing.
- **Listening posts:** on eleven worlds you set up a station by ear, three of them in the story, the others while exploring freely.
- **Tension:** chunks of ice in the plumes of Enceladus, lightning close by on Jupiter, and a gust front on Titan that your mast has to be anchored for. You cannot lose anything for good, and the story always goes on. If you prefer no pressure, choose **Settings → Resistance → Calm**.
- **Life forms:** eight invented species, each with a logbook entry.
- **Sound:** music that reacts to place and situation. In a vacuum you hear only what hull and suit carry.

## What is missing on purpose

- **Landing on Venus and Earth.** No crewed ship survives the ground of Venus, and the *Kormoran* has no heat shield for Earth.
- **Landing on small moons, Ceres and Pluto.** There would have been no worked-out places there.
- **Weapons, trade, base building.** The game is about flying, walking and listening. Even the prospectors are beaten by listening well.
- **Touchscreen controls.** It is built for keyboard and mouse or gamepad.

## Where it departs from real space

- **Travel time.** An invented constant-thrust drive gets you there in weeks or months instead of years. The cruise shortens those days to about half a minute; date and planets move on correctly meanwhile.
- **Flying.** Close to the ground the ship flies slowly, high up much faster than a real one could. An on-board computer brakes the drift; with the key for "release drive control" you drift freely.
- **Long distances.** The further the destination, the faster ship, capsule and suit travel; close to it the calm pace returns. A real spacesuit does not walk that fast, and a real diving capsule does not do 14 m/s.
- **Position of the Sun.** The ship arrives when the light at the landing site is right.
- **Terrain.** The Moon, Mercury, Mars and Enceladus are really surveyed, Titan only coarsely. On Io, Europa, Ganymede, Callisto, Triton and Miranda the position of the features is right, the height is estimated from photos. Fine detail below the resolution of the maps is computed everywhere.
- **Areas never photographed.** The northern halves of Triton and the moons of Uranus are filled in.
- **Colours.** They follow published spectra and photos but are approximations. The exposure adapts like a camera's; out at Neptune it would be darker to the eye.
- **Ice in the plumes.** The real plumes of Enceladus are fine ice dust. Chunks big enough to threaten a ship are invented.
- **Prospectors.** No such robot exists. Seismic surveying, striking the ground and listening, is common on Earth, and Apollo used it on the Moon.
- **The life and the chain of signals are invented.** The planetary alignment is not: in 2080 Jupiter, Saturn and Uranus stand almost in line as seen from the Sun. Neptune, however, is on the other side of the Sun; that the echo reaches Triton as well is invented.

## What has been checked and what has not

- The story was played in a real browser by a test program that goes the same ways you do: flying, landing, stepping outside, walking, using, listening. It was run in both languages on the delivered build, from a fresh start to the credits, without an error message. Pictures were taken at all important places and compared with photos from space probes.
- **Not measured: the frame rate on a real graphics card.** The test machine had none. The limits for triangles, shadows and memory are set for notebooks, and the resolution adapts while playing. A machine with a graphics card has to confirm that.
- **Not heard by ear: the sound.** Levels, transitions, loops and the pronunciation of both voice versions were checked only with measuring programs and speech recognition.
- The quality level "High" was looked at in seven places of the story, "Medium" throughout.
- The gamepad was only simulated, not tried with a real device.

## What should be improved next

1. Play on several notebooks and tune the quality levels to measured frame rates. The clouds of Venus and Jupiter cost the most.
2. Record the voices with actors. The current ones are generated.
3. Compress the textures of ship, cockpit and astronaut; that saves graphics memory and loading time.
4. The cliff edge on Miranda looks softer up close than real broken ice.
5. More landing sites with finds of their own away from the story, above all on Mercury, Io, Ganymede and Callisto.

## Pictures

Current pictures from the game are in `docs/screenshots/`: `auswahl` (selection in high quality), `handlung` (one complete run in order), `gemeinsam` (one journey with three players, low quality) and `oberflaeche` (menus, map, logbook).

## Sources

All maps, photos, sounds, fonts and programs used are listed with origin and licence in `CREDITS.md` and in the game under **Sources and thanks**.

Building it yourself: `npm install && npm run build`.
