const active = new Map();

export async function start(id, url, accessToken, request, callback) {
    if (active.has(id)) throw new Error("stream_active");
    const state = { controller: new AbortController(), callback };
    active.set(id, state);
    try {
        const response = await fetch(url, {
            method: "POST",
            headers: { "Authorization": `Bearer ${accessToken}`, "Content-Type": "application/json", "Accept": "text/event-stream" },
            body: JSON.stringify(request),
            signal: state.controller.signal
        });
        if (!response.ok) {
            let code;
            if (response.headers.get("content-type")?.includes("json")) {
                const value = await response.json();
                if (typeof value.code === "string" && /^[a-z_]{1,64}$/.test(value.code)) code = value.code;
            }
            return { status: response.status, code };
        }
        if (!response.body || !response.headers.get("content-type")?.toLowerCase().startsWith("text/event-stream"))
            throw new Error("invalid_stream");

        const reader = response.body.getReader();
        const decoder = new TextDecoder();
        let buffer = "";
        try {
            while (true) {
                const { value, done } = await reader.read();
                if (active.get(id) !== state) return { cancelled: true };
                buffer += decoder.decode(value, { stream: !done });
                if (buffer.length > 262144) throw new Error("event_too_large");
                let boundary;
                while ((boundary = buffer.indexOf("\n\n")) >= 0) {
                    const block = buffer.slice(0, boundary);
                    buffer = buffer.slice(boundary + 2);
                    let type = "", data = "", eventId = "";
                    for (const line of block.split("\n")) {
                        if (line.startsWith("event:")) type = line.slice(6).trim();
                        else if (line.startsWith("id:")) eventId = line.slice(3).trim();
                        else if (line.startsWith("data:")) data += line.slice(5).trimStart();
                    }
                    if (!type || !eventId || !data) throw new Error("invalid_event");
                    JSON.parse(data);
                    await callback.invokeMethodAsync("OnStudioEvent", eventId, type, data);
                    if (active.get(id) !== state) return { cancelled: true };
                }
                if (done) {
                    if (buffer.trim()) throw new Error("incomplete_event");
                    return { status: response.status };
                }
            }
        } finally {
            reader.releaseLock();
        }
    } catch (error) {
        if (state.controller.signal.aborted) return { cancelled: true };
        state.controller.abort();
        throw error;
    } finally {
        if (active.get(id) === state) active.delete(id);
    }
}

export function stop(id) {
    const state = active.get(id);
    if (!state) return;
    active.delete(id);
    state.controller.abort();
}

// Focus the stable journal heading, never a button removed by the transition.
export function focusChange(id) {
    if (!/^[a-f0-9]{32}$/i.test(id)) return;
    const heading = document.getElementById(`studio-change-${id}`);
    if (!heading) return;
    const history = heading.closest("details");
    if (history) history.open = true;
    heading.focus();
}

export function focusGeneration(id) {
    if (!/^[a-f0-9]{32}$/i.test(id)) return;
    const heading = document.getElementById(`studio-generation-${id}`);
    if (!heading) return;
    const history = heading.closest("details");
    if (history) history.open = true;
    heading.focus();
}
