// Builds everything that doesn't move: sky, hills, grass, the track, barriers, start line,
// grandstand and trees.
//
// Performance ideas used here:
//  * CHUNKS. The track is cut into pieces about 32 m long. three.js skips any mesh that is
//    outside the camera's view ("frustum culling"), but only per mesh: one mesh for the whole
//    track is always drawn in full, even the parts behind you. With chunks, only the pieces
//    you can see are drawn, and the shadow pass only draws the pieces near the kart.
//  * ONE MATERIAL. Road, white lines, kerbs and gravel share one material. The colours are
//    stored per vertex and a single grey "detail" texture adds the grain on top. So each
//    chunk is one draw call instead of four.
//  * The sky, hills and clouds are cheap stand-ins: a gradient, a ring of triangles and a
//    few flat sprites that move with the camera, so they always look far away.

import * as THREE from '../lib/three/three.module.min.js';
import { MeshBuilder, mergeParts, canvasTexture, softDot } from './geometry.js';

export const SKY = {
    // A soft, slightly hazy summer-afternoon sky: calm blue on top, warm cream at the horizon.
    top: new THREE.Color(0x5b8fd2),
    horizon: new THREE.Color(0xdfe3dc),
};
export const SUN_DIRECTION = new THREE.Vector3(30, 50, 20).normalize();

const BARRIER_HEIGHT = 1.1;
const BARRIER_THICKNESS = 0.6;
const CHUNK = 24;            // track segments per chunk (points are 2 m apart, so 48 m)
const LINE = 0.3;            // white line width (m)

// world (x, z) -> three (x, y, -z). See game.js for why z is flipped.
const V = (x, z, y = 0) => new THREE.Vector3(x, y, -z);
const col = hex => new THREE.Color(hex);

/** Direction and "right" vector at every track point, worked out once. */
export function trackFrames(points) {
    const n = points.length;
    return points.map((p, i) => {
        const a = points[(i - 1 + n) % n], b = points[(i + 1) % n];
        let dx = b.x - a.x, dz = b.z - a.z;
        const len = Math.hypot(dx, dz) || 1;
        dx /= len; dz /= len;
        // Same as Vec2.Right in C#: 90 degrees clockwise seen from above.
        return { x: p.x, z: p.z, fx: dx, fz: dz, rx: dz, rz: -dx };
    });
}

const at = (f, d, y = 0) => V(f.x + f.rx * d, f.z + f.rz * d, y);

/** Smooth random-looking value between -1 and 1 that changes slowly along the track. */
const wobble = i => Math.sin(i * 0.37) * 0.5 + Math.sin(i * 0.113 + 1.7) * 0.5;

// ---------- Sky, hills and clouds ----------

export function buildSky(scene) {
    const group = new THREE.Group();

    // A big ball around the camera with the sky painted on the inside: a gradient, a big pale
    // sun and a few faint clouds. It is all painted ONCE into a texture, so drawing the sky
    // costs one texture read per pixel.
    const W = 1024, H = 256;
    const skyCanvas = document.createElement('canvas');
    skyCanvas.width = W; skyCanvas.height = H;
    const ctx = skyCanvas.getContext('2d');
    // v = 0 at the top of the texture is straight up, v = 0.5 is the horizon (SphereGeometry UVs).
    const hex = c => '#' + c.getHexString();
    const grad = ctx.createLinearGradient(0, 0, 0, H / 2);
    grad.addColorStop(0, hex(SKY.top));
    grad.addColorStop(0.6, hex(SKY.top.clone().lerp(SKY.horizon, 0.15)));
    grad.addColorStop(0.88, hex(SKY.top.clone().lerp(SKY.horizon, 0.5)));
    grad.addColorStop(1, hex(SKY.horizon));
    ctx.fillStyle = grad;
    ctx.fillRect(0, 0, W, H / 2);
    ctx.fillStyle = hex(SKY.horizon);
    ctx.fillRect(0, H / 2, W, H / 2);
    // The sun: a big, soft, pale disc, low in the sky in the direction the light comes from.
    // (The light itself comes from higher up, so shadows stay short and tidy: a painter's cheat.)
    const sunU = (Math.atan2(SUN_DIRECTION.z, -SUN_DIRECTION.x) / (Math.PI * 2) + 1) % 1;
    const sunV = 0.5 - 22 / 180;   // 22 degrees above the horizon
    for (const dx of [-W, 0, W]) {
        const x = sunU * W + dx, y = sunV * H;
        const glow = ctx.createRadialGradient(x, y, 0, x, y, H * 0.3);
        glow.addColorStop(0, 'rgba(255,246,222,0.7)');
        glow.addColorStop(1, 'rgba(255,246,222,0)');
        ctx.fillStyle = glow;
        ctx.fillRect(x - H * 0.3, y - H * 0.3, H * 0.6, H * 0.6);
        ctx.fillStyle = '#fbf3df';
        // The texture has twice as many pixels per degree across as up, so the disc is drawn half as tall.
        ctx.beginPath(); ctx.ellipse(x, y, 17, 8.5, 0, 0, Math.PI * 2); ctx.fill();
    }
    // A few long, faint streaks of cloud.
    let seed = 11;
    const rand = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
    for (let c = 0; c < 9; c++) {
        const cx = rand() * W, cy = H * (0.2 + rand() * 0.2), width = 60 + rand() * 90;
        for (const dx of [-W, 0, W]) {
            const g = ctx.createRadialGradient(cx + dx, cy, 0, cx + dx, cy, width);
            g.addColorStop(0, 'rgba(255,255,255,0.28)');
            g.addColorStop(1, 'rgba(255,255,255,0)');
            ctx.fillStyle = g;
            ctx.beginPath(); ctx.ellipse(cx + dx, cy, width, width * 0.12, 0, 0, Math.PI * 2); ctx.fill();
        }
    }
    const skyTex = new THREE.CanvasTexture(skyCanvas);
    skyTex.colorSpace = THREE.SRGBColorSpace;
    const sky = new THREE.Mesh(
        new THREE.SphereGeometry(440, 32, 16),
        new THREE.MeshBasicMaterial({ map: skyTex, side: THREE.BackSide, depthWrite: false, fog: false }));
    // Draw the sky LAST among solid objects: the depth test then skips every sky pixel that is
    // already covered by something nearer, so we only pay for the sky you can actually see.
    sky.renderOrder = 10;
    group.add(sky);

    // Layers of landscape around the edge, flat-coloured, each one a ring of triangles that
    // moves with the camera so it always looks far away. From the back: snowy mountains,
    // rolling green hills, a dark band of forest.
    const land = new MeshBuilder();
    const haze = SKY.horizon;
    const up = new THREE.Vector3(0, 1, 0);
    // One ring. height(a) gives the top edge; colorAt(y, top) the colour at a height. Each
    // column is split at fixed heights (`cuts`), so a colour change (the snow line) is level.
    const ring = (radius, steps, height, colorAt, cuts = [], capColor = null, bottom = -4) => {
        const P = (a, y) => new THREE.Vector3(Math.cos(a) * radius, y, Math.sin(a) * radius);
        for (let s = 0; s < steps; s++) {
            const a0 = s / steps * Math.PI * 2, a1 = (s + 1) / steps * Math.PI * 2;
            const h0 = height(a0), h1 = height(a1);
            const c0 = typeof cuts === 'function' ? cuts(a0) : cuts, c1 = typeof cuts === 'function' ? cuts(a1) : cuts;
            const l0 = [bottom, ...c0, Infinity], l1 = [bottom, ...c1, Infinity];
            for (let k = 0; k + 1 < l0.length; k++) {
                const y00 = Math.min(h0, l0[k]), y01 = Math.min(h0, l0[k + 1]);
                const y10 = Math.min(h1, l1[k]), y11 = Math.min(h1, l1[k + 1]);
                if (y00 >= y01 && y10 >= y11) continue;   // both columns end below this level
                // Faces point inwards (towards the camera in the middle).
                const b0 = P(a0, y00), b1 = P(a1, y10), t0 = P(a0, y01), t1 = P(a1, y11);
                // Above the last cut, everything gets `capColor` (snow): one flat colour per face,
                // so the edge of the snow is crisp instead of smeared.
                const cap = capColor && k === l0.length - 2;
                const cb0 = cap ? capColor : colorAt(y00, h0, a0), cb1 = cap ? capColor : colorAt(y10, h1, a1);
                const ct0 = cap ? capColor : colorAt(y01, h0, a0), ct1 = cap ? capColor : colorAt(y11, h1, a1);
                for (const [v, c] of [[b1, cb1], [b0, cb0], [t0, ct0], [b1, cb1], [t0, ct0], [t1, ct1]]) {
                    land.pos.push(v.x, v.y, v.z); land.nor.push(up.x, up.y, up.z);
                    land.col.push(c.r, c.g, c.b); land.uv.push(0, 0);
                }
            }
        }
    };
    // Mountains: separate pointed peaks of different sizes (made up, the same every day),
    // soft mauve-grey rock, snow above a level snow line on the tall ones.
    const rock = col(0x9c8790).lerp(haze, 0.12), rockLow = col(0xb3a4a7).lerp(haze, 0.3), snow = col(0xf7f4ef);
    const mountains = [];
    let ms = 5;
    const mr = () => (ms = (ms * 16807) % 2147483647) / 2147483647;
    for (let k = 0; k < 34; k++) mountains.push({ a: mr() * Math.PI * 2, w: 0.1 + mr() * 0.16, h: 45 + mr() * 85 });
    const SNOW = 78;
    const peaks = a => {
        let h = 24 + 6 * Math.sin(a * 7);
        for (const m of mountains) {
            let d = Math.abs(a - m.a); d = Math.min(d, Math.PI * 2 - d);
            if (d < m.w) h = Math.max(h, m.h * (1 - d / m.w) ** 1.15);
        }
        return h;
    };
    // The snow line wobbles a little, so the caps have ragged lower edges.
    const snowLine = a => SNOW + 5 * Math.sin(a * 37) + 3 * Math.sin(a * 91 + 1);
    ring(430, 900, peaks,
        y => rockLow.clone().lerp(rock, Math.min(1, Math.max(0, y) / 70)),
        a => [30, 60, snowLine(a)], snow);
    // Rolling hills in front of them.
    const hillLight = col(0x9fbf6e).lerp(haze, 0.35), hillDark = col(0x7ea35a).lerp(haze, 0.3);
    ring(395, 180, a => 14 + 8 * Math.sin(a * 4 + 1) + 5 * Math.sin(a * 11 + 0.3) + 2 * Math.sin(a * 23), (y, top) => hillDark.clone().lerp(hillLight, Math.max(0, Math.min(1, y / Math.max(top, 1)))));
    // A band of far-away forest: lots of little pointed tree tops.
    const forest = col(0x36553b).lerp(haze, 0.35);
    ring(370, 900, a => 4 + 2.5 * Math.abs(Math.sin(a * 140)) + 1.5 * Math.abs(Math.sin(a * 233 + 1)) + 1.5 * Math.sin(a * 6), () => forest);
    const landMesh = new THREE.Mesh(land.build(), new THREE.MeshBasicMaterial({ vertexColors: true, fog: false, side: THREE.DoubleSide }));
    landMesh.renderOrder = 9;
    group.add(landMesh);

    scene.add(group);
    return group; // game.js keeps it centred on the camera
}

// ---------- Ground ----------

export function buildGround(scene, points, anisotropy) {
    let minX = Infinity, maxX = -Infinity, minZ = Infinity, maxZ = -Infinity;
    for (const p of points) {
        minX = Math.min(minX, p.x); maxX = Math.max(maxX, p.x);
        minZ = Math.min(minZ, p.z); maxZ = Math.max(maxZ, p.z);
    }
    const size = Math.max(maxX - minX, maxZ - minZ) + 900;
    // Mowed stripes, like the grass at a real circuit. One texture repeat = two 8 m stripes.
    const grass = canvasTexture(256, (ctx, s) => {
        // Soft, sunny, slightly yellow green with only a hint of mowing stripes: calm, so the
        // road and the car stand out.
        ctx.fillStyle = '#93bb63'; ctx.fillRect(0, 0, s / 2, s);
        ctx.fillStyle = '#98c068'; ctx.fillRect(s / 2, 0, s / 2, s);
        const spots = ['#8cb45d', '#9fc56e', '#89b05a', '#9ac26a'];
        for (let i = 0; i < 4000; i++) {
            ctx.fillStyle = spots[i % spots.length];
            ctx.globalAlpha = 0.5;
            ctx.fillRect(Math.random() * s, Math.random() * s, 2, 2);
        }
        ctx.globalAlpha = 1;
    }, { repeat: size / 16, anisotropy });
    // The stripes repeat every 16 m, which you'd notice from far away. So the ground is a grid
    // of 96 x 96 squares and every corner gets its own brightness and tint from a slow "noise"
    // (a few sine waves added up): lush patches, dry patches, no visible repeat. Only ~18k
    // triangles, drawn in one call, and the colours are worked out once.
    const plane = new THREE.PlaneGeometry(size, size, 96, 96);
    const pos = plane.getAttribute('position');
    const colors = new Float32Array(pos.count * 3);
    for (let i = 0; i < pos.count; i++) {
        const x = pos.getX(i), y = pos.getY(i);
        const n = 0.45 * Math.sin(x * 0.011 + y * 0.007) + 0.3 * Math.sin(x * 0.023 - y * 0.031 + 1.3)
            + 0.25 * Math.sin(x * 0.061 + y * 0.047 + 4.1);            // -1 .. 1
        const dry = Math.max(0, Math.sin(x * 0.017 - y * 0.013 + 2.2)) ** 3; // a few sunburnt patches
        const k = 0.96 + 0.06 * n;
        colors[i * 3] = k * (1 + 0.12 * dry);
        colors[i * 3 + 1] = k * (1 + 0.03 * dry);
        colors[i * 3 + 2] = k * (1 - 0.15 * dry);
    }
    plane.setAttribute('color', new THREE.BufferAttribute(colors, 3));
    const ground = new THREE.Mesh(plane, new THREE.MeshLambertMaterial({
        map: grass, vertexColors: true,
        // Nudge the grass a little further away in the depth buffer, so the road (2 cm above it)
        // always wins, even on devices with a less precise depth buffer.
        polygonOffset: true, polygonOffsetFactor: 2, polygonOffsetUnits: 4,
    }));
    ground.rotation.x = -Math.PI / 2;
    ground.position.copy(V((minX + maxX) / 2, (minZ + maxZ) / 2, 0));
    ground.receiveShadow = true;
    // Draw the grass after the track, so the pixels hidden under the road are skipped (see the sky).
    ground.renderOrder = 5;
    scene.add(ground);
}

// ---------- Track ----------

/** Grey grain that is multiplied on top of the vertex colours (road, kerbs, gravel, barriers). */
function detailTexture(anisotropy) {
    return canvasTexture(512, (ctx, s) => {
        ctx.fillStyle = '#dedede';
        ctx.fillRect(0, 0, s, s);
        // Big soft blotches first (patched, worn tarmac), then fine grain (the stones in it).
        for (let i = 0; i < 60; i++) {
            const x = Math.random() * s, y = Math.random() * s, r = 20 + Math.random() * 60;
            const light = Math.random() < 0.5;
            const g = ctx.createRadialGradient(x, y, 0, x, y, r);
            g.addColorStop(0, light ? 'rgba(255,255,255,0.07)' : 'rgba(0,0,0,0.05)');
            g.addColorStop(1, 'rgba(0,0,0,0)');
            ctx.fillStyle = g;
            ctx.fillRect(x - r, y - r, r * 2, r * 2);
        }
        // Kept subtle: the look is clean and flat, the grain only stops big areas looking plastic.
        const shades = ['#d0d0d0', '#f0f0f0', '#c8c8c8', '#fafafa', '#dadada'];
        for (let i = 0; i < 40000; i++) {
            ctx.fillStyle = shades[i % shades.length];
            const size = Math.random() < 0.9 ? 1 + Math.random() : 2 + Math.random() * 1.5;
            ctx.fillRect(Math.random() * s, Math.random() * s, size, size);
        }
    }, { srgb: false, anisotropy });
}

export function buildTrack(scene, track, frames, anisotropy) {
    const { halfWidth: hw, barrierMargin: margin, corners, kerbWidth: kw } = track;
    const n = frames.length;
    const inCorner = i => corners[i] !== 0 || corners[(i + 1) % n] !== 0;
    const outsideOf = (i, side) => corners[i] === -side || corners[(i + 1) % n] === -side;

    const surfaceMat = new THREE.MeshLambertMaterial({ map: detailTexture(anisotropy), vertexColors: true });

    // Warm, light grey asphalt, cream white and a brick red: soft colours that sit well together.
    const asphalt = col(0x9b958e), rubber = col(0x8d8782), white = col(0xf1ece0), red = col(0xc23b2f);
    const gravel = col(0xdcc89e);
    const wood = col(0x7a5a3e), woodDark = col(0x5e4430), log = col(0x8a6a48), logEnd = col(0xd8b98a);

    for (let start = 0; start < n; start += CHUNK) {
        // Road, lines, kerbs, gravel and barriers of this piece of track all go into one mesh.
        const surface = new MeshBuilder(), barriers = surface;
        for (let i = start; i < Math.min(n, start + CHUNK); i++) {
            const f0 = frames[i], f1 = frames[(i + 1) % n];
            const w0 = 1 + 0.05 * wobble(i), w1 = 1 + 0.05 * wobble(i + 1);
            const strip = (from, to, y0, y1, color, k0, k1, uv = 4) =>
                // Corners in counter-clockwise order seen from above, so the face points up.
                surface.quad(at(f0, from, y0), at(f0, to, y1), at(f1, to, y1), at(f1, from, y0), color, k0 * w0, k1 * w0, k1 * w1, k0 * w1, uv);
            // Asphalt: a little darker in the middle where the karts drive (rubber), lighter at the edges.
            strip(-hw + LINE, -hw * 0.3, 0.02, 0.02, asphalt, 1, rubber.r / asphalt.r);
            strip(-hw * 0.3, hw * 0.3, 0.02, 0.02, rubber, 1, 1);
            strip(hw * 0.3, hw - LINE, 0.02, 0.02, rubber, 1, asphalt.r / rubber.r);
            // White lines: the track limits.
            strip(-hw, -hw + LINE, 0.025, 0.025, white, 1, 1);
            strip(hw - LINE, hw, 0.025, 0.025, white, 1, 1);

            for (const side of [-1, 1]) {
                const s = (a, b) => side < 0 ? [-b, -a] : [a, b];
                // Kerbs on corners, 2 m red/white blocks, sloping up a little towards the outside.
                if (inCorner(i)) {
                    const [a, b] = s(hw, hw + kw);
                    const color = Math.floor(i / 2) % 2 === 0 ? red : white;   // 4 m blocks
                    side < 0 ? strip(a, b, 0.07, 0.03, color, 0.9, 1, 2) : strip(a, b, 0.03, 0.07, color, 1, 0.9, 2);
                }
                // Gravel traps on the outside of corners.
                if (outsideOf(i, side)) {
                    const [a, b] = s(hw + kw, hw + margin);
                    strip(a, b, 0.015, 0.015, gravel, 1, 1, 1.5);
                }

                // Barriers. The kart bounces off a wall at `inner` (see the C# physics); this is
                // only what it looks like: a country circuit. Wooden post-and-rail fences, and on
                // the outside of corners, where you'd hit it hardest, a pile of logs.
                const inner = hw + margin, H = BARRIER_HEIGHT;
                const p = (f, d, y) => at(f, side * d, y);
                // A frame part of the way from f0 to f1 (for posts that sit between track points).
                const mid = t => ({ x: f0.x + (f1.x - f0.x) * t, z: f0.z + (f1.z - f0.z) * t, rx: f0.rx + (f1.rx - f0.rx) * t, rz: f0.rz + (f1.rz - f0.rz) * t });
                // On the left side everything is mirrored, so flip the corner order to keep faces pointing out.
                const face = (a, b, c, d, color, k) => side > 0
                    ? barriers.quad(a, b, c, d, color, k[0], k[1], k[2], k[3], 2)
                    : barriers.quad(b, a, d, c, color, k[1], k[0], k[3], k[2], 2);
                const front = (g0, g1, d, y0, y1, color, kb = 1, kt = 1) => face(p(g0, d, y0), p(g0, d, y1), p(g1, d, y1), p(g1, d, y0), color, [kb, kt, kt, kb]);
                const back = (g0, g1, d, y0, y1, color, kb = 1, kt = 1) => face(p(g1, d, y0), p(g1, d, y1), p(g0, d, y1), p(g0, d, y0), color, [kb, kt, kt, kb]);
                const lid = (g0, g1, d0, d1, y, color, k = 1) => face(p(g0, d0, y), p(g0, d1, y), p(g1, d1, y), p(g1, d0, y), color, [k, k, k, k]);

                if (outsideOf(i, side)) {
                    // Logs: three round-ish (6-sided) logs lying along the track, two below, one on top.
                    for (const [dc, yc, r] of [[inner + 0.3, 0.3, 0.3], [inner + 0.9, 0.3, 0.3], [inner + 0.6, 0.8, 0.28]]) {
                        for (let k = 0; k < 6; k++) {
                            const t0 = k / 6 * Math.PI * 2, t1 = (k + 1) / 6 * Math.PI * 2;
                            const d0 = dc + Math.cos(t0) * r, y0 = yc + Math.sin(t0) * r, d1 = dc + Math.cos(t1) * r, y1 = yc + Math.sin(t1) * r;
                            if (y0 < 0 && y1 < 0) continue;
                            const light = 0.8 + 0.25 * Math.sin((t0 + t1) / 2);    // lighter on top
                            // Going round the log the outward faces are (d0,y0)->(d1,y1) seen from outside.
                            face(p(f0, d1, y1), p(f0, d0, y0), p(f1, d0, y0), p(f1, d1, y1), (i + k) % 7 === 0 ? logEnd : log, [light, light, light, light]);
                        }
                    }
                } else {
                    // Fence: two flat rails and a post every 2 m.
                    for (const [y0, y1] of [[0.45, 0.62], [0.85, 1.02]]) {
                        front(f0, f1, inner, y0, y1, wood, 0.85, 1);
                        lid(f0, f1, inner, inner + 0.05, y1, wood, 1.15);
                        back(f0, f1, inner + 0.05, y0, y1, woodDark, 0.8, 0.9);
                    }
                    const g0 = mid(0.42), g1 = mid(0.58), d0 = inner + 0.05, d1 = inner + 0.2;
                    front(g0, g1, d0, 0, H, woodDark, 0.7, 1);
                    back(g0, g1, d1, 0, H, woodDark, 0.7, 1);
                    face(p(g1, d0, 0), p(g1, d0, H), p(g1, d1, H), p(g1, d1, 0), woodDark, [0.6, 0.85, 0.85, 0.6]);
                    face(p(g0, d1, 0), p(g0, d1, H), p(g0, d0, H), p(g0, d0, 0), woodDark, [0.6, 0.85, 0.85, 0.6]);
                    lid(g0, g1, d0, d1, H, wood, 1.1);
                }
            }
        }
        const chunk = new THREE.Mesh(surface.build(), surfaceMat);
        chunk.castShadow = chunk.receiveShadow = true;   // the barriers cast shadows on the road
        scene.add(chunk);
    }
}

/** Chequered line, starting grid boxes and the gantry with start lights. Returns the lights. */
export function buildStart(scene, track, frames) {
    const { halfWidth: hw, barrierMargin: margin } = track;
    const n = frames.length;
    const paint = new MeshBuilder();
    const white = col(0xf4f4f4), black = col(0x161616);

    // Chequered line: 2 rows of squares across the road.
    const f = frames[0];
    const cols = 12, depth = 1.6, w = hw * 2 / cols;
    const along = (fr, d, s, y) => V(fr.x + fr.rx * d + fr.fx * s, fr.z + fr.rz * d + fr.fz * s, y);
    for (let r = 0; r < 2; r++) for (let c = 0; c < cols; c++) {
        const d0 = -hw + c * w, d1 = d0 + w, s0 = -depth / 2 + r * depth / 2, s1 = s0 + depth / 2;
        paint.quad(along(f, d0, s0, 0.03), along(f, d1, s0, 0.03), along(f, d1, s1, 0.03), along(f, d0, s1, 0.03),
            (r + c) % 2 === 0 ? black : white);
    }
    // Grid boxes behind the line, like an F1 starting grid.
    for (let slot = 0; slot < 6; slot++) {
        const back = 8 + slot * 8;
        const g = frames[(n - Math.round(back / 2) + n) % n];
        const across = (slot % 2 === 0 ? -1 : 1) * hw * 0.45;
        const box = (d0, d1, s0, s1) => paint.quad(along(g, d0, s0, 0.03), along(g, d1, s0, 0.03), along(g, d1, s1, 0.03), along(g, d0, s1, 0.03), white);
        box(across - 1.2, across + 1.2, -0.12, 0.12);
        box(across - 1.3, across - 1.05, -1.2, 0);
        box(across + 1.05, across + 1.3, -1.2, 0);
    }
    const paintMesh = new THREE.Mesh(paint.build(), new THREE.MeshLambertMaterial({ vertexColors: true }));
    paintMesh.receiveShadow = true;
    scene.add(paintMesh);

    // Gantry over the line, with five start lights.
    const group = new THREE.Group();
    group.position.copy(V(f.x, f.z, 0));
    group.rotation.y = -Math.atan2(f.fx, f.fz);
    const postX = hw + margin + BARRIER_THICKNESS + 0.4;
    const frame = mergeParts([
        { geo: new THREE.BoxGeometry(0.45, 5.6, 0.45), color: 0xe8e8e8, pos: [-postX, 2.8, 0] },
        { geo: new THREE.BoxGeometry(0.45, 5.6, 0.45), color: 0xe8e8e8, pos: [postX, 2.8, 0] },
        { geo: new THREE.BoxGeometry(postX * 2 + 0.45, 0.2, 0.5), color: 0xd0d0d0, pos: [0, 4.55, 0] },
        { geo: new THREE.BoxGeometry(2.6, 0.7, 0.35), color: 0x1a1a1a, pos: [0, 6.15, 0] },
    ]);
    const gantry = new THREE.Mesh(frame, new THREE.MeshLambertMaterial({ vertexColors: true }));
    gantry.castShadow = true;
    group.add(gantry);

    const banner = canvasTexture(512, (ctx, s) => {
        const g = ctx.createLinearGradient(0, 0, 0, s);
        g.addColorStop(0, '#e83a2e'); g.addColorStop(1, '#b51f1a');
        ctx.fillStyle = g; ctx.fillRect(0, 0, s, s);
        ctx.fillStyle = '#fff'; ctx.font = `900 ${s * 0.55}px system-ui, sans-serif`;
        ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
        ctx.fillText('DAILY KART CUP', s / 2, s / 2, s * 0.94);
    });
    banner.repeat.set(1, 1);
    // One material for the whole box (a box with a different material per side costs one
    // draw call per material). The ends and top just show a stretched bit of the red banner.
    const bannerMesh = new THREE.Mesh(new THREE.BoxGeometry(postX * 2 + 0.45, 1.1, 0.3), new THREE.MeshLambertMaterial({ map: banner }));
    bannerMesh.position.set(0, 5.25, 0);
    bannerMesh.castShadow = true;
    group.add(bannerMesh);

    // Five start lights facing the drivers (who come from +z in this group's space), as one
    // mesh: game.js just changes its colour (red, green or off).
    const lightGeo = mergeParts([0, 1, 2, 3, 4].map(i => ({ geo: new THREE.CircleGeometry(0.2, 12), color: 0xffffff, pos: [(i - 2) * 0.5, 6.15, 0.19] })));
    const lights = new THREE.Mesh(lightGeo, new THREE.MeshBasicMaterial({ color: 0x2a0a0a }));
    group.add(lights);
    scene.add(group);
    return lights;
}

/**
 * A grandstand full of fans next to the start straight, on whichever side has room.
 * Returns the area it covers so trees can stay out of it, or null if there was no room.
 */
export function buildGrandstand(scene, track, frames) {
    const { halfWidth: hw, barrierMargin: margin } = track;
    const n = frames.length;
    const length = 26, depth = 9, gap = hw + margin + BARRIER_THICKNESS + 3;
    // Centre it a little after the start line.
    const f = frames[6 % n];
    const clear = (x, z) => {
        for (const p of frames) if (Math.hypot(p.x - x, p.z - z) < hw + margin + 2) return false;
        return true;
    };
    for (const side of [1, -1]) {
        const d0 = gap, d1 = gap + depth;
        const corners = [];
        for (const s of [-length / 2, length / 2]) for (const d of [d0, d1]) {
            corners.push([f.x + f.rx * side * d + f.fx * s, f.z + f.rz * side * d + f.fz * s]);
        }
        if (!corners.every(([x, z]) => clear(x, z))) continue;

        // Build in local space: x along the straight, z away from the road (+z), y up.
        const parts = [];
        const tiers = 6, tierDepth = 1.2, tierRise = 0.6;
        for (let t = 0; t < tiers; t++) {
            parts.push({ geo: new THREE.BoxGeometry(length, 0.6 + t * tierRise, tierDepth), color: t % 2 ? 0xbfc4cc : 0xd5d9e0, pos: [0, (0.6 + t * tierRise) / 2, 1 + t * tierDepth] });
        }
        const backZ = 1 + tiers * tierDepth;
        parts.push({ geo: new THREE.BoxGeometry(length, 6.5, 0.3), color: 0x9aa1ab, pos: [0, 3.25, backZ] });
        for (const x of [-length / 2 + 0.3, 0, length / 2 - 0.3]) {
            parts.push({ geo: new THREE.BoxGeometry(0.3, 7, 0.3), color: 0x8a919b, pos: [x, 3.5, 0.6] });
        }
        parts.push({ geo: new THREE.BoxGeometry(length + 1, 0.3, backZ + 0.6), color: 0xb24a36, pos: [0, 7.1, backZ / 2], rot: [-0.08, 0, 0] });
        // Flags along the back of the roof: they catch the eye as you blast down the straight.
        const flagColors = [0xc0583f, 0xe0bf63, 0x5a7ea6, 0x6f9460, 0xefe9dc];
        for (let i = 0; i < 7; i++) {
            const x = -length / 2 + 1 + i * (length - 2) / 6;
            parts.push({ geo: new THREE.CylinderGeometry(0.05, 0.05, 3, 5), color: 0xdddddd, pos: [x, 8.7, backZ] });
            parts.push({ geo: new THREE.BoxGeometry(1.1, 0.7, 0.04), color: flagColors[i % flagColors.length], pos: [x + 0.6, 9.8, backZ], rot: [0, 0.25, 0] });
        }
        // Sponsor stripe along the front of the roof.
        parts.push({ geo: new THREE.BoxGeometry(length + 1, 0.45, 0.1), color: 0xe0bf63, pos: [0, 6.95, -0.25] });
        const stand = new THREE.Mesh(mergeParts(parts), new THREE.MeshLambertMaterial({ vertexColors: true }));
        stand.castShadow = stand.receiveShadow = true;

        // Fans: one InstancedMesh (one draw call) for all of them, each with its own shirt colour.
        const shirts = [0xc0583f, 0x5a7ea6, 0xe0bf63, 0xefe9dc, 0x6f9460, 0xd08a4c, 0x8a6a8f].map(c => new THREE.Color(c));
        const perTier = 30;
        const fans = new THREE.InstancedMesh(new THREE.BoxGeometry(0.45, 0.8, 0.35), new THREE.MeshLambertMaterial(), tiers * perTier);
        const m = new THREE.Matrix4();
        let k = 0;
        for (let t = 0; t < tiers; t++) for (let i = 0; i < perTier; i++) {
            const x = -length / 2 + 0.6 + (i + Math.random() * 0.5) * (length - 1.2) / perTier;
            m.makeTranslation(x, 0.6 + t * tierRise + 0.4, 1.1 + t * tierDepth);
            fans.setMatrixAt(k, m);
            fans.setColorAt(k, shirts[(Math.random() * shirts.length) | 0]);
            k++;
        }
        fans.computeBoundingSphere();

        const group = new THREE.Group();
        group.add(stand, fans);
        const origin = V(f.x + f.rx * side * d0, f.z + f.rz * side * d0, 0);
        group.position.copy(origin);
        // Local +z must point away from the road: the world direction (side * right).
        const ax = f.rx * side, az = f.rz * side;   // world x/z
        group.rotation.y = Math.atan2(ax, -az);     // three: local +z -> (sin, cos) of rotation
        scene.add(group);
        const cx = f.x + f.rx * side * (d0 + depth / 2), cz = f.z + f.rz * side * (d0 + depth / 2);
        return { x: cx, z: cz, radius: Math.hypot(length / 2, depth / 2) + 2, side };
    }
    return null;
}

// ---------- Trees ----------

/**
 * Trees as InstancedMeshes: one geometry drawn many times in one call, each copy with its own
 * position, size and tint. The trees are grouped into 120 m squares so that trees out of view
 * (and out of the shadow area) are skipped as a group.
 */
export function buildTrees(scene, trees, ...keepOut) {
    const trunk = 0x6e4a32;
    // Flat-shaded, simple shapes in a calm palette: dark pines and golden poplars.
    // A pine is a trunk and three stacked cones; a poplar is a tall, narrow, pointed crown.
    const pine = mergeParts([
        { geo: new THREE.CylinderGeometry(0.16, 0.24, 1.6, 6), color: trunk, pos: [0, 0.8, 0] },
        { geo: new THREE.ConeGeometry(1.9, 3.0, 7), color: 0x2c4f3a, pos: [0, 2.6, 0], flat: true, shadeBottom: 0.35 },
        { geo: new THREE.ConeGeometry(1.45, 2.7, 7), color: 0x30573f, pos: [0, 4.0, 0], flat: true, shadeBottom: 0.3 },
        { geo: new THREE.ConeGeometry(0.95, 2.4, 7), color: 0x355e44, pos: [0, 5.3, 0], flat: true, shadeBottom: 0.25 },
    ]);
    const poplar = mergeParts([
        { geo: new THREE.CylinderGeometry(0.14, 0.2, 1.4, 6), color: trunk, pos: [0, 0.7, 0] },
        // A sphere stretched tall, with a cone on top for the pointed tip.
        { geo: new THREE.IcosahedronGeometry(1.0, 1), color: 0xd4a043, pos: [0, 3.2, 0], scale: [1.05, 2.3, 1.05], flat: true, shadeBottom: 0.35 },
        { geo: new THREE.ConeGeometry(0.75, 1.6, 7), color: 0xdcae52, pos: [0, 5.6, 0], flat: true },
    ]);
    const material = new THREE.MeshLambertMaterial({ vertexColors: true });

    // Extra pines further out, beyond everything the C# side placed (which stays near the
    // track), so the circuit sits in a forest clearing. Cheap: no shadows, far away.
    let minX = Infinity, maxX = -Infinity, minZ = Infinity, maxZ = -Infinity;
    const count = trees.length / 4;
    for (let i = 0; i < count; i++) {
        minX = Math.min(minX, trees[i * 4]); maxX = Math.max(maxX, trees[i * 4]);
        minZ = Math.min(minZ, trees[i * 4 + 1]); maxZ = Math.max(maxZ, trees[i * 4 + 1]);
    }
    const list = [];
    for (let i = 0; i < count; i++) list.push([trees[i * 4], trees[i * 4 + 1], trees[i * 4 + 2], trees[i * 4 + 3], true]);
    if (count > 0) {
        const cx = (minX + maxX) / 2, cz = (minZ + maxZ) / 2, rx = (maxX - minX) / 2, rz = (maxZ - minZ) / 2;
        for (let i = 0; i < 420; i++) {
            const h1 = Math.abs(Math.sin(i * 91.7) * 43758.5453) % 1, h2 = Math.abs(Math.sin(i * 17.3 + 4) * 23421.631) % 1;
            const a = h1 * Math.PI * 2, out = 15 + h2 * 110;
            const x = cx + Math.cos(a) * (rx + out), z = cz + Math.sin(a) * (rz + out);
            list.push([x, z, 1.0 + h2 * 0.8, h1 < 0.8 ? 0 : 1, false]);
        }
    }

    const CELL = 120;
    const cells = new Map();
    for (const t of list) {
        const [x, z, , variant, near] = t;
        if (keepOut.some(a => a && Math.hypot(x - a.x, z - a.z) < a.radius)) continue;
        const key = `${Math.floor(x / CELL)},${Math.floor(z / CELL)},${variant},${near}`;
        if (!cells.has(key)) cells.set(key, []);
        cells.get(key).push(t);
    }

    const m = new THREE.Matrix4(), q = new THREE.Quaternion(), s = new THREE.Vector3(), up = new THREE.Vector3(0, 1, 0);
    const tint = new THREE.Color();
    for (const group of cells.values()) {
        const mesh = new THREE.InstancedMesh(group[0][3] === 0 ? pine : poplar, material, group.length);
        group.forEach(([x, z, size], i) => {
            const hash = Math.abs(Math.sin(x * 12.9898 + z * 78.233) * 43758.5453) % 1;
            q.setFromAxisAngle(up, hash * Math.PI * 2);
            s.set(size, size * (0.9 + hash * 0.3), size);
            m.compose(V(x, z, 0), q, s);
            mesh.setMatrixAt(i, m);
            // Slightly different shade per tree so the forest doesn't look copy-pasted.
            tint.setRGB(0.88 + hash * 0.2, 0.9 + hash * 0.15, 0.88 + (1 - hash) * 0.15);
            mesh.setColorAt(i, tint);
        });
        mesh.computeBoundingSphere();
        mesh.castShadow = group[0][4];
        mesh.receiveShadow = false;
        scene.add(mesh);
    }
}

/** Soft dark spot used under karts (looks grounded even when real shadows are off). */
export const blobTexture = () => softDot(64, 0.2);
