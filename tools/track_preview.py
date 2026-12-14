"""
Draw daily tracks as images, straight from the API.

Handy for checking that the track generator makes good tracks, and a small
example of Python talking to our C# backend over HTTP/JSON.

Usage:
    pip install -r requirements.txt
    python track_preview.py                      # today's track -> track.png
    python track_preview.py --date 2026-12-20    # a specific (past) day
    python track_preview.py --days 9             # the last 9 days in a grid
    python track_preview.py --api https://your-api.example
"""

from __future__ import annotations

import argparse
import json
import math
import urllib.error
import urllib.request
from datetime import date, timedelta

import matplotlib

matplotlib.use("Agg")  # draw to a file, no window needed
import matplotlib.pyplot as plt  # noqa: E402


def fetch_daily(api: str, day: str | None) -> dict:
    """GET /api/daily and return the parsed JSON."""
    url = f"{api.rstrip('/')}/api/daily"
    if day:
        url += f"?date={day}"
    try:
        with urllib.request.urlopen(url, timeout=10) as response:
            return json.load(response)
    except urllib.error.HTTPError as error:
        body = error.read().decode("utf-8", "replace")
        raise SystemExit(f"API said {error.code}: {body}") from error
    except urllib.error.URLError as error:
        raise SystemExit(f"Can't reach {url}. Is the API running? ({error.reason})") from error


def stars(n: int) -> str:
    return "*" * n + "." * (5 - n)


# Corner tightness -> colour. Same thresholds as TrackGenerator.cs.
SPEED_COLOURS = [
    (22, "#dc2626", "hairpin: brake hard"),
    (45, "#f97316", "tight: brake or drift"),
    (150, "#eab308", "fast bend"),
    (float("inf"), "#16a34a", "straight: flat out"),
]


def corner_radii(points: list[list[float]], window: int = 3) -> list[float]:
    """Radius of the road's curve at each point (same maths as TrackGenerator.CornerRadii)."""
    n = len(points)
    radii = []
    for i in range(n):
        ax_, az = points[i][0] - points[i - window][0], points[i][1] - points[i - window][1]
        bx, bz = points[(i + window) % n][0] - points[i][0], points[(i + window) % n][1] - points[i][1]
        la, lb = math.hypot(ax_, az), math.hypot(bx, bz)
        cos = max(-1.0, min(1.0, (ax_ * bx + az * bz) / (la * lb)))
        angle = math.acos(cos)
        radii.append((la + lb) / angle if angle > 1e-4 else float("inf"))
    return radii


def colour_for(radius: float) -> str:
    return next(colour for limit, colour, _ in SPEED_COLOURS if radius <= limit)


def draw_track(ax, daily: dict) -> None:
    track = daily["track"]
    kart = daily["kart"]
    points = track["points"]
    xs = [p[0] for p in points] + [points[0][0]]
    zs = [p[1] for p in points] + [points[0][1]]

    # Road as a thick line, coloured by how tight each part is.
    ax.plot(xs, zs, color="#44474d", linewidth=7, solid_capstyle="round")
    radii = corner_radii(points)
    for i in range(len(points)):
        j = (i + 1) % len(points)
        ax.plot([points[i][0], points[j][0]], [points[i][1], points[j][1]],
                color=colour_for(radii[i]), linewidth=3, solid_capstyle="round")

    # Start line and checkpoints.
    for i, index in enumerate(track["gateIndices"]):
        x, z = track["points"][index]
        ax.plot(x, z, marker="s" if i == 0 else "o", markersize=9 if i == 0 else 6,
                color="#e02424" if i == 0 else "#f59e0b", zorder=3)

    # Arrow showing the driving direction at the start.
    (x0, z0), (x1, z1) = track["points"][0], track["points"][3]
    ax.annotate("", xy=(x1, z1), xytext=(x0, z0),
                arrowprops=dict(arrowstyle="->", color="#e02424", lw=2), zorder=4)

    ax.set_title(
        f"#{daily['dayNumber']} {daily['date']}  {track['name']}  ({track['length']:.0f} m)\n"
        f"{kart['name']}  spd {stars(kart['speedStars'])} acc {stars(kart['accelerationStars'])} "
        f"grip {stars(kart['gripStars'])} drift {stars(kart['driftStars'])}",
        fontsize=8, family="monospace")
    ax.set_aspect("equal")
    ax.axis("off")


def main() -> None:
    parser = argparse.ArgumentParser(description="Draw Daily Kart Cup tracks from the API.")
    parser.add_argument("--api", default="http://localhost:5080", help="API base URL")
    parser.add_argument("--date", help="Day to draw, YYYY-MM-DD (default: today)")
    parser.add_argument("--days", type=int, default=1, help="Draw this many days, ending at --date")
    parser.add_argument("--out", default="track.png", help="Output image file")
    args = parser.parse_args()

    end = date.fromisoformat(args.date) if args.date else None
    if args.days == 1:
        days = [args.date]
    else:
        last = end or date.today()
        days = [(last - timedelta(days=i)).isoformat() for i in reversed(range(args.days))]

    dailies = [fetch_daily(args.api, d) for d in days]

    cols = math.ceil(math.sqrt(len(dailies)))
    rows = math.ceil(len(dailies) / cols)
    fig, axes = plt.subplots(rows, cols, figsize=(5 * cols, 5 * rows), squeeze=False)
    for ax in axes.flat:
        ax.axis("off")
    for ax, daily in zip(axes.flat, dailies):
        draw_track(ax, daily)

    legend = [plt.Line2D([0], [0], color=c, lw=4, label=label) for _, c, label in SPEED_COLOURS]
    fig.legend(handles=legend, loc="lower center", ncol=4, frameon=False)
    fig.tight_layout(rect=(0, 0.04, 1, 1))
    fig.savefig(args.out, dpi=120)
    print(f"Saved {args.out} ({len(dailies)} track{'s' if len(dailies) != 1 else ''})")


if __name__ == "__main__":
    main()
