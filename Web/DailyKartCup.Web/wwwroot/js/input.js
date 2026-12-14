// Keyboard, gamepad and on-screen touch buttons.
//
// Input is read once per frame, right before the physics runs (see frame() in game.js),
// so a key press reaches the kart in the very next frame that is drawn.

const keys = new Set();
const touch = new Set();
let restartEdge = false;
let ghostsEdge = false;
let padRestartWasDown = false;

// One object reused every frame instead of a new one: less garbage for the browser to clean up.
const controls = { throttle: 0, steer: 0, drift: false, restart: false, toggleGhosts: false };

function typingInForm(e) {
    const t = e.target;
    return t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA');
}

const GAME_KEYS = new Set(['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', 'Space']);

function onKeyDown(e) {
    if (typingInForm(e)) return;
    if (GAME_KEYS.has(e.code)) e.preventDefault();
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

const held = (a, b) => keys.has(a) || keys.has(b);

/** What the player is pressing right now. `robot` (tests) overrides the controls. */
export function readControls(robot) {
    let throttle, steer, drift;
    if (robot) {
        ({ throttle, steer, drift } = robot);
    } else {
        throttle = (held('KeyW', 'ArrowUp') || touch.has('gas') ? 1 : 0) - (held('KeyS', 'ArrowDown') || touch.has('brake') ? 1 : 0);
        steer = (held('KeyD', 'ArrowRight') || touch.has('right') ? 1 : 0) - (held('KeyA', 'ArrowLeft') || touch.has('left') ? 1 : 0);
        drift = held('Space', 'ShiftLeft') || keys.has('ShiftRight') || touch.has('drift');

        // First connected gamepad: triggers for throttle/brake, left stick to steer, A or RB to drift.
        const pads = navigator.getGamepads ? navigator.getGamepads() : null;
        let pad = null;
        if (pads) for (let i = 0; i < pads.length && !pad; i++) pad = pads[i];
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
    }

    controls.throttle = Math.max(-1, Math.min(1, throttle));
    controls.steer = Math.max(-1, Math.min(1, steer));
    controls.drift = !!drift;
    controls.restart = restartEdge;
    controls.toggleGhosts = ghostsEdge;
    restartEdge = ghostsEdge = false;
    return controls;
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

export function startInput() {
    window.addEventListener('keydown', onKeyDown);
    window.addEventListener('keyup', onKeyUp);
    window.addEventListener('blur', clearKeys);
    setUpTouchButtons();
}

export function stopInput() {
    window.removeEventListener('keydown', onKeyDown);
    window.removeEventListener('keyup', onKeyUp);
    window.removeEventListener('blur', clearKeys);
}
