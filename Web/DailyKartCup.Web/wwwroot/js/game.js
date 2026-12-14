// Draws the race with three.js and reads the keyboard, gamepad and touch buttons.
//
// The race itself runs in C# (GameScreen.razor.cs). Every animation frame we call its
// Tick method with the time that passed and the controls held, and it answers with
// where the kart and ghosts are. This file only turns that into pictures.
//
// Coordinates: the game uses x/z on the ground with heading 0 = +z and 90 = +x (like
// Unity). three.js is right-handed, so we flip z: world (x, z) -> three (x, y, -z),
// and a heading of `yaw` degrees becomes rotation.y = -yaw in radians.

import * as THREE from '../lib/three/three.module.min.js';

const DEG = Math.PI / 180;
const BARRIER_HEIGHT = 1.1;
const BARRIER_THICKNESS = 0.6;
const COLORS = {
    sky: 0x9fd3ff,
    grass: 0x5d9e4a,
    asphalt: 0x45474d,
    red: 0xd92626,
    white: 0xf2f2f2,
    trunk: 0x73492e,
    leaves: [0x2f7a3e, 0x53943f],
    kart: 0xe8412c,
    pbGhost: 0x9be7ff,
    friendGhost: 0xffd23f,
};

let dotnet = null;
let renderer, scene, camera, sun;
let kart, pbGhost, friendGhost, sparks;
let minimap = null;
let frameId = 0;
// Opening the game with ?debug exposes the latest state as window.dkcDebug (for automated tests).
let debug = null;
let lastTime = 0;
const SUN_OFFSET = new THREE.Vector3(30, 50, 20);
const tmpTarget = new THREE.Vector3(), tmpDesired = new THREE.Vector3();
const cam = { yaw: 0, pos: new THREE.Vector3(), fov: 62, shake: 0 };

// ---------- Input ----------

const keys = new Set();
const touch = new Set();
let restartEdge = false;
let ghostsEdge = false;
let padRestartWasDown = false;

function typingInForm(e) {
    const t = e.target;
    return t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA');
}

function onKeyDown(e) {
    if (typingInForm(e)) return;
    if (['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', 'Space'].includes(e.code)) e.preventDefault();
    if (!e.repeat && e.code === 'KeyR') restartEdge = true;
    if (!e.repeat && e.code === 'KeyG') ghostsEdge = true;
    keys.add(e.code);
}

function onKeyUp(e) {
    keys.delete(e.code);
}

function clearKeys() {
    keys.clear();
    touch.clear();
}

function readControls() {
    if (debug && debug.control) return debug.control; // a test robot is driving
    const held = (...codes) => codes.some(c => keys.has(c));
    let throttle = (held('KeyW', 'ArrowUp') || touch.has('gas') ? 1 : 0) - (held('KeyS', 'ArrowDown') || touch.has('brake') ? 1 : 0);
    let steer = (held('KeyD', 'ArrowRight') || touch.has('right') ? 1 : 0) - (held('KeyA', 'ArrowLeft') || touch.has('left') ? 1 : 0);
    let drift = held('Space', 'ShiftLeft', 'ShiftRight') || touch.has('drift');

    // First connected gamepad: triggers for throttle/brake, left stick to steer, A or RB to drift.
    const pad = navigator.getGamepads ? [...navigator.getGamepads()].find(p => p) : null;
    if (pad) {
        const button = i => pad.buttons[i] ? pad.buttons[i].value : 0;
        throttle += button(7) - button(6);
        const x = pad.axes[0] || 0;
        if (Math.abs(x) > 0.15) steer += x;
        drift = drift || button(0) > 0.5 || button(5) > 0.5;
        const restartDown = button(8) > 0.5;
        if (restartDown && !padRestartWasDown) restartEdge = true;
        padRestartWasDown = restartDown;
    }

    const clamp = v => Math.max(-1, Math.min(1, v));
    return { throttle: clamp(throttle), steer: clamp(steer), drift };
}

function setUpTouchButtons() {
    const panel = document.getElementById('touch');
    if (!panel) return;
    if (window.matchMedia('(pointer: coarse)').matches) panel.classList.add('visible');
    for (const button of panel.querySelectorAll('[data-key]')) {
        const key = button.dataset.key;
        const down = e => { e.preventDefault(); touch.add(key); };
        const up = e => { e.preventDefault(); touch.delete(key); };
        button.addEventListener('pointerdown', down);
        button.addEventListener('pointerup', up);
        button.addEventListener('pointercancel', up);
        button.addEventListener('pointerleave', up);
    }
}

// ---------- Helpers ----------

const toThree = (x, z, y = 0) => new THREE.Vector3(x, y, -z);

function trackFrame(points, i) {
    const n = points.length;
    const p = points[(i + n) % n];
    const a = points[(i - 1 + n) % n], b = points[(i + 1) % n];
    let dx = b.x - a.x, dz = b.z - a.z;
    const len = Math.hypot(dx, dz) || 1;
    dx /= len; dz /= len;
    // Same as Vec2.Right in C#: 90 degrees clockwise seen from above.
    return { p, fx: dx, fz: dz, rx: dz, rz: -dx };
}

function canvasTexture(size, draw, repeat = 1) {
    const c = document.createElement('canvas');
    c.width = c.height = size;
    draw(c.getContext('2d'), size);
    const t = new THREE.CanvasTexture(c);
    t.colorSpace = THREE.SRGBColorSpace;
    t.wrapS = t.wrapT = THREE.RepeatWrapping;
    t.repeat.set(repeat, repeat);
    t.anisotropy = 4;
    return t;
}

function speckle(ctx, size, base, spots, count) {
    ctx.fillStyle = base;
    ctx.fillRect(0, 0, size, size);
    for (let i = 0; i < count; i++) {
        ctx.fillStyle = spots[i % spots.length];
        ctx.fillRect(Math.random() * size, Math.random() * size, 2, 2);
    }
}

// ---------- World ----------

function buildGround(points) {
    let minX = Infinity, maxX = -Infinity, minZ = Infinity, maxZ = -Infinity;
    for (const p of points) {
        minX = Math.min(minX, p.x); maxX = Math.max(maxX, p.x);
        minZ = Math.min(minZ, p.z); maxZ = Math.max(maxZ, p.z);
    }
    const size = Math.max(maxX - minX, maxZ - minZ) + 600;
    const grass = canvasTexture(256, (ctx, s) => speckle(ctx, s, '#5d9e4a', ['#548f43', '#67a853', '#4f8a3f'], 2500), size / 12);
    const ground = new THREE.Mesh(
        new THREE.PlaneGeometry(size, size),
        new THREE.MeshLambertMaterial({ map: grass }));
    ground.rotation.x = -Math.PI / 2;
    ground.position.copy(toThree((minX + maxX) / 2, (minZ + maxZ) / 2, 0));
    ground.receiveShadow = true;
    scene.add(ground);
    return { minX, maxX, minZ, maxZ };
}

/**
 * A strip along the track between two distances from the centre line (negative = left).
 * `include(i)` can skip segments, e.g. kerbs only on corners.
 */
function stripGeometry(points, from, to, y, vScale, include = null) {
    const n = points.length;
    const pos = [], uv = [], index = [];
    for (let i = 0; i < n; i++) {
        if (include && !include(i)) continue;
        const f0 = trackFrame(points, i), f1 = trackFrame(points, i + 1);
        const base = pos.length / 3;
        for (const [f, v] of [[f0, i * vScale], [f1, (i + 1) * vScale]]) {
            const a = toThree(f.p.x + f.rx * from, f.p.z + f.rz * from, y);
            const b = toThree(f.p.x + f.rx * to, f.p.z + f.rz * to, y);
            pos.push(a.x, a.y, a.z, b.x, b.y, b.z);
            uv.push(0, v, 1, v);
        }
        index.push(base, base + 1, base + 2, base + 1, base + 3, base + 2);
    }
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
    g.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));
    g.setIndex(index);
    g.computeVertexNormals();
    return g;
}

function buildRoad(points, halfWidth, margin, spacing, corners, kerbWidth) {
    // Asphalt with the white lines that mark the track limits.
    const road = canvasTexture(512, (ctx, s) => {
        speckle(ctx, s, '#43454b', ['#3b3d42', '#4d4f55', '#55575d'], 9000);
        ctx.fillStyle = '#f4f4f4';
        const line = s * 0.03;
        ctx.fillRect(0, 0, line, s);
        ctx.fillRect(s - line, 0, line, s);
    });
    road.repeat.set(1, 1);
    const mesh = new THREE.Mesh(
        stripGeometry(points, -halfWidth, halfWidth, 0.02, spacing / (halfWidth * 2)),
        new THREE.MeshLambertMaterial({ map: road, side: THREE.DoubleSide }));
    mesh.receiveShadow = true;
    scene.add(mesh);

    const n = points.length;
    const inCorner = i => corners[i] !== 0 || corners[(i + 1) % n] !== 0;

    // Red and white kerbs just outside the white lines, on corners only.
    const kerb = canvasTexture(64, (ctx, s) => {
        ctx.fillStyle = '#d4202a'; ctx.fillRect(0, 0, s, s / 2);
        ctx.fillStyle = '#f4f4f4'; ctx.fillRect(0, s / 2, s, s / 2);
    });
    kerb.repeat.set(1, 1);
    const kerbMat = new THREE.MeshLambertMaterial({ map: kerb, side: THREE.DoubleSide });
    for (const side of [-1, 1]) {
        const a = side * halfWidth, b = side * (halfWidth + kerbWidth);
        const k = new THREE.Mesh(stripGeometry(points, Math.min(a, b), Math.max(a, b), 0.035, spacing / 2, inCorner), kerbMat);
        k.receiveShadow = true;
        scene.add(k);
    }

    // Gravel traps on the outside of corners (the outside of a right-hander is on the left).
    const gravel = canvasTexture(256, (ctx, s) => speckle(ctx, s, '#cdb78a', ['#bba57a', '#ddc99c', '#a89470', '#e6d6ae'], 9000));
    gravel.repeat.set(1, 1);
    const gravelMat = new THREE.MeshLambertMaterial({ map: gravel, side: THREE.DoubleSide });
    for (const side of [-1, 1]) {
        const outside = i => corners[i] === -side || corners[(i + 1) % n] === -side;
        const a = side * (halfWidth + kerbWidth), b = side * (halfWidth + margin);
        const g = new THREE.Mesh(stripGeometry(points, Math.min(a, b), Math.max(a, b), 0.015, spacing / 3, outside), gravelMat);
        g.receiveShadow = true;
        scene.add(g);
    }
}

/** White grid boxes behind the start line, like an F1 starting grid. */
function buildGrid(points, halfWidth) {
    const mat = new THREE.MeshLambertMaterial({ color: 0xf4f4f4 });
    const n = points.length;
    for (let slot = 0; slot < 6; slot++) {
        const back = 8 + slot * 8;                       // metres behind the line
        const i = (n - Math.round(back / 2) + n) % n;    // points are 2 m apart
        const f = trackFrame(points, i);
        const across = (slot % 2 === 0 ? -1 : 1) * halfWidth * 0.45;
        const group = new THREE.Group();
        group.position.copy(toThree(f.p.x + f.rx * across, f.p.z + f.rz * across, 0.03));
        group.rotation.y = -Math.atan2(f.fx, f.fz);
        const bar = new THREE.Mesh(new THREE.PlaneGeometry(2.4, 0.25), mat);
        bar.rotation.x = -Math.PI / 2;
        group.add(bar);
        for (const x of [-1.15, 1.15]) {
            const leg = new THREE.Mesh(new THREE.PlaneGeometry(0.25, 1.2), mat);
            leg.rotation.x = -Math.PI / 2;
            leg.position.set(x, 0, 0.6);
            group.add(leg);
        }
        scene.add(group);
    }
}

function buildBarriers(points, halfWidth, margin) {
    const n = points.length;
    const inner = halfWidth + margin, outer = inner + BARRIER_THICKNESS;
    const pos = [], col = [];
    // Alternating blue and white barrier blocks, like the soft barriers on F1 run-offs.
    const red = new THREE.Color(0x1f4fbf), white = new THREE.Color(COLORS.white);

    const quad = (a, b, c, d, color) => {
        for (const v of [a, b, c, a, c, d]) {
            pos.push(v.x, v.y, v.z);
            col.push(color.r, color.g, color.b);
        }
    };

    for (const side of [-1, 1]) {
        for (let i = 0; i < n; i++) {
            const f0 = trackFrame(points, i), f1 = trackFrame(points, i + 1);
            const at = (f, d, y) => toThree(f.p.x + f.rx * side * d, f.p.z + f.rz * side * d, y);
            const iA = at(f0, inner, 0), iB = at(f1, inner, 0), oA = at(f0, outer, 0), oB = at(f1, outer, 0);
            const up = v => v.clone().setY(BARRIER_HEIGHT);
            const color = Math.floor(i / 2) % 2 === 0 ? red : white; // 4 m sections
            quad(iA, iB, up(iB), up(iA), color);           // face towards the road
            quad(up(iA), up(iB), up(oB), up(oA), color);   // top
            quad(oA, oB, up(oB), up(oA), color);           // back
        }
    }

    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
    g.setAttribute('color', new THREE.Float32BufferAttribute(col, 3));
    g.computeVertexNormals();
    const mesh = new THREE.Mesh(g, new THREE.MeshLambertMaterial({ vertexColors: true, side: THREE.DoubleSide }));
    mesh.castShadow = true;
    scene.add(mesh);
}

function buildStartLine(points, halfWidth, margin) {
    const f = trackFrame(points, 0);
    const group = new THREE.Group();
    group.position.copy(toThree(f.p.x, f.p.z, 0.04));
    group.rotation.y = -Math.atan2(f.fx, f.fz);

    const checks = canvasTexture(128, (ctx, s) => {
        const cols = 16, rows = 2, w = s / cols, h = s / rows;
        for (let r = 0; r < rows; r++) for (let c = 0; c < cols; c++) {
            ctx.fillStyle = (r + c) % 2 === 0 ? '#111' : '#fff';
            ctx.fillRect(c * w, r * h, w, h);
        }
    });
    checks.repeat.set(1, 1);
    checks.magFilter = THREE.NearestFilter;
    const line = new THREE.Mesh(new THREE.PlaneGeometry(halfWidth * 2, 1.5), new THREE.MeshLambertMaterial({ map: checks }));
    line.rotation.x = -Math.PI / 2;
    group.add(line);

    // Gantry over the line.
    const postX = halfWidth + margin + BARRIER_THICKNESS + 0.4;
    const white = new THREE.MeshLambertMaterial({ color: COLORS.white });
    for (const x of [-postX, postX]) {
        const post = new THREE.Mesh(new THREE.BoxGeometry(0.4, 5, 0.4), white);
        post.position.set(x, 2.5, 0);
        post.castShadow = true;
        group.add(post);
    }
    const banner = canvasTexture(512, (ctx, s) => {
        ctx.fillStyle = '#d92626'; ctx.fillRect(0, 0, s, s);
        ctx.fillStyle = '#fff'; ctx.font = `bold ${s * 0.5}px sans-serif`;
        ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
        ctx.fillText('DAILY KART CUP', s / 2, s / 2);
    });
    banner.repeat.set(1, 1);
    const beam = new THREE.Mesh(new THREE.BoxGeometry(postX * 2 + 0.4, 1, 0.4), [
        white, white, white, white,
        new THREE.MeshLambertMaterial({ map: banner }), new THREE.MeshLambertMaterial({ map: banner }),
    ]);
    beam.position.set(0, 5, 0);
    group.add(beam);
    scene.add(group);
}

function buildTrees(trees) {
    const count = trees.length / 4;
    const trunk = new THREE.InstancedMesh(
        new THREE.CylinderGeometry(0.25, 0.3, 2.4, 6),
        new THREE.MeshLambertMaterial({ color: COLORS.trunk }), count);
    const crown = new THREE.InstancedMesh(
        new THREE.ConeGeometry(1.6, 4.2, 7),
        new THREE.MeshLambertMaterial({ color: 0xffffff }), count);
    const m = new THREE.Matrix4(), q = new THREE.Quaternion(), s = new THREE.Vector3();
    const colors = COLORS.leaves.map(c => new THREE.Color(c));
    for (let i = 0; i < count; i++) {
        const x = trees[i * 4], z = trees[i * 4 + 1], size = trees[i * 4 + 2], variant = trees[i * 4 + 3];
        q.setFromAxisAngle(new THREE.Vector3(0, 1, 0), (x * 7 + z * 3) % 6.28);
        s.set(size, size, size);
        m.compose(toThree(x, z, 1.2 * size), q, s);
        trunk.setMatrixAt(i, m);
        m.compose(toThree(x, z, 4.2 * size), q, s);
        crown.setMatrixAt(i, m);
        crown.setColorAt(i, colors[variant]);
    }
    trunk.castShadow = crown.castShadow = true;
    scene.add(trunk, crown);
}

// ---------- Karts ----------

/** A little kart built from boxes and cylinders. Its nose points along -Z. */
function makeKart(color, ghost) {
    const kart = new THREE.Group();
    const mat = c => ghost
        ? new THREE.MeshBasicMaterial({ color: c, transparent: true, opacity: 0.35, depthWrite: false })
        : new THREE.MeshLambertMaterial({ color: c });
    const add = (geometry, material, x, y, z) => {
        const mesh = new THREE.Mesh(geometry, material);
        mesh.position.set(x, y, z);
        mesh.castShadow = !ghost;
        kart.add(mesh);
        return mesh;
    };

    add(new THREE.BoxGeometry(1.3, 0.25, 2.1), mat(color), 0, 0.3, 0);                // chassis
    add(new THREE.BoxGeometry(1.0, 0.3, 0.7), mat(color), 0, 0.45, -0.85);             // nose
    add(new THREE.BoxGeometry(1.5, 0.12, 0.35), mat(0x222222), 0, 0.35, -1.15);        // front bumper
    add(new THREE.BoxGeometry(0.7, 0.5, 0.5), mat(0x2b2b2b), 0, 0.6, 0.35);            // seat
    add(new THREE.BoxGeometry(1.4, 0.1, 0.35), mat(color), 0, 0.95, 0.95);             // spoiler
    add(new THREE.BoxGeometry(0.6, 0.45, 0.45), mat(0x1f4fbf), 0, 0.85, 0.15);         // driver body
    add(new THREE.SphereGeometry(0.27, 12, 10), mat(0xffffff), 0, 1.25, 0.12);         // helmet
    const wheels = [];
    const wheelGeo = new THREE.CylinderGeometry(0.3, 0.3, 0.28, 14);
    wheelGeo.rotateZ(Math.PI / 2);
    for (const [x, z] of [[-0.75, -0.7], [0.75, -0.7], [-0.75, 0.75], [0.75, 0.75]]) {
        const pivot = new THREE.Group();
        pivot.position.set(x, 0.3, z);
        const wheel = new THREE.Mesh(wheelGeo, mat(0x161616));
        wheel.castShadow = !ghost;
        pivot.add(wheel);
        kart.add(pivot);
        wheels.push({ pivot, wheel, front: z < 0 });
    }
    kart.userData.wheels = wheels;
    scene.add(kart);
    return kart;
}

function makeSparks() {
    const group = new THREE.Group();
    const geo = new THREE.SphereGeometry(0.16, 8, 6);
    for (const x of [-0.75, 0.75]) {
        const s = new THREE.Mesh(geo, new THREE.MeshBasicMaterial({ color: 0x66ccff, transparent: true, opacity: 0.9 }));
        s.position.set(x, 0.15, 1.05);
        group.add(s);
    }
    kart.add(group);
    group.visible = false;
    return group;
}

function placeKart(k, x, z, yaw) {
    k.position.set(x, 0, -z);
    k.rotation.y = -yaw * DEG;
}

// ---------- Minimap ----------

function setUpMinimap(points) {
    const canvas = document.getElementById('minimap');
    if (!canvas) return null;
    let minX = Infinity, maxX = -Infinity, minZ = Infinity, maxZ = -Infinity;
    for (const p of points) {
        minX = Math.min(minX, p.x); maxX = Math.max(maxX, p.x);
        minZ = Math.min(minZ, p.z); maxZ = Math.max(maxZ, p.z);
    }
    const pad = 14, size = canvas.width;
    const scale = (size - pad * 2) / Math.max(maxX - minX, maxZ - minZ);
    const ox = pad + ((size - pad * 2) - (maxX - minX) * scale) / 2;
    const oy = pad + ((size - pad * 2) - (maxZ - minZ) * scale) / 2;
    // Seen from above: +x to the right, +z up the screen.
    const map = (x, z) => [ox + (x - minX) * scale, oy + (maxZ - z) * scale];
    // The track never changes, so draw it once and copy it each frame.
    const background = document.createElement('canvas');
    background.width = background.height = size;
    const bg = background.getContext('2d');
    bg.lineJoin = 'round';
    bg.beginPath();
    points.forEach((p, i) => { const [x, y] = map(p.x, p.z); i ? bg.lineTo(x, y) : bg.moveTo(x, y); });
    bg.closePath();
    bg.strokeStyle = 'rgba(0,0,0,0.55)'; bg.lineWidth = 9; bg.stroke();
    bg.strokeStyle = '#d8d8d8'; bg.lineWidth = 5; bg.stroke();
    const [sx, sy] = map(points[0].x, points[0].z);
    bg.fillStyle = '#111'; bg.fillRect(sx - 4, sy - 4, 8, 8);
    return { ctx: canvas.getContext('2d'), size, map, background };
}

function drawMinimap(out) {
    if (!minimap) return;
    const { ctx, size, map, background } = minimap;
    ctx.clearRect(0, 0, size, size);
    ctx.drawImage(background, 0, 0);

    const dot = (x, z, color, r) => {
        const [px, py] = map(x, z);
        ctx.beginPath(); ctx.arc(px, py, r, 0, Math.PI * 2);
        ctx.fillStyle = color; ctx.fill();
        ctx.lineWidth = 1.5; ctx.strokeStyle = '#000'; ctx.stroke();
    };
    if (out[7]) dot(out[8], out[9], '#9be7ff', 4);
    if (out[11]) dot(out[12], out[13], '#ffd23f', 4);
    dot(out[0], out[1], '#e8412c', 5.5);
}

// ---------- Loop ----------

function frame(now) {
    frameId = requestAnimationFrame(frame);
    const dt = Math.min(0.1, (now - lastTime) / 1000 || 0);
    lastTime = now;

    const c = readControls();
    const t0 = performance.now();
    const out = dotnet.invokeMethod('Tick', dt, c.throttle, c.steer, c.drift, restartEdge, ghostsEdge);
    const t1 = performance.now();
    restartEdge = ghostsEdge = false;
    if (debug) debug.state = out;

    const [x, z, yaw, speedKmh, driftDir, boostReady, impact] = out;
    updateHudText(out[17], speedKmh);
    placeKart(kart, x, z, yaw);
    kart.rotation.z = driftDir * 0.06;            // lean into drifts
    const spin = (speedKmh / 3.6) * dt / 0.3;
    for (const w of kart.userData.wheels) {
        w.wheel.rotation.x -= spin;
        if (w.front) w.pivot.rotation.y = -c.steer * 0.35;
    }
    sparks.visible = driftDir !== 0;
    if (sparks.visible) {
        const color = boostReady ? 0xff8a1f : 0x66ccff;
        for (const s of sparks.children) {
            s.material.color.setHex(color);
            s.scale.setScalar(0.7 + Math.random() * 0.6);
        }
    }

    pbGhost.visible = out[7] === 1;
    if (pbGhost.visible) placeKart(pbGhost, out[8], out[9], out[10]);
    friendGhost.visible = out[11] === 1;
    if (friendGhost.visible) placeKart(friendGhost, out[12], out[13], out[14]);

    updateCamera(x, z, yaw, speedKmh, impact, out[16] === 1, dt);

    // Keep the shadow-casting light centred on the kart.
    sun.position.copy(kart.position).add(SUN_OFFSET);
    sun.target.position.copy(kart.position);

    renderer.render(scene, camera);
    drawMinimap(out);
    adaptQuality(dt);
    if (debug) {
        const t2 = performance.now();
        debug.ms = debug.ms || { tick: 0, draw: 0, frames: 0 };
        debug.ms.tick += t1 - t0; debug.ms.draw += t2 - t1; debug.ms.frames++;
        debug.drawCalls = renderer.info.render.calls;
    }
}

// The timer and speed change every frame, so we write them here instead of asking
// Blazor to redraw the whole HUD 60 times a second.
let timerEl = null, speedEl = null;
function updateHudText(frames, speedKmh) {
    timerEl = timerEl?.isConnected ? timerEl : document.getElementById('timer');
    speedEl = speedEl?.isConnected ? speedEl : document.getElementById('speed');
    if (timerEl) {
        const ms = Math.round(frames * 1000 / 60);
        const sec = Math.floor(ms / 1000) % 60, min = Math.floor(ms / 60000);
        const text = `${min}:${String(sec).padStart(2, '0')}.${String(ms % 1000).padStart(3, '0')}`;
        if (timerEl.textContent !== text) timerEl.textContent = text;
    }
    if (speedEl) {
        const text = String(Math.round(speedKmh));
        if (speedEl.textContent !== text) speedEl.textContent = text;
    }
}

function updateCamera(x, z, yaw, speedKmh, impact, snap, dt) {
    const distance = 6, height = 2.6;
    if (snap) cam.yaw = yaw;
    // Exponential smoothing: feels the same at any frame rate.
    const delta = ((yaw - cam.yaw) % 360 + 540) % 360 - 180;
    cam.yaw += delta * (1 - Math.exp(-7 * dt));

    const target = tmpTarget.set(x, 0, -z);
    const desired = tmpDesired.set(
        x - Math.sin(cam.yaw * DEG) * distance, height, -(z - Math.cos(cam.yaw * DEG) * distance));
    if (snap) cam.pos.copy(desired);
    else cam.pos.lerp(desired, 1 - Math.exp(-14 * dt));

    if (impact > 3) cam.shake = Math.min(0.4, cam.shake + impact * 0.03);
    cam.shake *= Math.exp(-8 * dt);
    camera.position.copy(cam.pos);
    camera.position.x += (Math.random() - 0.5) * cam.shake;
    camera.position.y += (Math.random() - 0.5) * cam.shake;
    camera.lookAt(target.x, 1.1, target.z);

    // Widen the view a little at speed for a sense of speed.
    const fov = 62 + Math.min(12, speedKmh * 0.12);
    cam.fov += (fov - cam.fov) * (1 - Math.exp(-4 * dt));
    if (Math.abs(camera.fov - cam.fov) > 0.01) {
        camera.fov = cam.fov;
        camera.updateProjectionMatrix();
    }
}

// ---------- Automatic quality ----------
// If the device can't keep up (under ~50 fps), draw fewer pixels; if it has room to spare,
// go back up. On the lowest step shadows are switched off too. This keeps the game smooth
// on old laptops and phones without a settings menu.
const quality = { levels: [1, 0.85, 0.7, 0.55], level: 0, time: 0, frames: 0, maxRatio: 1, goodWindows: 0 };
function applyQuality() {
    renderer.setPixelRatio(quality.maxRatio * quality.levels[quality.level]);
    const shadows = quality.level < quality.levels.length - 1;
    if (renderer.shadowMap.enabled !== shadows) {
        renderer.shadowMap.enabled = shadows;
        scene.traverse(o => { if (o.material) [].concat(o.material).forEach(m => m.needsUpdate = true); });
    }
    if (debug) debug.quality = quality.level;
}
function adaptQuality(dt) {
    quality.time += dt;
    quality.frames++;
    if (quality.time < 2) return;
    const fps = quality.frames / quality.time;
    quality.time = quality.frames = 0;
    // Step down quickly, but only step back up after 6 smooth seconds, so it doesn't flicker.
    quality.goodWindows = fps > 58 ? quality.goodWindows + 1 : 0;
    if (fps < 50 && quality.level < quality.levels.length - 1) quality.level++;
    else if (quality.goodWindows >= 3 && quality.level > 0) { quality.level--; quality.goodWindows = 0; }
    else return;
    applyQuality();
}

function onResize() {
    renderer.setSize(window.innerWidth, window.innerHeight);
    camera.aspect = window.innerWidth / window.innerHeight;
    camera.updateProjectionMatrix();
}

// ---------- Called from C# ----------

export function start(dotnetRef, track) {
    dotnet = dotnetRef;
    const points = [];
    for (let i = 0; i < track.points.length; i += 2) points.push({ x: track.points[i], z: track.points[i + 1] });
    const spacing = Math.hypot(points[1].x - points[0].x, points[1].z - points[0].z);

    const canvas = document.getElementById('view');
    renderer = new THREE.WebGLRenderer({ canvas, antialias: true, powerPreference: 'high-performance' });
    quality.maxRatio = Math.min(window.devicePixelRatio, 2);
    renderer.setPixelRatio(quality.maxRatio);
    renderer.shadowMap.enabled = true;
    renderer.shadowMap.type = THREE.PCFShadowMap;

    scene = new THREE.Scene();
    scene.background = new THREE.Color(COLORS.sky);
    scene.fog = new THREE.Fog(COLORS.sky, 120, 420);

    camera = new THREE.PerspectiveCamera(62, 1, 0.1, 450); // nothing past the fog is drawn
    scene.add(new THREE.HemisphereLight(0xdff2ff, 0x4a6b3a, 1.6));
    sun = new THREE.DirectionalLight(0xffffff, 2.2);
    sun.castShadow = true;
    sun.shadow.mapSize.set(1024, 1024);
    const sc = sun.shadow.camera;
    sc.left = sc.bottom = -30; sc.right = sc.top = 30; sc.near = 1; sc.far = 150;
    scene.add(sun, sun.target);

    buildGround(points);
    buildRoad(points, track.halfWidth, track.barrierMargin, spacing, track.corners, track.kerbWidth);
    buildGrid(points, track.halfWidth);
    buildBarriers(points, track.halfWidth, track.barrierMargin);
    buildStartLine(points, track.halfWidth, track.barrierMargin);
    buildTrees(track.trees);

    kart = makeKart(COLORS.kart, false);
    pbGhost = makeKart(COLORS.pbGhost, true);
    friendGhost = makeKart(COLORS.friendGhost, true);
    sparks = makeSparks();
    minimap = setUpMinimap(points);

    window.addEventListener('keydown', onKeyDown);
    window.addEventListener('keyup', onKeyUp);
    window.addEventListener('blur', clearKeys);
    window.addEventListener('resize', onResize);
    setUpTouchButtons();
    onResize();

    if (new URLSearchParams(location.search).has('debug')) debug = window.dkcDebug = { points, state: null };

    lastTime = performance.now();
    frameId = requestAnimationFrame(frame);
    document.body.classList.add('ready');
}

export function stop() {
    cancelAnimationFrame(frameId);
    window.removeEventListener('keydown', onKeyDown);
    window.removeEventListener('keyup', onKeyUp);
    window.removeEventListener('blur', clearKeys);
    window.removeEventListener('resize', onResize);
    renderer?.dispose();
}

export async function copyText(text) {
    try {
        await navigator.clipboard.writeText(text);
    } catch {
        // Older browsers / no permission: the classic hidden-textarea trick.
        const area = document.createElement('textarea');
        area.value = text;
        document.body.appendChild(area);
        area.select();
        document.execCommand('copy');
        area.remove();
    }
}
