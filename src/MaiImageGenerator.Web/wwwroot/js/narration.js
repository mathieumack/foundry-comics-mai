// Classic interop. Only the playback rate is persisted; media and identities remain in session memory.
window.maiNarration = (() => {
    const players = new Map(), viewers = new Map(), rates = [0.75, 1, 1.25, 1.5, 2];
    let audio = null, active = null, epoch = 0, url = null, silenceUrl = null, detachMedia = null;
    const storageKey = "mai-narration-rate";
    const message = error => error?.name === "NotAllowedError" ? "playback_blocked" : "playback_error";
    const notify = (entry, method, ...args) => {
        if (!entry?.ref) return;
        entry.ref.invokeMethodAsync(method, ...args).catch(() => {
            // Expected on navigation/disconnection; never log content or exception details.
            console.warn("The narration callback is no longer available.");
        });
    };
    function getAudio() {
        if (!audio) audio = new Audio();
        audio.preservesPitch = true;
        audio.webkitPreservesPitch = true;
        return audio;
    }
    function revoke() {
        if (url) URL.revokeObjectURL(url);
        if (silenceUrl) URL.revokeObjectURL(silenceUrl);
        url = silenceUrl = null;
    }
    function clearMedia() {
        ++epoch; // Invalidate pending arrayBuffer()/play() completions before touching the element.
        detachMedia?.();
        detachMedia = null;
        if (audio) {
            audio.pause();
            audio.removeAttribute("src");
            audio.load();
            audio.muted = false;
        }
        revoke();
    }
    function stop(id, interrupted = false) {
        const entry = players.get(id);
        if (!entry || active !== entry) return; // Disposing one bar cannot stop another bar.
        const run = entry.run;
        clearMedia();
        active = null;
        entry.prime = entry.resume = null;
        if (interrupted) notify(entry, "OnInterrupted", run);
    }
    function activate(entry) {
        if (active) stop(active.id, active !== entry);
        active = entry;
        entry.run = 0;
    }
    function silence() {
        const samples = 800, view = new DataView(new ArrayBuffer(44 + samples));
        const ascii = (offset, text) => [...text].forEach((c, i) => view.setUint8(offset + i, c.charCodeAt(0)));
        ascii(0, "RIFF"); view.setUint32(4, 36 + samples, true); ascii(8, "WAVE"); ascii(12, "fmt ");
        view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, 1, true);
        view.setUint32(24, 8000, true); view.setUint32(28, 8000, true); view.setUint16(32, 1, true); view.setUint16(34, 8, true);
        ascii(36, "data"); view.setUint32(40, samples, true);
        new Uint8Array(view.buffer, 44).fill(128);
        return URL.createObjectURL(new Blob([view], { type: "audio/wav" }));
    }
    function alive(entry, version, run) {
        return players.get(entry.id) === entry && active === entry && epoch === version && entry.run === run;
    }
    function prime(entry) {
        activate(entry);
        const version = epoch, element = getAudio();
        element.muted = true;
        silenceUrl = silence();
        element.src = silenceUrl;
        // CRITICAL: this play() is in the native click capture stack, before Blazor/WASM or HTTP awaits.
        entry.prime = element.play().then(() => {
            if (active !== entry || epoch !== version) return "stale";
            element.pause();
            element.removeAttribute("src");
            element.muted = false;
            revoke();
            return "ready";
        }, error => {
            if (active !== entry || epoch !== version) return "stale";
            clearMedia();
            return message(error); // Returned to .NET, never swallowed or replaced by browser TTS.
        });
    }
    function register(id, buttonId, ref) {
        dispose(id);
        const button = document.getElementById(buttonId);
        if (!button) throw new Error("The narration control is not available.");
        getAudio();
        let rate = 1;
        try {
            const saved = Number(localStorage.getItem(storageKey));
            if (rates.includes(saved)) rate = saved;
        } catch { console.warn("The narration speed preference could not be read."); }
        const entry = { id, button, ref, rate, run: 0, prime: null, resume: null };
        entry.listener = () => {
            if (button.disabled) return;
            if (button.dataset.narrationAction === "play") prime(entry);
            else if (button.dataset.narrationAction === "pause" && active === entry) audio.pause();
            else if (button.dataset.narrationAction === "resume" && active === entry) {
                // Resume also preserves the native gesture. Do not recreate the clip or its URL.
                entry.resume = audio.ended ? Promise.resolve("ended") :
                    audio.play().then(() => "playing", error => message(error));
            }
        };
        button.addEventListener("click", entry.listener, true);
        players.set(id, entry);
        return rate;
    }
    async function prepare(id, run) {
        const entry = players.get(id);
        if (!entry || active !== entry || !entry.prime) return "gesture_required";
        entry.run = run;
        return await entry.prime;
    }
    async function play(id, run, streamRef, rate) {
        const entry = players.get(id), version = epoch;
        if (!entry || !alive(entry, version, run)) return "stale";
        const bytes = await streamRef.arrayBuffer();
        if (!alive(entry, version, run)) return "stale";
        detachMedia?.();
        if (url) URL.revokeObjectURL(url);
        url = URL.createObjectURL(new Blob([bytes], { type: "audio/mpeg" }));
        audio.src = url;
        audio.playbackRate = rates.includes(rate) ? rate : entry.rate;
        audio.preservesPitch = true;
        const ended = () => { if (alive(entry, version, run)) notify(entry, "OnClipEnded", run); };
        const failed = () => { if (alive(entry, version, run)) notify(entry, "OnPlaybackFailed", run, "playback_error"); };
        audio.addEventListener("ended", ended);
        audio.addEventListener("error", failed);
        detachMedia = () => {
            audio?.removeEventListener("ended", ended);
            audio?.removeEventListener("error", failed);
        };
        try {
            await audio.play();
            return alive(entry, version, run) ? "playing" : "stale";
        } catch (error) { return alive(entry, version, run) ? message(error) : "stale"; }
    }
    function pause(id, run) {
        const entry = players.get(id);
        if (entry && active === entry && entry.run === run) audio.pause();
    }
    async function resume(id, run) {
        const entry = players.get(id), version = epoch;
        if (!entry || !alive(entry, version, run)) return "stale";
        if (!entry.resume) return "gesture_required";
        const result = await entry.resume;
        entry.resume = null;
        return alive(entry, version, run) ? result : "stale";
    }
    function setRate(id, rate) {
        const entry = players.get(id);
        if (!entry || !rates.includes(rate)) return;
        entry.rate = rate;
        if (active === entry && audio) audio.playbackRate = rate;
        try { localStorage.setItem(storageKey, String(rate)); }
        catch { console.warn("The narration speed preference could not be stored."); }
    }
    function follow(id) {
        const item = document.getElementById(id);
        if (item && item.closest("details")?.open)
            item.scrollIntoView({ block: "nearest", behavior: "instant" });
    }
    function dispose(id) {
        const entry = players.get(id);
        if (!entry) return;
        stop(id);
        entry.button.removeEventListener("click", entry.listener, true);
        entry.ref = entry.prime = entry.resume = null;
        players.delete(id);
        if (players.size === 0) { clearMedia(); audio = null; }
    }
    function closeViewer(dialog) {
        if (active) stop(active.id, true); // Every close path stops even a player outside this viewer.
        const viewer = viewers.get(dialog);
        if (!viewer) { if (dialog?.open) dialog.close(); return; }
        dialog.removeEventListener("close", viewer.close);
        dialog.removeEventListener("cancel", viewer.close);
        viewers.delete(dialog);
        // Remove modal inertness before focusing outside, including cancel and programmatic removal.
        if (dialog.open) dialog.close();
        if (viewer.opener?.isConnected) viewer.opener.focus({ preventScroll: true });
    }
    function showViewer(dialog) {
        if (!dialog || dialog.open) return;
        const viewer = { opener: document.activeElement, close: () => closeViewer(dialog) };
        viewers.set(dialog, viewer);
        dialog.addEventListener("close", viewer.close);
        dialog.addEventListener("cancel", viewer.close);
        dialog.showModal();
    }
    window.addEventListener("pagehide", () => {
        if (active) stop(active.id, true);
        clearMedia();
        for (const dialog of [...viewers.keys()]) closeViewer(dialog);
    });
    return { register, prepare, play, pause, resume, stop, setRate, follow, dispose, showViewer, closeViewer };
})();
