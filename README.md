# Daily Kart Cup

A daily one-lap go-kart time trial. Every day (UTC) there is a new track and a new
kart. Everyone races the same lap as often as they like, and the best times go on
the leaderboard. Race your own ghost, race your friends' ghosts, and share your time.

**Play it:** https://daily-kart-cup-api.onrender.com (if nobody has played for a while, the
free server needs up to a minute to wake up).

Design doc: https://claude.ai/artifact/2aUQJiHJhLSCc8kGhYoPYF

## What's in here

```
Web/DailyKartCup.Web/      The browser game (C#, Blazor WebAssembly + three.js). No install needed.
  Game/                    Race logic: countdown, timing, splits, ghosts, saved bests
  Online/                  Talking to the API (players, laps, leaderboards, groups)
  Components/              The game screen: HUD, results, leaderboard, name entry (Razor)
  wwwroot/js/               3D drawing with three.js:
    game.js                frame loop, camera, shadows, automatic quality
    world.js               sky, grass, track, barriers, start line, grandstand, trees
    kart.js                kart models
    effects.js             tyre smoke, dust, sparks, skid marks
    input.js, minimap.js   keyboard / gamepad / touch input, the map in the corner
Game/                      Unity 6 version of the game (optional, needs Unity)
  Assets/Scripts/
    Shared/                Game rules with NO Unity code: kart physics, track generator,
                           lap tracking, lap checking, ghost format. Used by the browser
                           game, the server and the tests too.
    Kart/                  Kart controller (Rigidbody glue) and input
    Camera/                Chase camera
    World/                 Builds the track, barriers, trees and karts from code
    Race/                  Countdown, timing, splits, personal best, ghosts
    Online/                Talking to the API (players, laps, leaderboards, groups)
    UI/                    HUD, results, leaderboard, name entry, minimap
    Dev/                   F1 debug overlay
    GameBootstrap.cs       The one component the scene needs
Shared/                    .NET project that compiles Game/Assets/Scripts/Shared for the server
Api/                       ASP.NET Core API (C#), SQLite locally / PostgreSQL in production.
                           Also serves the browser game.
Tests/                     xUnit tests for the shared rules and the API
tools/track_preview.py     Python: draws daily tracks from the API
.github/workflows/ci.yml   Builds and tests everything on each push
```

## Run it

### 1. The game and the server

The server also serves the browser game, so starting it gives you both. Pick **one** of these,
then open **http://localhost:5080** in your browser and race.
(http://localhost:5080/health should say `{"status":"ok"}`.)

**A. Quickest: .NET only (SQLite).** Needs the [.NET 8 SDK](https://dotnet.microsoft.com/download).
In PowerShell, from the repository folder:

```
dotnet run --project Api/DailyKartCup.Api
```

It creates `dailykartcup.db` (a SQLite file) next to the project. Delete it to reset the leaderboards.

**B. Like the real server: Docker + PostgreSQL.** Needs
[Docker Desktop](https://www.docker.com/products/docker-desktop/) (on Windows it asks to
turn on WSL 2 the first time; say yes and restart). Start Docker Desktop, then:

```
docker compose up --build
```

The first run downloads PostgreSQL and .NET and takes a few minutes; later runs take seconds.
Stop with **Ctrl+C**. Leaderboards survive restarts; `docker compose down -v` wipes them.

Use A while coding the server (fast restarts, works with the Visual Studio / Rider debugger) and B
to check things work against PostgreSQL before putting it online.

### 2. The Unity version (optional)

The browser game above is the main version. The Unity project in `Game/` is the same game
built in Unity; it needs **Unity 6** (any 6000.x version) from Unity Hub.

1. Unity Hub → **Add** → **Add project from disk** → choose the `Game` folder.
   Pick your Unity 6 version when asked. The first import takes a few minutes.
2. **File → New Scene → Basic**, save it as `Assets/Scenes/Main.unity`.
3. **GameObject → Create Empty**, then **Add Component → Game Bootstrap**.
4. Press **Play**.

The game works without the API too (it says "Offline" and keeps your times on your
machine). If Unity Hub refuses the `Game` folder, create a new **Universal 3D**
project in Unity Hub and copy `Game/Assets/Scripts` into its `Assets` folder.

On the **Game Bootstrap** component you can set:
- **Api Base Url**: where the API is (default `http://localhost:5080`; your Render address
  like `https://daily-kart-cup-api.onrender.com` once it's online, no `/` at the end)
- **Public Game Url**: your game's web address, used in invite links
- **Override Date**: play another day's track, e.g. `2027-01-31` (handy for testing)

### Controls

| Action | Keyboard | Gamepad |
| --- | --- | --- |
| Throttle | W / Up | Right trigger |
| Brake / reverse | S / Down | Left trigger |
| Steer | A D / Left Right | Left stick |
| Restart instantly | R | View / Select |
| Show / hide ghosts | G | |
| Debug overlay (Unity only) | F1 | |

On phones and tablets the browser game shows touch buttons.

### 3. Tests

```
dotnet test
```

82 tests: kart physics, track generator (a whole year of tracks: at most half of each lap
flat out, at least 5 braking zones, no endless straights), a robot driver showing a clean
lap beats a sloppy one and never braking ends off the track, lap checking and anti-cheat,
live gaps to ghosts, ghost format, and the API end to end (sign-up, laps, leaderboards,
groups, streaks) against a throwaway SQLite database with a fake clock.

### 4. Track preview (Python)

```
cd tools
pip install -r requirements.txt
python track_preview.py                # today's track -> track.png
python track_preview.py --days 9       # the last 9 days in a grid
```

The road is coloured by corner speed: red hairpins, orange tight corners, yellow fast
bends, green straights.

## How it works

### One set of rules, used everywhere

`Game/Assets/Scripts/Shared` has no Unity code in it (its `.asmdef` forbids it). Unity
compiles it into the game, and `Shared/DailyKartCup.Shared.csproj` compiles the very same
files for the server and the tests. So the game and the server always agree on what
today's track looks like and what counts as a finished lap.

### Today's challenge comes from the date

`DailyChallenge.ForDate` hashes the date into a seed. `TrackGenerator` turns the seed into
a track: random points → convex hull (its long edges become straights) → edge midpoints
pushed in or out, one bend for every ~55 m (hairpins, chicanes, esses) → smooth
centripetal Catmull-Rom curve → evenly spaced points. Tracks are rejected if a corner is
too tight to drive, if roads overlap, or if they're boring. "Boring" is measured, not
guessed: `SpeedProfile` works out the fastest possible speed at every point (corner limit,
then a forwards pass for acceleration and a backwards pass for braking, like a race
engineer's lap simulation). A track must have at least 5 braking zones, at most half the
lap flat out, a hairpin, and a longest straight between 50 and 120 m. The kart's stats and the names come from the same seed. We use our own
random number generator because `System.Random` differs between .NET and Unity.

### Handling

`KartSimulation` is arcade physics written by hand rather than Unity wheel colliders:
throttle and brake change forward speed, steering turns the kart, and grip turns sideways
slide back into forward speed. What makes it a driving game rather than "hold W":

- **Planted, precise steering, limited grip.** The car always points where it goes (no
  sideways sliding). It turns as fast as the tyres allow: √(grip × radius) is the fastest
  you can take a corner. Arrive faster and it understeers: it can't turn tightly enough,
  runs wide on a bigger arc and scrubs speed. Hairpins need hard braking, medium corners
  a lift, sweepers are flat out.
- **Acceleration fades near top speed**, like a real engine. A slow corner exit costs you
  all the way down the next straight, so the braking point and exit speed matter.
- **No drifting, no boosts: grip racing like F1.** Tyres can brake or turn, not both at
  full strength (the "friction circle"), so braking hard while turning costs grip. Brake
  in a straight line, turn in, then get back on the throttle.
- **Smooth keyboard steering.** A key is on or off, so the steering wheel follows it over
  a fraction of a second instead of snapping to full lock.
- **Walls hurt.** A crash costs speed in proportion to how hard you hit.
- **Tracks don't change when the handling does.** The generator judges tracks with its own
  fixed reference kart (`TrackGenerator.ReferenceKart`), so retuning the karts never
  changes today's track or its leaderboard.

All the numbers are in `KartTuning` and can be tweaked live in the Inspector.

### A real time trial

- **Medals.** A robot drives the real physics near the limit to set today's gold time
  (`RobotDriver`, `Medals`); silver is 6% slower, bronze 14%. Its lap is the yellow "Gold"
  ghost you race until a real rival's ghost is available.

- Four sectors with F1 colours: purple = your best ever sector today, green = faster than
  in your best lap, yellow = slower. The results show your *ideal lap* (best sectors added up).
- A live gap under the timer to your best lap and to your rival's ghost (a friend who is
  just ahead of you, or the player just ahead on the world board). `LapProgress` tracks how
  far round the lap you are; `LapTimeline` knows when the ghost was at the same spot.
- Leaderboards show the gap to the leader.
- Sense of speed: low camera, a field of view that widens a little with speed, and speed
  lines near top speed.

### No lag

- The race runs entirely on your machine. The network is only used before and after a lap.
- Physics runs at a fixed 60 steps per second, and the picture is smoothed between steps, so
  the kart drives the same at 30, 60 or 144 fps.
- The world is a handful of meshes, and the trees are one instanced mesh, so draw calls stay low.

### The browser game

`Web/DailyKartCup.Web` is C# compiled to WebAssembly (Blazor), so it runs the exact same
`Shared` rules as the server. Each animation frame, `wwwroot/js/game.js` calls
`GameScreen.Tick` with the controls held; C# runs the fixed physics steps (`RaceSession`,
`KartBody`) and returns where the kart and ghosts are, and three.js draws them. The HUD and
menus are ordinary Razor components on top of the 3D canvas. `KartBody` keeps the kart inside
the barriers using the same "distance from the centre line" rule that `LapValidator` checks,
and a test drives full laps with a robot driver to prove they are accepted.

### Fair leaderboards

The game uploads the lap's recorded positions (the ghost, ~6 bytes per step), not a time.
The server decodes them and `LapValidator` checks the lap starts on the line, never moves
faster than today's kart can, respects track limits, and crosses every checkpoint in order.

**Track limits, like F1:** the white lines are the edge of the track. Riding the kerbs is
fine, but once all four wheels are past the line the lap is deleted (the game shows
"TRACK LIMITS · LAP INVALID" and the server would reject it anyway). Beyond the kerbs are
grass and gravel traps that slow you down, then the barriers.
The server then counts the steps itself. Speed hacks, teleports and edited times are
rejected. (A perfect bot driving legally can't be detected this way.)

### Friends without accounts

Picking a name creates a player and a secret token stored on your device. Groups have a
6-letter code: "Invite friends" copies a link like `https://your-game/?group=K7QM2D`, and
opening it joins the group automatically.

## Putting it online (free)

Step-by-step guide: **[docs/HOSTING.md](docs/HOSTING.md)**. In short:

- **API** on [Render](https://render.com) (free web service, built from `Api/Dockerfile` using
  `render.yaml`). It sleeps after 15 minutes without players and takes up to a minute to wake;
  the game shows "Waking up the server…" meanwhile.
- **Database** on [Neon](https://neon.com) (free PostgreSQL that doesn't expire). The API reads
  its address from `DATABASE_URL`.
- **Game**: nothing extra to do. The same server serves the browser game, so the Render
  address is the game. Every push to `main` redeploys both.

## Ideas for later

- Real kart models, sounds and particles
- UI Toolkit menus instead of the IMGUI placeholder UI
- EF Core migrations instead of `EnsureCreated`
- Touch controls for phones
- Weekly cups: combined time over seven days
