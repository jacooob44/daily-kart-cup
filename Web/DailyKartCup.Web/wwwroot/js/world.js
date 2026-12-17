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
    top: new THREE.Color(0x2a78dc),
    horizon: new THREE.Color(0xb4d8f4),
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

    // A big ball around the camera with the sky painted on the inside: a gradient, a glow
    // around the sun and some clouds. It is all painted ONCE into a texture, so drawing the
    // sky costs one texture read per pixel. (Clouds as separate see-through sprites looked the
    // same but cost about 20% of the frame on slow devices, because of the overdraw.)
    const W = 1024, H = 256;
    const skyCanvas = document.createElement('canvas');
    skyCanvas.width = W; skyCanvas.height = H;
    const ctx = skyCanvas.getContext('2d');
    // v = 0 at the top of the texture is straight up, v = 0.5 is the horizon (SphereGeometry UVs).
    const grad = ctx.createLinearGradient(0, 0, 0, H / 2);
    grad.addColorStop(0, '#' + SKY.top.getHexString());
    // Most of what you see is low in the sky, so keep the blue strong until close to the horizon.
    grad.addColorStop(0.55, '#' + SKY.top.clone().lerp(SKY.horizon, 0.15).getHexString());
    grad.addColorStop(0.85, '#' + SKY.top.clone().lerp(SKY.horizon, 0.55).getHexString());
    grad.addColorStop(1, '#' + SKY.horizon.getHexString());
    ctx.fillStyle = grad;
    ctx.fillRect(0, 0, W, H / 2);
    ctx.fillStyle = '#' + SKY.horizon.getHexString();
    ctx.fillRect(0, H / 2, W, H / 2);
    // Sun glow: find where the sun direction lands on the texture.
    const sunU = (Math.atan2(SUN_DIRECTION.z, -SUN_DIRECTION.x) / (Math.PI * 2) + 1) % 1;
    const sunV = Math.acos(SUN_DIRECTION.y) / Math.PI;
    const glow = ctx.createRadialGradient(sunU * W, sunV * H, 0, sunU * W, sunV * H, H * 0.35);
    glow.addColorStop(0, 'rgba(255,248,225,0.95)');
    glow.addColorStop(0.08, 'rgba(255,240,200,0.6)');
    glow.addColorStop(1, 'rgba(255,240,200,0)');
    ctx.fillStyle = glow;
    ctx.fillRect(0, 0, W, H / 2);
    // Clouds: clusters of soft white blobs in a band above the horizon.
    let seed = 7;
    const rand = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
    for (let c = 0; c < 8; c++) {
        const cx = rand() * W, cy = H * (0.28 + rand() * 0.14), width = 30 + rand() * 50;
        for (let b = 0; b < 7; b++) {
            const x = cx + (rand() - 0.5) * width, y = cy + (rand() - 0.5) * width * 0.12, r = width * (0.15 + rand() * 0.2);
            for (const dx of [-W, 0, W]) {   // wrap around the seam
                const g = ctx.createRadialGradient(x + dx, y, 0, x + dx, y, r);
                g.addColorStop(0, 'rgba(255,255,255,0.5)');
                g.addColorStop(1, 'rgba(255,255,255,0)');
                ctx.fillStyle = g;
                ctx.beginPath(); ctx.ellipse(x + dx, y, r, r * 0.45, 0, 0, Math.PI * 2); ctx.fill();
            }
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

    // Two rings of hills: far ones bluer (air makes distant things look blue), near ones greener.
    const hills = new MeshBuilder();
    const ring = (radius, base, amp, seed, colorTop, colorBottom, bumps = 0) => {
        const steps = bumps ? 360 : 96;
        const height = a => base + amp * (0.55 * Math.sin(a * 3 + seed) + 0.3 * Math.sin(a * 7 + seed * 2.3) + 0.15 * Math.sin(a * 17 + seed))
            + bumps * (Math.abs(Math.sin(a * 90 + seed)) + 0.6 * Math.abs(Math.sin(a * 157 + seed * 3)));   // tree tops
        for (let s = 0; s < steps; s++) {
            const a0 = s / steps * Math.PI * 2, a1 = (s + 1) / steps * Math.PI * 2;
            const p0 = new THREE.Vector3(Math.cos(a0) * radius, -4, Math.sin(a0) * radius);
            const p1 = new THREE.Vector3(Math.cos(a1) * radius, -4, Math.sin(a1) * radius);
            const t0 = p0.clone().setY(height(a0)), t1 = p1.clone().setY(height(a1));
            // Faces point inwards (towards the camera in the middle).
            hills.quad(p1, p0, t0, t1, colorBottom, 1);
            const n = hills.col.length;
            // Top two corners of the last quad get the top colour.
            for (const vi of [2, 4, 5]) {
                const i = n - 18 + vi * 3;
                hills.col[i] = colorTop.r; hills.col[i + 1] = colorTop.g; hills.col[i + 2] = colorTop.b;
            }
        }
    };
    const haze = SKY.horizon;
    ring(425, 30, 22, 0.3, col(0x8fb3cf).lerp(haze, 0.35), haze);
    ring(395, 16, 14, 2.1, col(0x5a8f5e).lerp(haze, 0.35), haze);
    // A dark, bumpy band just above the horizon: a far-away forest edge. Gives the view depth.
    ring(370, 3, 4.5, 5.3, col(0x2e5a36).lerp(haze, 0.3), col(0x3d6a40).lerp(haze, 0.4), 1.6);
    const hillMesh = new THREE.Mesh(hills.build(), new THREE.MeshBasicMaterial({ vertexColors: true, fog: false, side: THREE.DoubleSide }));
    hillMesh.renderOrder = 9;
    group.add(hillMesh);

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
        // A deep, slightly blue-green: reads as healthy grass and doesn't fight with the
        // red kerbs and the car for attention (the old lime green did).
        ctx.fillStyle = '#4d8c3b'; ctx.fillRect(0, 0, s / 2, s);
        ctx.fillStyle = '#579741'; ctx.fillRect(s / 2, 0, s / 2, s);
        const spots = ['#447f34', '#62a24a', '#3f7830', '#5a9a44'];
        for (let i = 0; i < 6000; i++) {
            ctx.fillStyle = spots[i % spots.length];
            ctx.globalAlpha = 0.5;
            ctx.fillRect(Math.random() * s, Math.random() * s, 1.5, 1.5);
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
        const k = 0.94 + 0.1 * n;
        colors[i * 3] = k * (1 + 0.22 * dry);
        colors[i * 3 + 1] = k * (1 + 0.04 * dry);
        colors[i * 3 + 2] = k * (1 - 0.25 * dry);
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
            g.addColorStop(0, light ? 'rgba(255,255,255,0.10)' : 'rgba(0,0,0,0.08)');
            g.addColorStop(1, 'rgba(0,0,0,0)');
            ctx.fillStyle = g;
            ctx.fillRect(x - r, y - r, r * 2, r * 2);
        }
        const shades = ['#bdbdbd', '#f2f2f2', '#adadad', '#ffffff', '#cccccc', '#9a9a9a'];
        for (let i = 0; i < 60000; i++) {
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

    const asphalt = col(0x55585f), rubber = col(0x404247), white = col(0xf4f4f4), red = col(0xd4202a);
    const gravel = col(0xd2bc8c);
    const tyre = col(0x232326), tyreRing = col(0x3a3a3f), steel = col(0xc3cad3), post = col(0x7d848e);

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
                    const color = i % 2 === 0 ? red : white;
                    side < 0 ? strip(a, b, 0.07, 0.03, color, 0.9, 1, 2) : strip(a, b, 0.03, 0.07, color, 1, 0.9, 2);
                }
                // Gravel traps on the outside of corners.
                if (outsideOf(i, side)) {
                    const [a, b] = s(hw + kw, hw + margin);
                    strip(a, b, 0.015, 0.015, gravel, 1, 1, 1.5);
                }

                // Barriers. The kart bounces off a wall at `inner` (see the C# physics); this is
                // only what it looks like. Outside of corners, where you'd hit it hardest: a tyre
                // wall wrapped in a red/white belt, like at a real circuit. Everywhere else:
                // steel rails (Armco) on posts, which you can see through underneath, so the
                // circuit feels open instead of walled in.
                const inner = hw + margin, outer = inner + BARRIER_THICKNESS, H = BARRIER_HEIGHT;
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
                    // Tyre wall: belt on the front (red/white in 4 m panels), black tyres on top and behind.
                    const belt = Math.floor(i / 2) % 2 === 0 ? red : white;
                    front(f0, f1, inner, 0, H * 0.5, belt, 0.55, 1);
                    front(f0, f1, inner, H * 0.5, H, belt, 1, 0.9);
                    lid(f0, f1, inner, outer, H, tyre, 1);
                    // Tyre rows on top: a lighter ring between two dark ones reads as round tyres.
                    lid(f0, f1, inner + 0.12, inner + 0.22, H + 0.002, tyreRing, 1);
                    lid(f0, f1, outer - 0.22, outer - 0.12, H + 0.002, tyreRing, 1);
                    back(f0, f1, outer, 0, H, tyre, 0.5, 1);
                } else {
                    // Armco: two pressed-steel rails. Each rail is two strips, lit differently,
                    // which fakes the W-shaped profile.
                    for (const [y0, y1] of [[0.32, 0.62], [0.72, 1.02]]) {
                        const ym = (y0 + y1) / 2;
                        front(f0, f1, inner, y0, ym, steel, 0.7, 1.12);
                        front(f0, f1, inner, ym, y1, steel, 1.12, 0.78);
                        lid(f0, f1, inner, inner + 0.06, y1, steel, 1.15);
                        back(f0, f1, inner + 0.06, y0, y1, steel, 0.6, 0.8);
                    }
                    // A post every 2 m (one per track segment), behind the rails.
                    const g0 = mid(0.45), g1 = mid(0.55), d0 = inner + 0.06, d1 = inner + 0.2;
                    front(g0, g1, d1, 0, H - 0.05, post, 0.45, 0.9);   // seen through the gap from the road
                    back(g0, g1, d0 + 0.14, 0, H - 0.05, post, 0.45, 0.9);
                    face(p(g1, d0, 0), p(g1, d0, H - 0.05), p(g1, d1, H - 0.05), p(g1, d1, 0), post, [0.5, 0.8, 0.8, 0.5]);
                    face(p(g0, d1, 0), p(g0, d1, H - 0.05), p(g0, d0, H - 0.05), p(g0, d0, 0), post, [0.5, 0.8, 0.8, 0.5]);
                    lid(g0, g1, d0, d1, H - 0.05, post, 1);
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
        parts.push({ geo: new THREE.BoxGeometry(length + 1, 0.3, backZ + 0.6), color: 0xd92626, pos: [0, 7.1, backZ / 2], rot: [-0.08, 0, 0] });
        // Flags along the back of the roof: they catch the eye as you blast down the straight.
        const flagColors = [0xe8412c, 0xffd23f, 0x2b6fd6, 0x2fa84f, 0xf4f4f4];
        for (let i = 0; i < 7; i++) {
            const x = -length / 2 + 1 + i * (length - 2) / 6;
            parts.push({ geo: new THREE.CylinderGeometry(0.05, 0.05, 3, 5), color: 0xdddddd, pos: [x, 8.7, backZ] });
            parts.push({ geo: new THREE.BoxGeometry(1.1, 0.7, 0.04), color: flagColors[i % flagColors.length], pos: [x + 0.6, 9.8, backZ], rot: [0, 0.25, 0] });
        }
        // Sponsor stripe along the front of the roof.
        parts.push({ geo: new THREE.BoxGeometry(length + 1, 0.45, 0.1), color: 0xffd23f, pos: [0, 6.95, -0.25] });
        const stand = new THREE.Mesh(mergeParts(parts), new THREE.MeshLambertMaterial({ vertexColors: true }));
        stand.castShadow = stand.receiveShadow = true;

        // Fans: one InstancedMesh (one draw call) for all of them, each with its own shirt colour.
        const shirts = [0xe8412c, 0x2b6fd6, 0xffd23f, 0xf4f4f4, 0x2fa84f, 0xff8a1f, 0x7a3fd1].map(c => new THREE.Color(c));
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
    const trunk = 0x7a4f31;
    // Soft, rounded shapes with smooth shading (not faceted): a fuller, friendlier look.
    // A pine is four stacked cones; a leafy tree is a cluster of round blobs, lighter on top.
    const pine = mergeParts([
        { geo: new THREE.CylinderGeometry(0.18, 0.28, 2.0, 7), color: trunk, pos: [0, 1.0, 0] },
        { geo: new THREE.ConeGeometry(1.9, 2.4, 10), color: 0x22603a, pos: [0, 2.6, 0], shadeBottom: 0.45 },
        { geo: new THREE.ConeGeometry(1.55, 2.2, 10), color: 0x286c40, pos: [0, 3.7, 0], shadeBottom: 0.4 },
        { geo: new THREE.ConeGeometry(1.15, 2.0, 10), color: 0x2f7746, pos: [0, 4.7, 0], shadeBottom: 0.35 },
        { geo: new THREE.ConeGeometry(0.7, 1.6, 10), color: 0x37824d, pos: [0, 5.6, 0], shadeBottom: 0.3 },
    ]);
    const round = mergeParts([
        { geo: new THREE.CylinderGeometry(0.2, 0.32, 2.8, 7), color: trunk, pos: [0, 1.4, 0] },
        { geo: new THREE.CylinderGeometry(0.08, 0.12, 1.2, 5), color: trunk, pos: [0.4, 2.7, 0], rot: [0, 0, -0.6] },
        { geo: new THREE.IcosahedronGeometry(1.6, 1), color: 0x3f7f2e, pos: [0, 3.6, 0], scale: [1.1, 0.95, 1.1], shadeBottom: 0.5 },
        { geo: new THREE.IcosahedronGeometry(1.25, 1), color: 0x4a8c33, pos: [1.0, 4.1, 0.3], shadeBottom: 0.4 },
        { geo: new THREE.IcosahedronGeometry(1.2, 1), color: 0x468831, pos: [-0.9, 4.0, -0.4], shadeBottom: 0.4 },
        { geo: new THREE.IcosahedronGeometry(1.1, 1), color: 0x58a03c, pos: [0.1, 4.9, 0.1], shadeBottom: 0.3 },
    ]);
    const material = new THREE.MeshLambertMaterial({ vertexColors: true });

    const CELL = 120;
    const cells = new Map();
    const count = trees.length / 4;
    for (let i = 0; i < count; i++) {
        const x = trees[i * 4], z = trees[i * 4 + 1], size = trees[i * 4 + 2], variant = trees[i * 4 + 3];
        if (keepOut.some(a => a && Math.hypot(x - a.x, z - a.z) < a.radius)) continue;
        const key = `${Math.floor(x / CELL)},${Math.floor(z / CELL)},${variant}`;
        if (!cells.has(key)) cells.set(key, []);
        cells.get(key).push([x, z, size, variant]);
    }

    const m = new THREE.Matrix4(), q = new THREE.Quaternion(), s = new THREE.Vector3(), up = new THREE.Vector3(0, 1, 0);
    const tint = new THREE.Color();
    for (const list of cells.values()) {
        const mesh = new THREE.InstancedMesh(list[0][3] === 0 ? pine : round, material, list.length);
        list.forEach(([x, z, size], i) => {
            const hash = Math.abs(Math.sin(x * 12.9898 + z * 78.233) * 43758.5453) % 1;
            q.setFromAxisAngle(up, hash * Math.PI * 2);
            s.set(size, size * (0.9 + hash * 0.25), size);
            m.compose(V(x, z, 0), q, s);
            mesh.setMatrixAt(i, m);
            // Slightly different shade per tree so the forest doesn't look copy-pasted.
            tint.setRGB(0.85 + hash * 0.25, 0.9 + hash * 0.15, 0.8 + (1 - hash) * 0.2);
            mesh.setColorAt(i, tint);
        });
        mesh.computeBoundingSphere();
        mesh.castShadow = true;
        mesh.receiveShadow = false;
        scene.add(mesh);
    }
}

/** Soft dark spot used under karts (looks grounded even when real shadows are off). */
export const blobTexture = () => softDot(64, 0.2);
