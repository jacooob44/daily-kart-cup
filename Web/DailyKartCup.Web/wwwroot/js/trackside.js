// Everything at the side of the track that makes it look like a real circuit: advertising
// boards, braking-distance boards before the corners, chevrons on hairpins, marshal posts,
// bushes, the pit building, and soft "contact shadows" where the barriers meet the grass.
//
// It is all static, so it is built once and merged:
//  * Painted things (adverts, numbers, chevrons) share ONE texture, an "atlas": a single
//    picture with all the adverts and signs drawn side by side. Each board just points at
//    its part of the picture with texture coordinates. One texture = one material = the
//    boards of a whole stretch of track are one draw call.
//  * Posts, frames, huts and the pit building only need flat colours, so they use vertex
//    colours like the track (see geometry.js).
//  * Both are split into pieces along the track (like the track chunks in world.js), so
//    pieces out of view are skipped.
//
// Nothing here changes the race: it is all behind the barriers, and the physics never sees it.

import * as THREE from '../lib/three/three.module.min.js';
import { MeshBuilder, mergeParts } from './geometry.js';

const BARRIER_THICKNESS = 0.6;   // same as world.js
const PIECE = 48;                // track points per piece (~96 m)

const V = (x, z, y = 0) => new THREE.Vector3(x, y, -z);
const col = hex => new THREE.Color(hex);
/** Deterministic 0..1 "random" from a number, so everyone sees the same scenery. */
const hash = i => { const v = Math.sin(i * 127.1 + 311.7) * 43758.5453; return v - Math.floor(v); };

// ---------- The atlas ----------
// 1024 x 1024. Top half: 8 adverts (2 columns x 4 rows, each 512 x 128, so 4:1).
// Then a row of 256 x 256 squares: "3", "2", "1", chevron.

const ADS = [
    // Muted, painted-sign colours that sit calmly in the landscape.
    ['TURBO COLA', '#b8483a', '#f3ead8'], ['KARTWERK', '#3a3632', '#e2b65a'],
    ['GRIP TYRES', '#e2b65a', '#3a3632'], ['NORDIC FUEL', '#4f6f8f', '#f3ead8'],
    ['APEX OIL', '#5d7f52', '#f3ead8'], ['PIT STOP PIZZA', '#c9773e', '#f3ead8'],
    ['DAILY KART CUP', '#f3ead8', '#b8483a'], ['GRID GUM', '#7d5a78', '#f3ead8'],
];

function atlasTexture(anisotropy) {
    const c = document.createElement('canvas');
    c.width = c.height = 1024;
    const ctx = c.getContext('2d');
    ctx.fillStyle = '#ffffff'; ctx.fillRect(0, 0, 1024, 1024);
    ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
    ADS.forEach(([text, bg, fg], k) => {
        const x = (k % 2) * 512, y = Math.floor(k / 2) * 128;
        ctx.fillStyle = bg; ctx.fillRect(x, y, 512, 128);
        // A darker band at the bottom and a light one at the top: reads as a printed panel.
        ctx.fillStyle = 'rgba(0,0,0,0.18)'; ctx.fillRect(x, y + 110, 512, 18);
        ctx.fillStyle = 'rgba(255,255,255,0.18)'; ctx.fillRect(x, y, 512, 8);
        ctx.fillStyle = fg;
        ctx.font = `italic 900 76px system-ui, sans-serif`;
        ctx.fillText(text, x + 256, y + 62, 470);
    });
    // Braking boards: white with a black number, red border.
    ['3', '2', '1'].forEach((t, k) => {
        const x = k * 256, y = 512;
        ctx.fillStyle = '#d42020'; ctx.fillRect(x, y, 256, 256);
        ctx.fillStyle = '#ffffff'; ctx.fillRect(x + 18, y + 18, 220, 220);
        ctx.fillStyle = '#111111'; ctx.font = '900 190px system-ui, sans-serif';
        ctx.fillText(t, x + 128, y + 140);
    });
    // Chevron: yellow arrow pointing right on black.
    {
        const x = 768, y = 512;
        ctx.fillStyle = '#111111'; ctx.fillRect(x, y, 256, 256);
        ctx.fillStyle = '#ffd21f';
        for (const off of [-60, 40]) {
            ctx.beginPath();
            ctx.moveTo(x + 60 + off, y + 30); ctx.lineTo(x + 130 + off, y + 30);
            ctx.lineTo(x + 200 + off, y + 128); ctx.lineTo(x + 130 + off, y + 226);
            ctx.lineTo(x + 60 + off, y + 226); ctx.lineTo(x + 130 + off, y + 128);
            ctx.closePath(); ctx.fill();
        }
    }
    const t = new THREE.CanvasTexture(c);
    t.colorSpace = THREE.SRGBColorSpace;
    t.anisotropy = anisotropy;
    t.generateMipmaps = true;
    return t;
}

// Texture rectangles [u0, v0, u1, v1] (v = 1 is the top of the canvas).
const adRect = k => { const cx = k % 2, r = Math.floor(k / 2); return [cx / 2, 1 - (r + 1) / 8, (cx + 1) / 2, 1 - r / 8]; };
const squareRect = k => [k / 4, 0.25, (k + 1) / 4, 0.5];

/** Collects textured quads (position, normal, uv). */
class TexturedBuilder {
    constructor() { this.pos = []; this.nor = []; this.uv = []; }
    /**
     * Quad with corners bottom-left, bottom-right, top-right, top-left as seen from the front.
     * rect = [u0, v0, u1, v1]; `flip` mirrors it left-right.
     */
    quad(bl, br, tr, tl, rect, flip = false) {
        const n = new THREE.Vector3().subVectors(br, bl).cross(new THREE.Vector3().subVectors(tl, bl)).normalize();
        let [u0, v0, u1, v1] = rect;
        if (flip) [u0, u1] = [u1, u0];
        const uvs = { bl: [u0, v0], br: [u1, v0], tr: [u1, v1], tl: [u0, v1] };
        for (const [p, key] of [[bl, 'bl'], [br, 'br'], [tr, 'tr'], [bl, 'bl'], [tr, 'tr'], [tl, 'tl']]) {
            this.pos.push(p.x, p.y, p.z); this.nor.push(n.x, n.y, n.z); this.uv.push(...uvs[key]);
        }
    }
    build() {
        const g = new THREE.BufferGeometry();
        g.setAttribute('position', new THREE.Float32BufferAttribute(this.pos, 3));
        g.setAttribute('normal', new THREE.Float32BufferAttribute(this.nor, 3));
        g.setAttribute('uv', new THREE.Float32BufferAttribute(this.uv, 2));
        g.computeBoundingSphere();
        return g;
    }
}

/** Transparent black ribbons (vertex alpha) for soft contact shadows. */
class ShadeBuilder {
    constructor() { this.pos = []; this.col = []; }
    /** Strip from a (alpha aA) to b (alpha aB), each given as [near, far] points along the track. */
    strip(a0, b0, a1, b1, alphaA, alphaB) {
        for (const [p, a] of [[a0, alphaA], [b0, alphaB], [b1, alphaB], [a0, alphaA], [b1, alphaB], [a1, alphaA]]) {
            this.pos.push(p.x, p.y, p.z); this.col.push(0, 0, 0, a);
        }
    }
    build() {
        const g = new THREE.BufferGeometry();
        g.setAttribute('position', new THREE.Float32BufferAttribute(this.pos, 3));
        g.setAttribute('color', new THREE.Float32BufferAttribute(this.col, 4));
        g.computeBoundingSphere();
        return g;
    }
}

/** One builder of each kind per piece of track. */
class Pieces {
    constructor() { this.map = new Map(); }
    get(i, kind) {
        const key = Math.floor(i / PIECE);
        if (!this.map.has(key)) this.map.set(key, { tex: new TexturedBuilder(), flat: new MeshBuilder(), shade: new ShadeBuilder() });
        return this.map.get(key)[kind];
    }
}

export function buildTrackside(scene, track, frames, keepOut, anisotropy) {
    const { halfWidth: hw, barrierMargin: margin, corners } = track;
    const n = frames.length;
    const wall = hw + margin;                       // inner face of the barrier
    const behind = wall + BARRIER_THICKNESS;        // back of the barrier
    const pieces = new Pieces();
    const at = (f, d, y = 0) => V(f.x + f.rx * d, f.z + f.rz * d, y);

    // True if a point (world x, z) is far enough from every part of the track and from the
    // grandstand / pits, so a board there never pokes through another bit of the circuit.
    const areas = keepOut.filter(Boolean);
    const clear = (x, z) => {
        for (const p of frames) if (Math.hypot(p.x - x, p.z - z) < behind + 0.2) return false;
        for (const a of areas) if (Math.hypot(a.x - x, a.z - z) < a.radius) return false;
        return true;
    };
    const clearAt = (f, d) => { const x = f.x + f.rx * d, z = f.z + f.rz * d; return clear(x, z); };

    // ---- Contact shadows along the foot of the barriers (both faces) ----
    for (let i = 0; i < n; i++) {
        const f0 = frames[i], f1 = frames[(i + 1) % n];
        const shade = pieces.get(i, 'shade');
        for (const side of [-1, 1]) {
            const y = 0.035;
            // In front of the barrier: dark at the wall, gone 1.4 m towards the road.
            shade.strip(at(f0, side * wall, y), at(f0, side * (wall - 1.4), y), at(f1, side * wall, y), at(f1, side * (wall - 1.4), y), 0.22, 0);
            // Behind it.
            shade.strip(at(f0, side * behind, y), at(f0, side * (behind + 1.0), y), at(f1, side * behind, y), at(f1, side * (behind + 1.0), y), 0.18, 0);
        }
    }

    // ---- Advertising boards along the straights, behind the barriers ----
    // Panels of 2 track segments (4 m, the adverts are 4:1 at 1 m tall).
    const flatCol = { post: col(0x8a9099), back: col(0x5c626b), frame: col(0x2a2d33) };
    for (let i = 0; i + 2 < n; i += 2) {
        if (corners[i] || corners[i + 1] || corners[(i + 2) % n]) continue;
        for (const side of [-1, 1]) {
            // Long runs with gaps: each 24 m block on each side is on or off.
            const block = Math.floor(i / 12) * 2 + (side > 0 ? 1 : 0);
            if (hash(block) < 0.7) continue;   // only now and then: a wide, open landscape
            const f0 = frames[i], f1 = frames[i + 2];
            const d = behind + 1.2;
            if (!clearAt(f0, side * d) || !clearAt(f1, side * d)) continue;
            const ad = Math.floor(hash(block * 7.3) * ADS.length);
            const yb = 0.55, yt = 1.6;
            // Front face looks at the road. On the right side (side > 0) the road is to the
            // left of the board seen from the front, so the corners go f1 -> f0.
            const a = side > 0 ? f1 : f0, b = side > 0 ? f0 : f1;
            pieces.get(i, 'tex').quad(at(a, side * d, yb), at(b, side * d, yb), at(b, side * d, yt), at(a, side * d, yt), adRect(ad));
            // Back and legs, flat grey.
            const flat = pieces.get(i, 'flat');
            const back = side * (d + 0.08);
            flat.quad(at(b, back, yb - 0.08), at(a, back, yb - 0.08), at(a, back, yt + 0.08), at(b, back, yt + 0.08), flatCol.back);
            // Frame top (a thin dark lid) so the board has some thickness.
            flat.quad(at(a, side * d, yt + 0.08), at(b, side * d, yt + 0.08), at(b, back, yt + 0.08), at(a, back, yt + 0.08), flatCol.frame);
            for (const f of [f0]) {
                const c = at(f, side * (d + 0.04), 0);
                addBox(flat, c, 0.08, yt, 0.08, flatCol.post);
            }
        }
    }

    // ---- Corners: braking boards before, chevrons on hairpins, a marshal post after ----
    const entries = [];
    for (let i = 0; i < n; i++) {
        if (corners[i] !== 0 && corners[(i - 1 + n) % n] === 0) entries.push(i);
    }
    for (const entry of entries) {
        const dir = corners[entry];          // +1 right-hander, -1 left-hander
        const outside = -dir;                // the side the kart is pushed towards
        // How long was the straight before this corner?
        let straight = 0;
        while (straight < n && corners[(entry - 1 - straight + n) % n] === 0) straight++;
        // How far does the corner go, and how much does it turn?
        let len = 0;
        while (len < n && corners[(entry + len) % n] === dir) len++;
        const fa = frames[entry], fb = frames[(entry + len) % n];
        const turn = Math.abs(Math.atan2(fa.fx * fb.fz - fa.fz * fb.fx, fa.fx * fb.fx + fa.fz * fb.fz));

        // 3-2-1 boards at 75, 50 and 25 m before the corner, on the outside (where you look).
        if (straight >= 16) {
            [3, 2, 1].forEach((num, k) => {
                const back = num * 12.5;                      // points are 2 m apart: 25 m per board
                if (back > straight - 2) return;
                const i = (entry - Math.round(back) + n) % n;
                const f = frames[i];
                const d = outside * (behind + 0.9);
                if (!clearAt(f, d)) return;
                // Face the oncoming kart: the board's front normal is -forward.
                const half = 0.55, base = 1.25, top = base + 1.1;
                const l = at(f, d - half * 1, 0), r = at(f, d + half, 0);   // across the track
                // Seen from the approaching driver, +right is to their right.
                const bl = l.clone().setY(base), br = r.clone().setY(base), tr = r.clone().setY(top), tl = l.clone().setY(top);
                pieces.get(i, 'tex').quad(bl, br, tr, tl, squareRect(k));
                const flat = pieces.get(i, 'flat');
                const shift = new THREE.Vector3(f.fx, 0, -f.fz).multiplyScalar(0.06);   // a little further down the road
                flat.quad(br.clone().add(shift), bl.clone().add(shift), tl.clone().add(shift), tr.clone().add(shift), flatCol.back);
                addBox(flat, at(f, d, 0).add(shift.clone().multiplyScalar(2)), 0.1, base, 0.1, flatCol.post);
            });
        }

        // Chevrons round the outside of tight corners (more than ~100 degrees).
        if (turn > 1.75 || len > 30) {
            for (let k = 0; k < 3; k++) {
                const i = (entry + Math.round(len * (0.3 + k * 0.2))) % n;
                const f = frames[i], g = frames[(i + 2) % n];
                const d = outside * (behind + 0.4);
                if (!clearAt(f, d) || !clearAt(g, d)) continue;
                const y0 = 1.15, y1 = 2.25;
                // Faces the road. Arrow points the way the road turns.
                const a = outside > 0 ? g : f, b = outside > 0 ? f : g;
                pieces.get(i, 'tex').quad(at(a, d, y0), at(b, d, y0), at(b, d, y1), at(a, d, y1), squareRect(3), dir < 0);
                const flat = pieces.get(i, 'flat');
                const bd = d + outside * 0.06;
                flat.quad(at(b, bd, y0), at(a, bd, y0), at(a, bd, y1), at(b, bd, y1), flatCol.back);
                addBox(flat, at(f, bd, 0), 0.1, y0, 0.1, flatCol.post);
                addBox(flat, at(g, bd, 0), 0.1, y0, 0.1, flatCol.post);
            }
        }

        // Marshal post just after the corner, on the outside: an orange hut with a roof.
        const exit = (entry + len + 3) % n;
        const fe = frames[exit];
        const dm = outside * (behind + 3.2);
        if (clearAt(fe, dm) && clearAt(fe, dm + outside * 1.5)) {
            const flat = pieces.get(exit, 'flat');
            const c = at(fe, dm, 0);
            addBox(flat, c, 1.5, 2.0, 1.5, col(0xd0763a));
            addBox(flat, c.clone().setY(2.0), 1.9, 0.16, 1.9, col(0xf2f2f2));
            addBox(flat, c.clone().setY(1.15), 1.52, 0.4, 1.52, col(0x23262b));   // window band
            addBox(flat, c.clone().add(new THREE.Vector3(0.6, 2.16, 0)), 0.04, 1.4, 0.04, col(0xdddddd));
            addBox(flat, c.clone().add(new THREE.Vector3(0.95, 3.1, 0)), 0.7, 0.45, 0.03, col(0xe0b84a)); // yellow flag
        }
    }

    // ---- Turn the builders into meshes ----
    const atlasMat = new THREE.MeshLambertMaterial({ map: atlasTexture(anisotropy) });
    const flatMat = new THREE.MeshLambertMaterial({ vertexColors: true });
    const shadeMat = new THREE.MeshBasicMaterial({
        vertexColors: true, transparent: true, depthWrite: false,
        polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1,
    });
    for (const p of pieces.map.values()) {
        if (p.tex.pos.length) {
            const m = new THREE.Mesh(p.tex.build(), atlasMat);
            m.castShadow = true;
            scene.add(m);
        }
        if (!p.flat.empty) {
            const m = new THREE.Mesh(p.flat.build(), flatMat);
            m.castShadow = true;
            scene.add(m);
        }
        if (p.shade.pos.length) {
            const m = new THREE.Mesh(p.shade.build(), shadeMat);
            m.renderOrder = 6;   // after the grass and road
            scene.add(m);
        }
    }
}

/** Axis-aligned box standing on `base` (bottom centre), added as 5 faces (no bottom). */
function addBox(b, base, w, h, d, color) {
    const x0 = base.x - w / 2, x1 = base.x + w / 2, y0 = base.y, y1 = base.y + h, z0 = base.z - d / 2, z1 = base.z + d / 2;
    const P = (x, y, z) => new THREE.Vector3(x, y, z);
    b.quad(P(x0, y0, z1), P(x1, y0, z1), P(x1, y1, z1), P(x0, y1, z1), color, 0.75, 0.75, 1, 1);     // +z
    b.quad(P(x1, y0, z0), P(x0, y0, z0), P(x0, y1, z0), P(x1, y1, z0), color, 0.75, 0.75, 1, 1);     // -z
    b.quad(P(x1, y0, z1), P(x1, y0, z0), P(x1, y1, z0), P(x1, y1, z1), color, 0.75, 0.75, 1, 1);     // +x
    b.quad(P(x0, y0, z0), P(x0, y0, z1), P(x0, y1, z1), P(x0, y1, z0), color, 0.75, 0.75, 1, 1);     // -x
    b.quad(P(x0, y1, z1), P(x1, y1, z1), P(x1, y1, z0), P(x0, y1, z0), color);                       // top
}

// ---------- Bushes ----------

/** Low bushes scattered just behind the barriers, so the grass there isn't empty. */
export function buildBushes(scene, track, frames, keepOut) {
    const { halfWidth: hw, barrierMargin: margin } = track;
    const n = frames.length;
    const minDist = hw + margin + BARRIER_THICKNESS + 1.8;
    const areas = keepOut.filter(Boolean);
    const spots = [];
    for (let i = 0; i < n; i += 2) for (const side of [-1, 1]) {
        const h = hash(i * 3.1 + side);
        if (h > 0.4) continue;
        const f = frames[i];
        const d = side * (minDist + 1 + hash(i + 9.7 * side) * 9);
        const x = f.x + f.rx * d + f.fx * (hash(i * 1.7) - 0.5) * 3, z = f.z + f.rz * d + f.fz * (hash(i * 2.3) - 0.5) * 3;
        let ok = true;
        for (const p of frames) if (Math.hypot(p.x - x, p.z - z) < minDist) { ok = false; break; }
        for (const a of areas) if (ok && Math.hypot(a.x - x, a.z - z) < a.radius + 2) ok = false;
        if (ok) spots.push([x, z, 0.6 + h * 1.4]);
    }
    const geo = mergeParts([
        { geo: new THREE.IcosahedronGeometry(0.9, 0), color: 0x4c8a35, pos: [0, 0.45, 0], scale: [1.2, 0.75, 1], flat: true, shadeBottom: 0.45 },
        { geo: new THREE.IcosahedronGeometry(0.65, 0), color: 0x5c9c3e, pos: [0.7, 0.35, 0.2], scale: [1, 0.8, 1], flat: true, shadeBottom: 0.4 },
        { geo: new THREE.IcosahedronGeometry(0.55, 0), color: 0x447f30, pos: [-0.6, 0.3, -0.3], flat: true, shadeBottom: 0.4 },
    ]);
    const mat = new THREE.MeshLambertMaterial({ vertexColors: true });
    const CELL = 120, cells = new Map();
    for (const s of spots) {
        const key = `${Math.floor(s[0] / CELL)},${Math.floor(s[1] / CELL)}`;
        if (!cells.has(key)) cells.set(key, []);
        cells.get(key).push(s);
    }
    const m = new THREE.Matrix4(), q = new THREE.Quaternion(), sc = new THREE.Vector3(), up = new THREE.Vector3(0, 1, 0), tint = new THREE.Color();
    for (const list of cells.values()) {
        const mesh = new THREE.InstancedMesh(geo, mat, list.length);
        list.forEach(([x, z, size], i) => {
            const h = hash(x * 0.37 + z);
            q.setFromAxisAngle(up, h * Math.PI * 2);
            sc.set(size, size * (0.8 + h * 0.4), size);
            m.compose(V(x, z, 0), q, sc);
            mesh.setMatrixAt(i, m);
            tint.setRGB(0.85 + h * 0.3, 0.9 + h * 0.15, 0.75 + (1 - h) * 0.2);
            mesh.setColorAt(i, tint);
        });
        mesh.computeBoundingSphere();
        mesh.castShadow = true;
        scene.add(mesh);
    }
}

// ---------- Pit building ----------

/**
 * A pit building on the other side of the start straight from the grandstand: garages,
 * a roof with an overhang and a small control tower. Returns the area it covers, or null.
 */
export function buildPits(scene, track, frames, standSide) {
    const { halfWidth: hw, barrierMargin: margin } = track;
    const n = frames.length;
    const length = 36, depth = 9, gap = hw + margin + BARRIER_THICKNESS + 5;
    const f = frames[(n - 14) % n];   // centred a bit before the start line
    const clear = (x, z) => {
        for (const p of frames) if (Math.hypot(p.x - x, p.z - z) < hw + margin + 2) return false;
        return true;
    };
    const sides = standSide ? [-standSide] : [-1, 1];
    for (const side of sides) {
        const d0 = gap, d1 = gap + depth + 3;
        const corners = [];
        for (const s of [-length / 2 - 3, 0, length / 2]) for (const d of [d0, d1]) {
            corners.push([f.x + f.rx * side * d + f.fx * s, f.z + f.rz * side * d + f.fz * s]);
        }
        if (!corners.every(([x, z]) => clear(x, z))) continue;

        // Local space: x along the straight, +z away from the road, y up.
        const parts = [];
        const H = 4.2;
        parts.push({ geo: new THREE.BoxGeometry(length, H, depth), color: 0xe9ecef, pos: [0, H / 2, depth / 2], shadeBottom: 0.25 });
        // Garages: dark openings with a coloured frame between them.
        const doors = 6, doorW = (length - 2) / doors;
        for (let k = 0; k < doors; k++) {
            const x = -length / 2 + 1 + doorW * (k + 0.5);
            parts.push({ geo: new THREE.BoxGeometry(doorW - 0.9, 2.9, 0.1), color: k % 2 ? 0x2a2e35 : 0x30353d, pos: [x, 1.45, -0.02] });
            parts.push({ geo: new THREE.BoxGeometry(doorW - 0.9, 0.12, 0.12), color: 0x8a919b, pos: [x, 1.6, -0.06] }); // rail
        }
        // Red band above the doors, white roof slab sticking out over the pit lane.
        parts.push({ geo: new THREE.BoxGeometry(length + 0.2, 0.7, 0.12), color: 0xb24a36, pos: [0, 3.55, -0.06] });
        parts.push({ geo: new THREE.BoxGeometry(length + 1.5, 0.3, depth + 3), color: 0xf6f6f6, pos: [0, H + 0.15, depth / 2 - 1.5] });
        // Control tower at one end with a band of dark windows.
        parts.push({ geo: new THREE.BoxGeometry(5, 5, 5), color: 0xdfe3e8, pos: [-length / 2 + 3, H + 2.8, 3.5], shadeBottom: 0.15 });
        parts.push({ geo: new THREE.BoxGeometry(5.1, 1.6, 5.1), color: 0x223448, pos: [-length / 2 + 3, H + 3.6, 3.5] });
        parts.push({ geo: new THREE.BoxGeometry(5.8, 0.3, 5.8), color: 0xb24a36, pos: [-length / 2 + 3, H + 5.45, 3.5] });
        // Pit wall: a low concrete wall with a yellow top along the pit lane.
        parts.push({ geo: new THREE.BoxGeometry(length + 4, 0.9, 0.4), color: 0xcfd3d8, pos: [-1, 0.45, -3.2] });
        parts.push({ geo: new THREE.BoxGeometry(length + 4, 0.12, 0.42), color: 0xe0b84a, pos: [-1, 0.96, -3.2] });
        // Pit lane surface.
        parts.push({ geo: new THREE.BoxGeometry(length + 4, 0.04, 3.0), color: 0x5a5c63, pos: [-1, 0.02, -1.5] });

        const mesh = new THREE.Mesh(mergeParts(parts), new THREE.MeshLambertMaterial({ vertexColors: true }));
        mesh.castShadow = mesh.receiveShadow = true;
        const origin = V(f.x + f.rx * side * d0, f.z + f.rz * side * d0, 0);
        mesh.position.copy(origin);
        const ax = f.rx * side, az = f.rz * side;
        mesh.rotation.y = Math.atan2(ax, -az);
        scene.add(mesh);
        const cx = f.x + f.rx * side * (d0 + depth / 2), cz = f.z + f.rz * side * (d0 + depth / 2);
        return { x: cx, z: cz, radius: Math.hypot(length / 2, depth / 2) + 4 };
    }
    return null;
}
