// Draws the race with three.js and runs the frame loop.
//
// The race itself runs in C# (GameScreen.razor.cs). Every animation frame we read the
// controls, call C#'s Tick with the time that passed, and it answers with where the kart
// and ghosts are. This file turns that into pictures. The other files in this folder:
//   input.js    keyboard, gamepad, touch buttons
//   world.js    sky, grass, track, barriers, start line, grandstand, trees
//   trackside.js advert boards, braking boards, chevrons, marshal posts, pits, bushes
//   kart.js     kart models
//   effects.js  smoke, dust, sparks, skid marks
//   minimap.js  the map in the corner
//   coach.js    braking markers and corner-speed boards
//   geometry.js helpers for building meshes
//
// Coordinates: the game uses x/z on the ground with heading 0 = +z and 90 = +x (like
// Unity). three.js is right-handed, so we flip z: world (x, z) -> three (x, y, -z),
// and a heading of `yaw` degrees becomes rotation.y = -yaw in radians.

import * as THREE from '../lib/three/three.module.min.js';
import { readControls, startInput, stopInput } from './input.js';
import { setUpMinimap, drawMinimap } from './minimap.js';
import { buildSky, buildGround, buildTrack, buildStart, buildGrandstand, buildTrees, trackFrames, blobTexture, SKY, SUN_DIRECTION } from './world.js';
import { makeKart, REAR_WHEELS } from './kart.js';
import { buildTrackside, buildBushes, buildPits } from './trackside.js';
import { Particles, SkidMarks } from './effects.js';
import { softDot } from './geometry.js';
import { buildCornerMarkers } from './coach.js';

const DEG = Math.PI / 180;
const COLORS = { kart: 0xbf3a2b, pbGhost: 0x9be7ff, friendGhost: 0xffd23f };

let tick = null;            // calls C#'s Tick (fast [JSExport] route, or JSON fallback)
let renderer, scene, camera, sun, sky;
let kart, pbGhost, friendGhost;
let smoke, sparks, skids, startLights;
let frameId = 0;
let lastTime = 0;
// Opening the game with ?debug exposes the latest state as window.dkcDebug (for automated tests).
let debug = null;

const tmpTarget = new THREE.Vector3(), tmpDesired = new THREE.Vector3();
const cam = { yaw: 0, pos: new THREE.Vector3(), fov: 62, shake: 0 };
// Where the camera may go: inside the barriers. Without this, the camera swings out behind the
// barrier in tight corners and you look at the back of a sign instead of the road.
const camLimit = { frames: null, max: 0, index: 0 };
function keepCameraInside(pos) {
    const fr = camLimit.frames;
    if (!fr) return;
    const n = fr.length, x = pos.x, z = -pos.z;   // three -> world
    // The nearest track point is close to last frame's, so only look around it.
    let best = camLimit.index, bestD = Infinity;
    const range = camLimit.searched ? 12 : Math.ceil(n / 2);
    for (let k = -range; k <= range; k++) {
        const i = ((camLimit.index + k) % n + n) % n, f = fr[i];
        const d = (f.x - x) ** 2 + (f.z - z) ** 2;
        if (d < bestD) { bestD = d; best = i; }
    }
    camLimit.index = best; camLimit.searched = true;
    if (bestD > 900) { camLimit.searched = false; return; }   // far away (e.g. a restart): search everything next time
    const f = fr[best];
    const side = (x - f.x) * f.rx + (z - f.z) * f.rz;
    const over = Math.abs(side) - camLimit.max;
    if (over <= 0) return;
    const push = -Math.sign(side) * over;
    pos.x += f.rx * push;
    pos.z -= f.rz * push;
}
const fx = { lastSpeed: 0, smokeDebt: 0 };

// ---------- Talking to C# ----------

/**
 * Find the fastest way to call C#'s Tick. [JSExport] methods are reached through the .NET
 * runtime's getAssemblyExports. If anything about that isn't available, fall back to
 * Blazor's normal (slower, JSON-based) invokeMethod so the game still works.
 */
async function connectTick(dotnetRef) {
    try {
        const runtime = globalThis.Blazor?.runtime
            ?? (typeof globalThis.getDotnetRuntime === 'function' ? globalThis.getDotnetRuntime(0) : null);
        if (runtime?.getAssemblyExports) {
            const exports = await runtime.getAssemblyExports('DailyKartCup.Web.dll');
            const fast = exports?.DailyKartCup?.Web?.Components?.GameInterop?.Tick;
            if (typeof fast === 'function') return { fn: fast, fast: true };
        }
    } catch (e) {
        console.warn('Fast C# calls not available, using the slower route.', e);
    }
    return { fn: (...args) => dotnetRef.invokeMethod('Tick', ...args), fast: false };
}

// ---------- Karts ----------

function placeKart(k, x, z, yaw) {
    k.position.set(x, 0, -z);
    k.rotation.y = -yaw * DEG;
}

/** Where a point on the kart (kart space, metres) is in the world, written into `out`. */
function kartPoint(lx, lz, out) {
    const r = kart.rotation.y, c = Math.cos(r), s = Math.sin(r);
    out.x = kart.position.x + lx * c + lz * s;
    out.z = kart.position.z - lx * s + lz * c;
    return out;
}
const wheelPos = { x: 0, z: 0 };

// ---------- Effects ----------

function updateEffects(out, c, dt) {
    const speed = out[3], lateral = out[19], runOff = out[20] === 1;
    const racing = out[15] === 1;

    fx.lastSpeed = speed;
    const sliding = Math.abs(lateral) > 1.5 && speed > 20;
    // The car is planted: no smoke for braking or cornering at the limit, only for a real slide (after a wall hit).
    const skidding = racing && !runOff && sliding;

    // Skid marks from both rear wheels.
    if (skidding) {
        REAR_WHEELS.forEach(([lx, lz], w) => { kartPoint(lx, lz, wheelPos); skids.add(w, wheelPos.x, wheelPos.z); });
    } else {
        skids.lift();
    }

    // Backwards direction of the kart (three.js coordinates).
    const bx = Math.sin(kart.rotation.y), bz = Math.cos(kart.rotation.y);

    // Tyre smoke (on the road) or dust (on grass and gravel).
    const dusty = runOff && speed > 8;
    const smokeRate = dusty ? 50 : skidding ? 18 : 0;
    fx.smokeDebt += smokeRate * dt;
    while (fx.smokeDebt >= 1) {
        fx.smokeDebt--;
        const [lx, lz] = REAR_WHEELS[Math.random() < 0.5 ? 0 : 1];
        kartPoint(lx, lz + 0.2, wheelPos);
        const spread = () => (Math.random() - 0.5) * 1.2;
        if (dusty) {
            smoke.spawn(wheelPos.x, 0.3, wheelPos.z, bx * 2 + spread(), 1 + Math.random(), bz * 2 + spread(),
                0.5, 2.2, 0.9, 0.78, 0.68, 0.5, 0.55);
        } else {
            smoke.spawn(wheelPos.x, 0.25, wheelPos.z, bx * 1.5 + spread(), 0.6 + Math.random() * 0.6, bz * 1.5 + spread(),
                0.45, 2.0, 1.1, 0.9, 0.9, 0.92, 0.32);
        }
    }

    // Sparks when the kart hits a barrier, more the harder the hit.
    const impact = out[6];
    if (impact > 2) {
        for (let i = 0; i < Math.min(30, impact * 3); i++) {
            const [lx, lz] = REAR_WHEELS[i % 2];
            kartPoint(lx, lz - 1.2, wheelPos);
            const side = (Math.random() - 0.5) * 6;
            sparks.spawn(wheelPos.x, 0.3, wheelPos.z,
                bx * 3 + bz * side, 1.5 + Math.random() * 3, bz * 3 - bx * side,
                0.15 + Math.random() * 0.1, -0.1, 0.25 + Math.random() * 0.2,
                1.0, 0.75, 0.3, 1, 3);
        }
    }

    // Particle size in pixels depends on the screen height and field of view.
    const pixelScale = renderer.domElement.height * 0.5 * camera.projectionMatrix.elements[5];
    const maxSize = renderer.domElement.height * 0.18;
    smoke.update(dt, pixelScale, maxSize);
    sparks.update(dt, pixelScale, maxSize);   // sparks only come from wall hits now
}

// ---------- Loop ----------

function frame(now) {
    frameId = requestAnimationFrame(frame);
    const dt = Math.min(0.1, (now - lastTime) / 1000 || 0);
    lastTime = now;

    // Read the controls as late as possible, right before the physics, for the least input lag.
    const c = readControls(debug && debug.control);
    const t0 = performance.now();
    const out = tick(dt, c.throttle, c.steer, c.restart, c.toggleGhosts);
    const t1 = performance.now();
    if (!out || out.length < 24) return;
    if (debug) debug.state = out;

    const [x, z, yaw, speedKmh, wheel, , impact] = out;
    updateHudText(out[17], speedKmh, out[21], out[22]);
    placeKart(kart, x, z, yaw);
    // Body roll: the kart leans out of the corner a little, more the faster and harder it turns.
    kart.rotation.z = -wheel * Math.min(1, speedKmh / 90) * 0.05;
    const spin = (speedKmh / 3.6) * dt / 0.3;
    for (const w of kart.userData.wheels) {
        w.wheel.rotation.x -= spin;
        if (w.front) w.pivot.rotation.y = -wheel * 0.35;
    }

    pbGhost.visible = out[7] === 1;
    if (pbGhost.visible) placeKart(pbGhost, out[8], out[9], out[10]);
    friendGhost.visible = out[11] === 1;
    if (friendGhost.visible) placeKart(friendGhost, out[12], out[13], out[14]);

    updateEffects(out, c, dt);
    updateCamera(x, z, yaw, speedKmh, out[23], impact, out[16] === 1, dt);
    sky.position.set(camera.position.x, 0, camera.position.z);  // the sky is always "far away"
    followWithShadows(kart.position);
    updateStartLights(out[15], out[17]);

    renderer.render(scene, camera);
    drawMinimap(out);
    adaptQuality(dt);
    if (debug) {
        const t2 = performance.now();
        debug.ms = debug.ms || { tick: 0, draw: 0, frames: 0 };
        debug.ms.tick += t1 - t0; debug.ms.draw += t2 - t1; debug.ms.frames++;
        debug.drawCalls = renderer.info.render.calls;
        debug.triangles = renderer.info.render.triangles;
    }
}

// The timer, speed and live gaps change every frame, so we write them here instead of
// asking Blazor to redraw the whole HUD 60 times a second.
let timerEl = null, speedEl = null;
const gapEls = { pb: null, rival: null };
function updateGap(key, seconds) {
    let el = gapEls[key];
    if (!el?.isConnected) el = gapEls[key] = document.getElementById('gap-' + key);
    if (!el) return;
    const on = Number.isFinite(seconds);
    const row = el.parentElement;
    if (row.classList.contains('on') !== on) row.classList.toggle('on', on);
    if (!on) return;
    const text = (seconds <= 0 ? '-' : '+') + Math.abs(seconds).toFixed(2);
    if (el.textContent !== text) {
        el.textContent = text;
        el.className = seconds <= 0 ? 'faster' : 'slower';
    }
}
function updateHudText(frames, speedKmh, gapPb, gapRival) {
    updateGap('pb', gapPb);
    updateGap('rival', gapRival);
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

// Two camera views, V switches. "Close" sits low and tight behind the car, so the car fills
// the bottom of the screen and the road rushes underneath: most of the feeling of speed.
// "Far" is the older, higher view that shows more of the road ahead.
const VIEWS = {
    close: { distance: 3.15, height: 1.4, lookAhead: 9, lookHeight: 0.7, follow: 12, grow: 0.3, posFollow: 30 },
    far: { distance: 5.3, height: 2.0, lookAhead: 0, lookHeight: 1.0, follow: 7, grow: 0.9, posFollow: 14 },
};
let view = localStorage.getItem('dkc-view') === 'far' ? 'far' : 'close';
// C hides or shows the corner coach (the next-corner and how-did-it-go messages).
document.body.classList.toggle('coach-off', localStorage.getItem('dkc-coach') === 'off');
function onViewKey(e) {
    if (e.repeat) return;
    if (e.code === 'KeyV') {
        view = view === 'close' ? 'far' : 'close';
        localStorage.setItem('dkc-view', view);
    } else if (e.code === 'KeyC') {
        const off = document.body.classList.toggle('coach-off');
        localStorage.setItem('dkc-coach', off ? 'off' : 'on');
    }
}

function updateCamera(x, z, yaw, speedKmh, topKmh, impact, snap, dt) {
    // 0 standing still .. 1 at top speed.
    const pace = Math.max(0, speedKmh / Math.max(topKmh, 1));
    const v = VIEWS[view];
    // At speed the camera drops back a little, so you can still see the next corner coming.
    const distance = v.distance + pace * v.grow, height = v.height + pace * 0.15;
    if (snap) cam.yaw = yaw;
    // Exponential smoothing: feels the same at any frame rate.
    const delta = ((yaw - cam.yaw) % 360 + 540) % 360 - 180;
    cam.yaw += delta * (1 - Math.exp(-v.follow * dt));

    const target = tmpTarget.set(x, 0, -z);
    const desired = tmpDesired.set(
        x - Math.sin(cam.yaw * DEG) * distance, height, -(z - Math.cos(cam.yaw * DEG) * distance));
    if (snap) cam.pos.copy(desired);
    else cam.pos.lerp(desired, 1 - Math.exp(-v.posFollow * dt));
    keepCameraInside(cam.pos);

    if (impact > 3) cam.shake = Math.min(0.4, cam.shake + impact * 0.03);
    cam.shake *= Math.exp(-8 * dt);
    camera.position.copy(cam.pos);
    camera.position.x += (Math.random() - 0.5) * cam.shake;
    camera.position.y += (Math.random() - 0.5) * cam.shake;
    // A faint buzz at speed, like the camera is bolted to a kart: a few millimetres, fast.
    cam.time = (cam.time || 0) + dt;
    const buzz = 0.012 * pace * pace;
    camera.position.y += Math.sin(cam.time * 61) * buzz + Math.sin(cam.time * 37) * buzz * 0.6;
    // Look a little ahead of the car (along the camera's heading), not at the car itself.
    camera.lookAt(target.x + Math.sin(cam.yaw * DEG) * v.lookAhead, v.lookHeight, target.z - Math.cos(cam.yaw * DEG) * v.lookAhead);

    // Widen the view a little with speed: things at the edges rush past faster.
    const fov = 62 + 10 * Math.min(1, pace) ** 2;
    cam.fov += (fov - cam.fov) * (1 - Math.exp(-4 * dt));
    if (Math.abs(camera.fov - cam.fov) > 0.01) {
        camera.fov = cam.fov;
        camera.updateProjectionMatrix();
    }
    drawSpeedLines(Math.max(0, (pace - 0.7) / 0.3) * 0.5, dt);
    setVignette(0.25 + 0.75 * Math.max(0, (pace - 0.4) / 0.6));
}

// ---------- Vignette ----------
// Darker screen edges that close in a little with speed: draws the eye to the road ahead.
// It is a CSS gradient on its own layer, so changing its opacity costs (almost) nothing.
let vignetteEl = null, vignetteValue = -1;
function setVignette(v) {
    if (!vignetteEl?.isConnected) {
        vignetteEl = document.getElementById('vignette');
        vignetteValue = -1;
        if (!vignetteEl) return;
    }
    if (Math.abs(v - vignetteValue) < 0.02) return;
    vignetteValue = v;
    vignetteEl.style.opacity = v.toFixed(2);
}

// ---------- Speed lines ----------
// Thin streaks rushing out from the middle of the screen near top speed.
// A plain 2D canvas over the 3D view at half resolution: cheap, and no extra 3D work.
let lines = null, linesCtx = null, linesVisible = false;
function drawSpeedLines(intensity, dt) {
    const canvas = document.getElementById('speedlines');
    if (!canvas) return;
    if (!linesCtx) {
        linesCtx = canvas.getContext('2d');
        lines = Array.from({ length: 40 }, () => ({ angle: Math.random() * Math.PI * 2, t: Math.random() }));
    }
    const w = Math.round(window.innerWidth / 2), h = Math.round(window.innerHeight / 2);
    if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h; }
    if (intensity <= 0.02) {
        if (linesVisible) { linesCtx.clearRect(0, 0, w, h); linesVisible = false; }
        return;
    }
    linesVisible = true;
    const ctx = linesCtx, cx = w / 2, cy = h * 0.45, reach = Math.hypot(w, h) * 0.6;
    ctx.clearRect(0, 0, w, h);
    ctx.lineWidth = 1.5;
    ctx.strokeStyle = '#ffffff';
    for (const l of lines) {
        l.t += dt * (1.6 + intensity);
        if (l.t > 1) { l.t -= 1; l.angle = Math.random() * Math.PI * 2; }
        const r0 = reach * (0.45 + 0.6 * l.t), r1 = r0 + reach * (0.08 + 0.12 * intensity);
        const dx = Math.cos(l.angle), dy = Math.sin(l.angle);
        ctx.globalAlpha = Math.min(0.55, intensity * 0.35) * (1 - l.t);
        ctx.beginPath();
        ctx.moveTo(cx + dx * r0, cy + dy * r0);
        ctx.lineTo(cx + dx * r1, cy + dy * r1);
        ctx.stroke();
    }
    ctx.globalAlpha = 1;
}

// ---------- Shadows ----------
// The shadow map only covers a 50 x 50 m square around the kart, so it can be sharp.
// The square follows the kart, but in steps of exactly one shadow-map pixel: moving it by
// part of a pixel makes shadow edges crawl and flicker ("shimmering").

const SHADOW_SIZE = 25, SHADOW_MAP = 1024;
const lightRight = new THREE.Vector3(), lightUp = new THREE.Vector3(), snapped = new THREE.Vector3();
function setUpShadowBasis() {
    const forward = SUN_DIRECTION.clone().negate();
    lightRight.crossVectors(forward, new THREE.Vector3(0, 1, 0)).normalize();
    lightUp.crossVectors(lightRight, forward).normalize();
}
function followWithShadows(p) {
    const texel = SHADOW_SIZE * 2 / SHADOW_MAP;
    const r = p.dot(lightRight), u = p.dot(lightUp);
    snapped.copy(p)
        .addScaledVector(lightRight, Math.round(r / texel) * texel - r)
        .addScaledVector(lightUp, Math.round(u / texel) * texel - u);
    sun.target.position.copy(snapped);
    sun.position.copy(snapped).addScaledVector(SUN_DIRECTION, 60);
    sun.target.updateMatrixWorld();
}

// ---------- Start lights ----------
const LIGHT_OFF = new THREE.Color(0x2a0a0a), LIGHT_RED = new THREE.Color(0xff2a1a), LIGHT_GREEN = new THREE.Color(0x2aff5a);
let lightsState = -1;
function updateStartLights(raceState, frames) {
    const want = raceState === 0 ? 1 : raceState === 1 && frames < 90 ? 2 : 0;
    if (want === lightsState) return;
    lightsState = want;
    startLights.material.color.copy(want === 1 ? LIGHT_RED : want === 2 ? LIGHT_GREEN : LIGHT_OFF);
}

// ---------- Automatic quality ----------
// If the device can't keep up (under ~50 fps), step down; if it has room to spare, step back
// up. Each step either draws fewer pixels (the picture is scaled up, slightly softer) or
// switches the real shadows off (the soft spot under the kart stays). This keeps the game
// smooth on old laptops and phones without a settings menu. ?quality=0..4 pins a level (tests).
const LEVELS = [
    { resolution: 1, shadows: true },
    { resolution: 0.85, shadows: true },
    { resolution: 0.85, shadows: false },
    { resolution: 0.7, shadows: false },
    { resolution: 0.55, shadows: false },
];
const quality = { level: 0, time: 0, frames: 0, maxRatio: 1, goodWindows: 0, pinned: false };
function applyQuality() {
    const { resolution, shadows } = LEVELS[quality.level];
    renderer.setPixelRatio(quality.maxRatio * resolution);
    if (renderer.shadowMap.enabled !== shadows) {
        renderer.shadowMap.enabled = shadows;
        scene.traverse(o => { if (o.material) [].concat(o.material).forEach(m => m.needsUpdate = true); });
    }
    if (debug) debug.quality = quality.level;
}
function adaptQuality(dt) {
    if (quality.pinned) return;
    quality.time += dt;
    quality.frames++;
    if (quality.time < 2) return;
    const fps = quality.frames / quality.time;
    quality.time = quality.frames = 0;
    // Step down quickly, but only step back up after 6 smooth seconds, so it doesn't flicker.
    quality.goodWindows = fps > 58 ? quality.goodWindows + 1 : 0;
    if (fps < 50 && quality.level < LEVELS.length - 1) quality.level++;
    else if (quality.goodWindows >= 3 && quality.level > 0) { quality.level--; quality.goodWindows = 0; }
    else return;
    applyQuality();
}

/**
 * True if the browser draws 3D on the CPU instead of a graphics card (e.g. hardware
 * acceleration is switched off, or a very old driver). Everything is much slower then,
 * so we start at a lower quality and skip anti-aliasing.
 */
function isSoftwareRenderer() {
    try {
        const gl = document.createElement('canvas').getContext('webgl2');
        if (!gl) return false;
        const info = gl.getExtension('WEBGL_debug_renderer_info');
        const name = info ? gl.getParameter(info.UNMASKED_RENDERER_WEBGL) : gl.getParameter(gl.RENDERER);
        gl.getExtension('WEBGL_lose_context')?.loseContext();
        return /swiftshader|llvmpipe|software|basic render/i.test(String(name));
    } catch {
        return false;
    }
}

function onResize() {
    renderer.setSize(window.innerWidth, window.innerHeight);
    camera.aspect = window.innerWidth / window.innerHeight;
    camera.updateProjectionMatrix();
}

// ---------- Called from C# ----------

export async function start(dotnetRef, track) {
    const connection = await connectTick(dotnetRef);
    tick = connection.fn;

    const points = [];
    for (let i = 0; i < track.points.length; i += 2) points.push({ x: track.points[i], z: track.points[i + 1] });
    const frames = trackFrames(points);
    camLimit.frames = frames;
    camLimit.max = track.halfWidth + track.barrierMargin - 0.5;
    camLimit.searched = false;
    const params = new URLSearchParams(location.search);

    const canvas = document.getElementById('view');
    const dpr = window.devicePixelRatio || 1;
    const software = isSoftwareRenderer();
    // Anti-aliasing (smooth edges) costs a lot of pixel work. Skip it on sharp (high-DPI)
    // screens, where the pixels are tiny anyway, and when there is no graphics card.
    renderer = new THREE.WebGLRenderer({ canvas, antialias: dpr < 1.5 && !software, powerPreference: 'high-performance' });
    quality.maxRatio = Math.min(dpr, 2);
    renderer.setPixelRatio(quality.maxRatio);
    // "Neutral" tone mapping keeps colours bright and true (the red car stays red), and only
    // rolls off the very brightest highlights. ACES, which we used before, made everything
    // a little darker and greyer.
    renderer.toneMapping = THREE.NeutralToneMapping;
    renderer.toneMappingExposure = 1.0;
    renderer.shadowMap.enabled = true;
    renderer.shadowMap.type = THREE.PCFShadowMap;
    const anisotropy = Math.min(8, renderer.capabilities.getMaxAnisotropy()); // sharper road far away

    scene = new THREE.Scene();
    scene.background = SKY.horizon.clone();
    scene.fog = new THREE.Fog(SKY.horizon, 110, 420);
    camera = new THREE.PerspectiveCamera(62, 1, 0.1, 450); // nothing past the fog is drawn

    // Soft, warm light: lots of fill from the sky and a gentle sun. Shadows are there but
    // never black, which gives the calm, painted look.
    scene.add(new THREE.HemisphereLight(0xf3efe4, 0x8c9a6c, 1.7));
    sun = new THREE.DirectionalLight(0xfff0d8, 2.1);
    sun.castShadow = true;
    sun.shadow.mapSize.set(SHADOW_MAP, SHADOW_MAP);
    sun.shadow.bias = -0.0004;
    sun.shadow.normalBias = 0.03;
    const sc = sun.shadow.camera;
    sc.left = sc.bottom = -SHADOW_SIZE; sc.right = sc.top = SHADOW_SIZE; sc.near = 1; sc.far = 140;
    scene.add(sun, sun.target);
    setUpShadowBasis();

    // Everything that never moves.
    buildGround(scene, points, anisotropy);
    buildTrack(scene, track, frames, anisotropy);
    startLights = buildStart(scene, track, frames);
    const stand = buildGrandstand(scene, track, frames);
    const pits = buildPits(scene, track, frames, stand?.side);
    buildTrackside(scene, track, frames, [stand, pits], anisotropy);
    buildBushes(scene, track, frames, [stand, pits]);
    buildTrees(scene, track.trees, stand, pits);
    if (track.coach) buildCornerMarkers(scene, frames, track.halfWidth, track.coach);
    // Static objects never move, so work out their position matrices once instead of every frame.
    scene.traverse(o => { o.updateMatrix(); o.matrixAutoUpdate = false; });
    sun.matrixAutoUpdate = sun.target.matrixAutoUpdate = true;

    // Things that move.
    sky = buildSky(scene);
    const blob = blobTexture();
    kart = makeKart(scene, COLORS.kart, false, blob);
    pbGhost = makeKart(scene, COLORS.pbGhost, true, blob);
    friendGhost = makeKart(scene, COLORS.friendGhost, true, blob);
    smoke = new Particles(scene, 260, softDot(64, 0));
    sparks = new Particles(scene, 160, softDot(32, 0.3), true);
    skids = new SkidMarks(scene);
    setUpMinimap(points);

    startInput();
    window.addEventListener("keydown", onViewKey);
    window.addEventListener('resize', onResize);
    onResize();

    if (params.has("debug")) debug = window.dkcDebug = { points, state: null, fastInterop: connection.fast, software, scene, renderer, effects: { smoke, sparks, skids } };
    if (software) {
        quality.level = 3;   // start low; adaptQuality still moves up if there is room
        applyQuality();
    }
    if (params.has('quality')) {
        quality.level = Math.max(0, Math.min(LEVELS.length - 1, parseInt(params.get('quality'), 10) || 0));
        quality.pinned = true;
        applyQuality();
    }

    lastTime = performance.now();
    frameId = requestAnimationFrame(frame);
    document.body.classList.add('ready');
}

export function stop() {
    cancelAnimationFrame(frameId);
    stopInput();
    window.removeEventListener("keydown", onViewKey);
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
