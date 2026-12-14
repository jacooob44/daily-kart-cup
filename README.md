# Daily Kart Cup

A daily one-lap go-kart time trial. Every day (UTC) there is a new track and a new
kart. Everyone races the same lap as often as they like, and the best times go on
the leaderboard. Race your own ghost, race your friends' ghosts, and share your time.

Design doc: https://claude.ai/artifact/2aUQJiHJhLSCc8kGhYoPYF

## What's in here

```
Game/                      Unity 6 project (the game, C#)
  Assets/Scripts/
    Shared/                Game rules with NO Unity code: kart physics, track generator,
                           lap tracking, lap checking, ghost format. Also used by the server.
    Kart/                  Kart controller (Rigidbody glue) and input
    Camera/                Chase camera
    World/                 Builds the track, barriers, trees and karts from code
    Race/                  Countdown, timing, splits, personal best, ghosts
    Online/                Talking to the API (players, laps, leaderboards, groups)
    UI/                    HUD, results, leaderboard, name entry, minimap
    Dev/                   F1 debug overlay
    GameBootstrap.cs       The one component the scene needs
Shared/                    .NET project that compiles Game/Assets/Scripts/Shared for the server
Api/                       ASP.NET Core API (C#), SQLite locally / PostgreSQL in production
Tests/                     xUnit tests for the shared rules and the API
tools/track_preview.py     Python: draws daily tracks from the API
.github/workflows/ci.yml   Builds and tests everything on each push
```

## Run it

### 1. The API (optional, needed for leaderboards)

Needs the [.NET 8 SDK](https://dotnet.microsoft.com/download).

```
dotnet run --project Api/DailyKartCup.Api
```

It listens on http://localhost:5080 and creates `dailykartcup.db` (SQLite) next to it.
Check it works: http://localhost:5080/health

### 2. The game

Needs **Unity 6** (any 6000.x version) from Unity Hub.

1. Unity Hub → **Add** → **Add project from disk** → choose the `Game` folder.
   Pick your Unity 6 version when asked. The first import takes a few minutes.
2. **File → New Scene → Basic**, save it as `Assets/Scenes/Main.unity`.
3. **GameObject → Create Empty**, then **Add Component → Game Bootstrap**.
4. Press **Play**.

The game works without the API too (it says "Offline" and keeps your times on your
machine). If Unity Hub refuses the `Game` folder, create a new **Universal 3D**
project in Unity Hub and copy `Game/Assets/Scripts` into its `Assets` folder.

On the **Game Bootstrap** component you can set:
- **Api Base Url**: where the API is (default `http://localhost:5080`)
- **Public Game Url**: your game's web address, used in invite links
- **Override Date**: play another day's track, e.g. `2027-01-31` (handy for testing)

### Controls

| Action | Keyboard | Gamepad |
| --- | --- | --- |
| Throttle | W / Up | Right trigger |
| Brake / reverse | S / Down | Left trigger |
| Steer | A D / Left Right | Left stick |
| Drift (hold while turning, release for a boost) | Space / Left Shift | A / Right bumper |
| Restart instantly | R | View / Select |
| Show / hide ghosts | G | |
| Debug overlay | F1 | |

### 3. Tests

```
dotnet test
```

49 tests: kart physics, track generator (a whole year of tracks, each with a hairpin, slow corners and a long straight), lap checking and
anti-cheat, ghost format, and the API end to end (sign-up, laps, leaderboards,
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
pushed in or out (hairpins, chicanes, esses) → smooth centripetal Catmull-Rom curve →
evenly spaced points. Tracks are rejected if a corner is too tight to drive, if roads
overlap, or if they're boring: every track needs at least one hairpin, two slow corners
and an 80 m straight. The kart's stats and the names come from the same seed. We use our own
random number generator because `System.Random` differs between .NET and Unity.

### Handling

`KartSimulation` is arcade physics written by hand rather than Unity wheel colliders:
throttle and brake change forward speed, steering turns the kart, and grip turns sideways
slide back into forward speed. The faster you go, the less the kart can turn, so wide
bends are flat out, tight corners need braking, and drifting lets you carry speed
through the corners in between. Holding drift lowers grip so the kart slides; drifting for
0.8 s and letting go gives a speed boost. All the numbers are in `KartTuning` and can be
tweaked live in the Inspector.

### No lag

- The race runs entirely on your machine. The network is only used before and after a lap.
- Physics runs at a fixed 60 steps per second; `Rigidbody` interpolation and a
  `LateUpdate` camera keep the picture smooth at any frame rate.
- The world is a handful of meshes with shared materials, and trees are statically
  batched, so draw calls stay low in the browser.

### Fair leaderboards

The game uploads the lap's recorded positions (the ghost, ~6 bytes per step), not a time.
The server decodes them and `LapValidator` checks the lap starts on the line, never moves
faster than today's kart can, stays on the road, and crosses every checkpoint in order.
The server then counts the steps itself. Speed hacks, teleports and edited times are
rejected. (A perfect bot driving legally can't be detected this way.)

### Friends without accounts

Picking a name creates a player and a secret token stored on your device. Groups have a
6-letter code: "Invite friends" copies a link like `https://your-game/?group=K7QM2D`, and
opening it joins the group automatically.

## Hosting (when you're ready)

- **API**: `Api/Dockerfile` builds a container. Set `Database__Provider=Postgres`,
  `ConnectionStrings__Default` and `Cors__AllowedOrigins__0` (your game's URL).
  `docker compose up --build` runs it locally with PostgreSQL.
- **Game**: Unity → File → Build Profiles → **Web** → Build, then upload the folder to
  itch.io (or any static host). Set **Api Base Url** to your hosted API first.

## Ideas for later

- Real kart models, sounds and particles (drift sparks, boost flames)
- UI Toolkit menus instead of the IMGUI placeholder UI
- EF Core migrations instead of `EnsureCreated`
- Touch controls for phones
- Weekly cups: combined time over seven days
