(() => {
    const RATE = 16000;
    let current = null;

    function supported() {
        return !!(window.isSecureContext && navigator.mediaDevices?.getUserMedia &&
            window.AudioContext && window.AudioWorklet && window.AudioWorkletNode &&
            document.queryCommandSupported?.('insertText'));
    }

    function wav(chunks, samples) {
        const bytes = samples * 2;
        const header = new DataView(new ArrayBuffer(44));
        const ascii = (offset, text) => [...text].forEach((c, i) => header.setUint8(offset + i, c.charCodeAt(0)));
        ascii(0, 'RIFF'); header.setUint32(4, 36 + bytes, true); ascii(8, 'WAVE');
        ascii(12, 'fmt '); header.setUint32(16, 16, true); header.setUint16(20, 1, true);
        header.setUint16(22, 1, true); header.setUint32(24, RATE, true);
        header.setUint32(28, RATE * 2, true); header.setUint16(32, 2, true); header.setUint16(34, 16, true);
        ascii(36, 'data'); header.setUint32(40, bytes, true);
        return new Blob([header, ...chunks], { type: 'audio/wav' });
    }

    function release(state) {
        clearInterval(state.timer);
        state.stream?.getTracks().forEach(track => track.stop());
        state.node?.disconnect();
        state.source?.disconnect();
        state.mute?.disconnect();
        if (state.context.state !== 'closed') return state.context.close();
        return Promise.resolve();
    }

    async function start(id, maxSeconds, dotNet) {
        if (!supported() || current) return 'dictation_unavailable';
        const context = new AudioContext();
        const state = { id, context, chunks: [], samples: 0, limit: RATE * maxSeconds, dotNet, stopping: false, limitSent: false };
        current = state;
        try {
            await context.resume();
            state.stream = await navigator.mediaDevices.getUserMedia({
                audio: { channelCount: 1, echoCancellation: true, noiseSuppression: true, autoGainControl: true }
            });
            if (current !== state) { await release(state); return 'dictation_unavailable'; }
            await context.audioWorklet.addModule(new URL('js/dictation-worklet.js', document.baseURI).href);
            if (current !== state) { await release(state); return 'dictation_unavailable'; }
            const node = state.node = new AudioWorkletNode(context, 'dictation-capture', {
                numberOfInputs: 1, numberOfOutputs: 1, channelCount: 1, channelCountMode: 'explicit'
            });
            state.source = context.createMediaStreamSource(state.stream);
            state.mute = context.createGain();
            state.mute.gain.value = 0;
            state.source.connect(node).connect(state.mute).connect(context.destination);
            node.port.onmessage = ({ data }) => {
                if (data === 'flushed') { state.flushed?.(); return; }
                if (current !== state) return;
                const count = Math.min(data.length, state.limit - state.samples);
                if (count > 0) {
                    const chunk = new Int16Array(data.buffer, data.byteOffset, count).slice();
                    state.chunks.push(chunk);
                    state.samples += count;
                    state.rms = Math.sqrt(chunk.reduce((sum, value) => sum + (value / 32768) ** 2, 0) / count);
                }
                if (state.samples >= state.limit) limit(state);
            };
            node.onprocessorerror = () => {
                cancel(id);
                dotNet.invokeMethodAsync('OnCaptureFailed');
            };
            const started = performance.now();
            state.timer = setInterval(() => {
                if (current !== state || state.stopping) return;
                const seconds = Math.min(maxSeconds, Math.floor((performance.now() - started) / 1000));
                dotNet.invokeMethodAsync('OnProgress', seconds, state.rms || 0);
                if (seconds >= maxSeconds) limit(state);
            }, 1000);
            return null;
        } catch (error) {
            if (current === state) current = null;
            await release(state);
            return error.name === 'NotAllowedError' || error.name === 'SecurityError' ? 'permission_denied' :
                error.name === 'NotFoundError' || error.name === 'DevicesNotFoundError' ? 'no_microphone' : 'dictation_unavailable';
        }
    }

    function limit(state) {
        if (state.limitSent || state.stopping) return;
        state.limitSent = true;
        state.dotNet.invokeMethodAsync('OnLimitReached');
    }

    async function stop(id) {
        const state = current;
        if (!state || state.id !== id || state.stopping) return null;
        state.stopping = true;
        clearInterval(state.timer);
        state.stream?.getTracks().forEach(track => track.stop());
        if (state.node) {
            await new Promise(resolve => {
                const timer = setTimeout(resolve, 250);
                state.flushed = () => { clearTimeout(timer); resolve(); };
                state.node.port.postMessage('flush');
            });
        }
        if (current !== state) return null;
        current = null;
        await release(state);
        const blob = state.samples ? wav(state.chunks, state.samples) : null;
        state.chunks.length = 0;
        return blob;
    }

    function cancel(id) {
        const state = current;
        if (!state || (id && state.id !== id)) return;
        current = null;
        state.chunks.length = 0;
        state.flushed?.();
        return release(state);
    }

    function insertText(id, text) {
        const field = document.getElementById(id);
        if (!field || field.matches(':disabled') || field.readOnly) return { inserted: 0, truncated: false, words: 0 };
        field.focus();
        const start = field.selectionStart, end = field.selectionEnd;
        const before = field.value.slice(0, start);
        let payload = (before.length && !/\s$/.test(before) ? ' ' : '') + text;
        const room = field.maxLength >= 0 ? field.maxLength - (field.value.length - (end - start)) : Infinity;
        const truncated = payload.length > room;
        payload = payload.slice(0, Math.max(0, room));
        if (payload) {
            let emitted = false;
            const onInput = () => { emitted = true; };
            field.addEventListener('input', onInput);
            let inserted;
            try { inserted = document.execCommand('insertText', false, payload); }
            finally { field.removeEventListener('input', onInput); }
            if (!inserted) return { inserted: 0, truncated: false, words: 0 };
            if (!emitted) field.dispatchEvent(new Event('input', { bubbles: true }));
            field.dispatchEvent(new Event('change', { bubbles: true }));
        }
        return { inserted: payload.length, truncated, words: payload.trim().split(/\s+/).filter(Boolean).length };
    }

    window.addEventListener('pagehide', () => cancel());
    window.maiDictation = { supported, start, stop, cancel, insertText };
})();
