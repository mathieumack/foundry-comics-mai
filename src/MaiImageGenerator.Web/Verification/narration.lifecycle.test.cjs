// Credential-free lifecycle tests for the production classic script. Run with: node --test <this file>
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const source = fs.readFileSync(path.join(__dirname, "../wwwroot/js/narration.js"), "utf8");

function fixture() {
    const buttons = new Map(), objects = new Set(), callbacks = [], storage = new Map(), windowEvents = new Map();
    let plays = 0, reject = null, audio = null, serial = 0;
    class Element {
        constructor() { this.dataset = { narrationAction: "play" }; this.disabled = false; this.events = new Map(); this.isConnected = true; this.focused = false; }
        addEventListener(name, listener) { if (!this.events.has(name)) this.events.set(name, new Set()); this.events.get(name).add(listener); }
        removeEventListener(name, listener) { this.events.get(name)?.delete(listener); }
        dispatch(name) { for (const listener of [...(this.events.get(name) ?? [])]) listener(); }
        focus() { this.focused = true; }
        showModal() { this.open = true; }
        close() { this.open = false; this.dispatch("close"); }
    }
    class Media extends Element {
        constructor() { super(); audio = this; this.src = ""; this.ended = false; this.paused = true; }
        play() { plays++; this.paused = false; if (reject) { const error = reject; reject = null; return Promise.reject(error); } return Promise.resolve(); }
        pause() { this.paused = true; }
        removeAttribute() { this.src = ""; }
        load() { this.ended = false; }
    }
    const opener = new Element();
    const context = {
        Audio: Media, Blob, console,
        URL: {
            createObjectURL() { const url = `blob:test-${++serial}`; objects.add(url); return url; },
            revokeObjectURL(url) { assert.ok(objects.delete(url), `URL revoked twice: ${url}`); }
        },
        document: { getElementById: id => buttons.get(id), activeElement: opener },
        localStorage: { getItem: key => storage.get(key) ?? null, setItem: (key, value) => storage.set(key, value) },
        window: { addEventListener: (name, handler) => windowEvents.set(name, handler) }
    };
    vm.runInNewContext(source, context);
    const api = context.window.maiNarration;
    function register(id) {
        const button = new Element(); buttons.set(id, button);
        api.register(id, id, { invokeMethodAsync: (method, ...args) => { callbacks.push({ id, method, args }); return Promise.resolve(); } });
        return button;
    }
    async function start(id, run = 1) {
        const button = buttons.get(id); button.dataset.narrationAction = "play"; button.dispatch("click");
        assert.equal(await api.prepare(id, run), "ready");
    }
    return { api, register, start, callbacks, objects, storage, windowEvents, opener, Element,
        audio: () => audio, plays: () => plays, rejectNext: error => { reject = error; } };
}
const bytes = { arrayBuffer: async () => new Uint8Array([1, 2, 3]).buffer };

test("native capture unlocks synchronously; no registration autoplay; silence URL released", async () => {
    const f = fixture(), button = f.register("one");
    assert.equal(f.plays(), 0);
    assert.equal(await f.api.prepare("one", 1), "gesture_required");
    button.dispatch("click");
    assert.equal(f.plays(), 1, "Audio.play must happen before any awaited interop/network");
    assert.equal(await f.api.prepare("one", 1), "ready");
    assert.equal(f.objects.size, 0);
    assert.equal(await f.api.play("one", 1, bytes, 1), "playing");
    assert.equal(f.objects.size, 1);
    f.api.stop("one");
    assert.equal(f.objects.size, 0);
});

test("blocked unlock is an explicit actionable result, not a silent catch", async () => {
    const f = fixture(), button = f.register("one");
    f.rejectNext({ name: "NotAllowedError" });
    button.dispatch("click");
    assert.equal(await f.api.prepare("one", 1), "playback_blocked");
    assert.equal(f.objects.size, 0);
    await f.start("one", 2);
    assert.equal(await f.api.play("one", 2, bytes, 1), "playing");
});

test("stop during stream reading fences late clips and revokes all URLs", async () => {
    const f = fixture(); f.register("one"); await f.start("one");
    let resolve;
    const late = f.api.play("one", 1, { arrayBuffer: () => new Promise(done => { resolve = done; }) }, 1);
    f.api.stop("one");
    resolve(new Uint8Array([1]).buffer);
    assert.equal(await late, "stale");
    assert.equal(f.objects.size, 0);
    assert.equal(f.plays(), 1, "late stream must not reach Audio.play");
});

test("rapid source replacement prevents old media callbacks and stale play", async () => {
    const f = fixture(); f.register("one"); await f.start("one");
    await f.api.play("one", 1, bytes, 1);
    const oldEnded = [...f.audio().events.get("ended")][0];
    await f.start("one", 2);
    await f.api.play("one", 2, bytes, 1);
    oldEnded();
    assert.equal(f.callbacks.length, 0);
    f.audio().dispatch("ended");
    assert.equal(f.callbacks[0].method, "OnClipEnded");
    assert.deepEqual([...f.callbacks[0].args], [2]);
    f.api.dispose("one");
    assert.equal(f.objects.size, 0);
});

test("multiple bars share one Audio; disposal of inactive bar cannot stop active player", async () => {
    const f = fixture(), a = f.register("a"), b = f.register("b");
    await f.start("a"); await f.api.play("a", 1, bytes, 1);
    await f.start("b", 2); await f.api.play("b", 2, bytes, 1);
    assert.equal(f.callbacks[0].id, "a");
    assert.equal(f.callbacks[0].method, "OnInterrupted");
    const src = f.audio().src;
    f.api.setRate("a", 2);
    assert.equal(f.audio().playbackRate, 1, "inactive controls must not change another player's clip");
    f.api.dispose("a");
    assert.equal(a.events.get("click").size, 0);
    assert.equal(f.audio().src, src);
    assert.equal(f.objects.size, 1);
    f.api.dispose("b");
    assert.equal(b.events.get("click").size, 0);
    assert.equal(f.objects.size, 0);
});

test("pause/resume retains clip URL; speed preserves pitch and persists only validated rate", async () => {
    const f = fixture(), button = f.register("a");
    await f.start("a"); await f.api.play("a", 1, bytes, 1);
    const src = f.audio().src, plays = f.plays();
    f.api.pause("a", 1);
    for (const rate of [0.75, 1, 1.25, 1.5, 2]) f.api.setRate("a", rate);
    f.api.setRate("a", 9);
    assert.equal(f.audio().src, src);
    assert.equal(f.plays(), plays);
    assert.equal(f.audio().preservesPitch, true);
    assert.deepEqual([...f.storage], [["mai-narration-rate", "2"]]);
    button.dataset.narrationAction = "resume";
    button.dispatch("click");
    assert.equal(f.plays(), plays + 1);
    assert.equal(await f.api.resume("a", 1), "playing");
    assert.equal(f.audio().src, src);
    f.api.dispose("a");
    f.register("restored");
    await f.start("restored");
    await f.api.play("restored", 1, bytes);
    assert.equal(f.audio().playbackRate, 2, "initial playback uses the restored preference");
    f.api.dispose("restored");
});

test("a rate change during stream reading wins over the captured playback rate", async () => {
    const f = fixture(); f.register("a"); await f.start("a");
    let resolve;
    const pending = f.api.play("a", 1, {
        arrayBuffer: () => new Promise(done => { resolve = done; })
    }, 1);
    f.api.setRate("a", 2);
    const saved = [...f.storage];
    resolve(new Uint8Array([1, 2, 3]).buffer);
    assert.equal(await pending, "playing");
    assert.equal(f.audio().playbackRate, 2);
    assert.deepEqual([...f.storage], saved);
    assert.deepEqual(saved, [["mai-narration-rate", "2"]]);
    f.api.stop("a");
});

test("media errors notify the matching lifecycle and pagehide clears active audio", async () => {
    const f = fixture(); f.register("a"); await f.start("a"); await f.api.play("a", 4, bytes, 1);
    // The mismatched run must not attach or play anything.
    assert.equal(f.objects.size, 0);
    await f.api.play("a", 1, bytes, 1);
    f.audio().dispatch("error");
    assert.equal(f.callbacks[0].method, "OnPlaybackFailed");
    f.windowEvents.get("pagehide")();
    assert.equal(f.objects.size, 0);
    assert.equal(f.audio().src, "");
    assert.equal(f.callbacks[1].method, "OnInterrupted");
});

test("closing or cancelling a viewer stops any active audio and restores opener focus", async () => {
    const f = fixture(); f.register("a"); await f.start("a"); await f.api.play("a", 1, bytes, 1);
    const dialog = new f.Element();
    f.api.showViewer(dialog);
    dialog.dispatch("cancel");
    assert.equal(f.objects.size, 0);
    assert.equal(f.opener.focused, true);
    assert.equal(dialog.events.get("close").size, 0);
    assert.equal(dialog.events.get("cancel").size, 0);
    assert.equal(f.callbacks[0].method, "OnInterrupted");
});
