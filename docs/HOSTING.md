# Putting the leaderboard server online (free)

This gets the API on a real `https://...` address so friends can play and compete from
anywhere. It takes about 20 minutes and costs nothing. You create two accounts yourself
(sign in with GitHub on both, so no new passwords).

```
 Game (browser / Unity)  --->  API on Render (free)  --->  PostgreSQL on Neon (free)
                               Api/Dockerfile               DATABASE_URL
```

**Why two sites?** Render runs our Docker container for free, but its free database is deleted
after 30 days. Neon's free PostgreSQL doesn't expire, so the leaderboards live there. This split
(app server in one place, database in another, joined by a connection string) is how most real
web apps are run, so it's a useful pattern to know.

## 1. Database on Neon

1. Go to https://neon.com and **Sign up** with GitHub.
2. Create a project: name `daily-kart-cup`, Postgres version: the default, region **AWS Europe
   Central (Frankfurt)** (or whatever is closest to you and your friends).
3. On the project dashboard press **Connect**. Turn **Connection pooling off** and copy the
   connection string. It looks like:

   ```
   postgresql://neondb_owner:AbC123...@ep-something-123456.eu-central-1.aws.neon.tech/neondb?sslmode=require
   ```

   Treat this like a password: it contains one. Don't commit it to Git or paste it in chats.
   You'll paste it into Render in the next step and nowhere else.

You don't need to create any tables: the API does that itself the first time it starts.

## 2. API on Render

1. Go to https://render.com and **Get Started** → sign up with GitHub.
2. When Render asks which repositories it may see, allow **daily-kart-cup** (it's private, so
   Render needs permission).
3. In the dashboard: **New** → **Blueprint** → choose the `daily-kart-cup` repository, branch `main`.
   Render reads [`render.yaml`](../render.yaml) and shows one service, `daily-kart-cup-api`,
   on the **Free** plan.
4. It asks for **DATABASE_URL**: paste the Neon connection string. Press **Deploy Blueprint**.
5. The first build takes ~5 minutes (watch the **Logs** tab). When it says *Live*, your address is
   shown at the top, like `https://daily-kart-cup-api.onrender.com`. (If that name was taken,
   Render adds some letters.)
6. Open `https://<your-address>/health` in a browser. You should see `{"status":"ok"}`.
   `https://<your-address>/api/daily` shows today's track and kart.

From now on, every push to `main` that touches the server code redeploys it automatically.

## 3. Point the game at it

In Unity, select the object with **Game Bootstrap** and set **Api Base Url** to your Render
address, e.g. `https://daily-kart-cup-api.onrender.com` (no `/` at the end). Press Play: the
corner should go from "Connecting…" to the name screen.

To let friends play, build for the web (File → Build Profiles → **Web** → Build) and upload
the build folder as a zip to [itch.io](https://itch.io) as an HTML game ("This file will be
played in the browser"). Put the itch.io page address in **Public Game Url** before building so
invite links point there.

## Good to know

- **Sleeping server.** Free Render services sleep after 15 minutes without requests and take
  up to a minute to wake. The game waits (it shows "Waking up the server…"), so the first player
  of the day just waits a bit. Neon's database also sleeps after 5 idle minutes but wakes in
  under a second.
- **Free limits.** Render gives 750 free hours a month (more than one always-on service needs;
  sleeping time doesn't count). Neon gives 1 GB of storage and 100 compute-hours a
  month per project. Only each player's best lap per day is stored (~20 KB with its ghost),
  so that's room for about 50,000 of them.
- **Logs.** If something breaks, Render → your service → **Logs** shows the API's output,
  including errors.
- **Secrets.** `DATABASE_URL` lives only in Render's settings (Environment tab). If it ever
  leaks, reset the password in Neon (Roles → Reset password) and paste the new string into Render.
- **CORS.** `render.yaml` allows the game to call the API from any website (`*`). That's fine for
  a game among friends. To lock it down, set `Cors__AllowedOrigins__0` in Render to your game's
  address, e.g. `https://*.itch.zone` (itch.io serves games from there).
- **"Insecure connection not allowed" in Unity** means the URL starts with `http://` and Unity
  blocks plain HTTP. Render's address is `https://`, so that won't happen online. For localhost,
  set Project Settings → Player → Other Settings → **Allow downloads over HTTP** to
  *Always allowed* (or *Allowed in development builds*).

## Running the same thing locally

`docker compose up --build` runs the identical container with a local PostgreSQL. See the
README's *Run it* section.
