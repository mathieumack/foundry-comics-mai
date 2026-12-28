const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const source = fs.readFileSync(path.join(__dirname, "../wwwroot/js/assistant-stream.js"));
const modulePromise = import(`data:text/javascript;base64,${source.toString("base64")}`);

test("delivers complete ordered events across chunk boundaries without retry", async () => {
    const stream = await modulePromise;
    const originalFetch = global.fetch;
    const events = [], calls = [];
    global.fetch = async (url, options) => {
        calls.push({ url, options });
        return new Response(new ReadableStream({
            start(controller) {
                for (const chunk of ["id: one:1\nevent: turn.", "started\ndata: {\"a\":1}\n\nid: one:2\nevent: turn.completed\ndata: {}\n\n"])
                    controller.enqueue(new TextEncoder().encode(chunk));
                controller.close();
            }
        }), { headers: { "content-type": "text/event-stream; charset=utf-8" } });
    };
    try {
        const request = { clientTurnId: "one", message: "Synthetic" };
        const result = await stream.start("first", "https://example.invalid/turns", "test-token", request, {
            invokeMethodAsync: async (...args) => events.push(args)
        });
        assert.equal(result.status, 200);
        assert.deepEqual(events.map(item => item.slice(1, 3)), [["one:1", "turn.started"], ["one:2", "turn.completed"]]);
        assert.equal(calls.length, 1);
        assert.deepEqual(JSON.parse(calls[0].options.body), request);
    } finally { global.fetch = originalFetch; }
});

test("retouch/review events remain notifications and upload sends only its opaque ID", async () => {
    const stream = await modulePromise;
    const originalFetch = global.fetch;
    const events = [], bodies = [];
    global.fetch = async (_, options) => {
        bodies.push(JSON.parse(options.body));
        return new Response(new ReadableStream({
            start(controller) {
                for (const chunk of [
                    'id: turn:1\nevent: change.reserved\ndata: {"changeId":"change"}\n\nid: turn:2\nevent: change.',
                    'result\ndata: {"changeId":"change"}\n\nid: turn:3\nevent: review.result\ndata: {"review":null,"requiresAuthorAction":true}\n\n'
                ]) controller.enqueue(new TextEncoder().encode(chunk));
                controller.close();
            }
        }), { headers: { "content-type": "text/event-stream" } });
    };
    try {
        const request = { clientTurnId: "turn", message: "Associe cette référence", selections: ["character"], uploadId: "owner-upload-id" };
        await stream.start("retouch", "https://example.invalid/turns", "test-token", request, {
            invokeMethodAsync: async (_, id, type, data) => events.push({ id, type, data: JSON.parse(data) })
        });
        assert.deepEqual(bodies, [request]);
        assert.deepEqual(events.map(event => event.type), ["change.reserved", "change.result", "review.result"]);
        assert.deepEqual(events[1].data, { changeId: "change" });
        assert.equal(events[2].data.requiresAuthorAction, true);
    } finally { global.fetch = originalFetch; }
});

test("focus after retouch or generation commands opens history and targets a stable heading", async () => {
    const stream = await modulePromise;
    const originalDocument = global.document;
    const history = { open: false };
    let focused = false, lookup;
    global.document = {
        getElementById(id) {
            lookup = id;
            return { closest: selector => { assert.equal(selector, "details"); return history; }, focus: () => { focused = true; } };
        }
    };
    try {
        const id = "11111111111111111111111111111111";
        for (const [focus, prefix] of [[stream.focusChange, "studio-change"], [stream.focusGeneration, "studio-generation"]]) {
            history.open = focused = false;
            focus(id);
            assert.equal(lookup, `${prefix}-${id}`);
            assert.equal(history.open, true);
            assert.equal(focused, true);
            lookup = null;
            focus('invalid"selector');
            assert.equal(lookup, null);
        }
        global.document.getElementById = () => null;
        assert.doesNotThrow(() => stream.focusChange(id));
        assert.doesNotThrow(() => stream.focusGeneration(id));
    } finally { global.document = originalDocument; }
});

test("stop aborts pending request, blocks overlapping sends and suppresses callbacks", async () => {
    const stream = await modulePromise;
    const originalFetch = global.fetch;
    let calls = 0, callbacks = 0;
    global.fetch = (_, options) => {
        calls++;
        return new Promise((resolve, reject) => {
            options.signal.addEventListener("abort", () => reject(new DOMException("Aborted", "AbortError")));
        });
    };
    try {
        const callback = { invokeMethodAsync: async () => { callbacks++; } };
        const pending = stream.start("second", "https://example.invalid/turns", "test-token", {}, callback);
        await assert.rejects(stream.start("second", "https://example.invalid/turns", "test-token", {}, callback), /stream_active/);
        stream.stop("second");
        assert.equal((await pending).cancelled, true);
        assert.equal(callbacks, 0);
        assert.equal(calls, 1);
    } finally { global.fetch = originalFetch; }
});

test("surfaces non-success status without retrying", async () => {
    const stream = await modulePromise;
    const originalFetch = global.fetch;
    let calls = 0;
    global.fetch = async () => { calls++; return new Response(null, { status: 429 }); };
    try {
        assert.equal((await stream.start("third", "https://example.invalid/turns", "test-token", {}, {})).status, 429);
        assert.equal(calls, 1);
    } finally { global.fetch = originalFetch; }
});

test("a caller-controlled retry sends the identical turn after an interrupted stream", async () => {
    const stream = await modulePromise;
    const originalFetch = global.fetch;
    const bodies = [];
    global.fetch = async (_, options) => {
        bodies.push(options.body);
        return new Response(bodies.length === 1 ? "id: one:1\nevent: turn.started\ndata: {" :
            "id: one:2\nevent: turn.completed\ndata: {}\n\n",
            { headers: { "content-type": "text/event-stream" } });
    };
    try {
        const request = { clientTurnId: "one", message: "Synthetic", selections: ["panel"] };
        const callback = { invokeMethodAsync: async () => {} };
        await assert.rejects(stream.start("retry", "https://example.invalid/turns", "test-token", request, callback), /incomplete_event/);
        assert.equal((await stream.start("retry", "https://example.invalid/turns", "test-token", request, callback)).status, 200);
        assert.equal(bodies.length, 2);
        assert.equal(bodies[0], bodies[1]);
    } finally { global.fetch = originalFetch; }
});

test("stopping while a callback is pending suppresses later events", async () => {
    const stream = await modulePromise;
    const originalFetch = global.fetch;
    let release, started;
    const firstCallback = new Promise(resolve => { started = resolve; });
    const callbacks = [];
    global.fetch = async () => new Response(
        "id: one:1\nevent: turn.started\ndata: {}\n\nid: one:2\nevent: turn.completed\ndata: {}\n\n",
        { headers: { "content-type": "text/event-stream" } });
    try {
        const pending = stream.start("late", "https://example.invalid/turns", "test-token", {}, {
            invokeMethodAsync: async (...args) => {
                callbacks.push(args);
                started();
                await new Promise(resolve => { release = resolve; });
            }
        });

        test("malformed events abort the request and do not become a successful or retried turn", async () => {
            const stream = await modulePromise;
            const originalFetch = global.fetch;
            let signal, calls = 0;
            global.fetch = async (_, options) => {
                calls++;
                signal = options.signal;
                return new Response("id: one:1\nevent: message.delta\ndata: invalid-json\n\n",
                    { headers: { "content-type": "text/event-stream" } });
            };
            try {
                await assert.rejects(stream.start("malformed", "https://example.invalid/turns", "test-token", {},
                    { invokeMethodAsync: async () => assert.fail("Invalid JSON must not reach the component") }));
                assert.equal(signal.aborted, true);
                assert.equal(calls, 1);
            } finally { global.fetch = originalFetch; }
        });
        await firstCallback;
        stream.stop("late");
        release();
        assert.equal((await pending).cancelled, true);
        assert.equal(callbacks.length, 1);
    } finally { global.fetch = originalFetch; }
});
