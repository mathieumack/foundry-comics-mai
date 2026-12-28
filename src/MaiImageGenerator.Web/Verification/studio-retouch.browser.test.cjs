// Optional static Razor verification with a locally installed Chromium/Edge.
// No application server, credentials, extension or external page is used.
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs/promises");
const path = require("node:path");
const os = require("node:os");
const { spawn } = require("node:child_process");
const { pathToFileURL } = require("node:url");
const { setTimeout: delay } = require("node:timers/promises");

const directory = process.env.STUDIO_PREVIEW_DIRECTORY;
const browserPath = process.env.STUDIO_BROWSER_PATH;

async function connect(url) {
    const socket = new WebSocket(url);
    await new Promise((resolve, reject) => {
        socket.addEventListener("open", resolve, { once: true });
        socket.addEventListener("error", reject, { once: true });
    });
    let sequence = 0;
    const pending = new Map();
    socket.addEventListener("message", ({ data }) => {
        const message = JSON.parse(data);
        const entry = pending.get(message.id);
        if (!entry) return;
        pending.delete(message.id);
        if (message.error) entry.reject(new Error(JSON.stringify(message.error)));
        else entry.resolve(message.result);
    });
    return {
        send(method, params = {}) {
            return new Promise((resolve, reject) => {
                const id = ++sequence;
                pending.set(id, { resolve, reject });
                socket.send(JSON.stringify({ id, method, params }));
            });
        },
        close() { socket.close(); }
    };
}

test("local Razor preview: journal keyboard/focus, accessible names, light/dark and 390px layout", {
    skip: !directory || !browserPath ? "Set STUDIO_PREVIEW_DIRECTORY and STUDIO_BROWSER_PATH for local browser verification." : false,
    timeout: 60000
}, async t => {
    const profile = await fs.mkdtemp(path.join(os.tmpdir(), "studio-retouch-browser-"));
    const browser = spawn(browserPath, [
        "--headless=new", "--remote-debugging-port=0", `--user-data-dir=${profile}`,
        "--no-first-run", "--no-default-browser-check", "--disable-background-networking",
        "--disable-component-update", "--disable-sync", "--disable-extensions",
        "--host-resolver-rules=MAP * 0.0.0.0, EXCLUDE localhost", "about:blank"
    ], { stdio: "ignore" });
    let cdp;
    try {
        let port;
        for (let attempt = 0; attempt < 100; attempt++) {
            try { port = (await fs.readFile(path.join(profile, "DevToolsActivePort"), "utf8")).split("\n")[0]; break; }
            catch { await delay(100); }
        }
        assert.ok(port, "Local browser must expose its debugging port");
        const pages = await (await fetch(`http://localhost:${port}/json/list`)).json();
        cdp = await connect(pages.find(page => page.type === "page").webSocketDebuggerUrl);
        await cdp.send("Page.enable");
        await cdp.send("Network.enable");
        await cdp.send("Network.setBlockedURLs", { urls: ["http://*", "https://*"] });
        const evaluate = async expression => {
            const result = await cdp.send("Runtime.evaluate", { expression, returnByValue: true, awaitPromise: true });
            assert.equal(result.exceptionDetails, undefined, JSON.stringify(result.exceptionDetails));
            return result.result.value;
        };
        const source = await fs.readFile(path.join(__dirname, "../wwwroot/js/assistant-stream.js"));
        const moduleUrl = `data:text/javascript;base64,${source.toString("base64")}`;
        const colors = [];
        for (const [theme, width] of [["light", 1280], ["dark", 1280], ["light", 390], ["dark", 390]]) {
            await cdp.send("Emulation.setDeviceMetricsOverride", { width, height: 900, deviceScaleFactor: 1, mobile: false });
            await cdp.send("Page.navigate", { url: pathToFileURL(path.resolve(directory, `studio-${theme}.html`)).href });
            let loaded = false;
            for (let attempt = 0; attempt < 100; attempt++) {
                loaded = await evaluate(`document.readyState === "complete" && !!document.querySelector(".assistant-change")`);
                if (loaded) break;
                await delay(50);
            }
            assert.ok(loaded, "Synthetic Razor preview must be ready");
            const state = await evaluate(`({
                overflow: document.documentElement.scrollWidth > innerWidth + 1,
                status: document.querySelectorAll('[role="status"]').length,
                logs: document.querySelectorAll('[role="log"]').length,
                background: getComputedStyle(document.querySelector(".assistant-shell")).backgroundColor,
                warning: document.getElementById("assistant-reference-warning").textContent
            })`);
            assert.equal(state.overflow, false, `${theme}/${width}: no horizontal page overflow`);
            assert.equal(state.status, 1);
            assert.equal(state.logs, 1);
            assert.match(state.warning, /Je ne vois pas les photos/);
            if (width === 1280) colors.push(state.background);

            const tree = (await cdp.send("Accessibility.getFullAXTree")).nodes;
            assert.ok(tree.some(node => node.role?.value === "button" && node.name?.value === "Appliquer"));
            assert.ok(tree.some(node => node.role?.value === "button" && node.name?.value === "Modifier le lettrage de la planche"),
                "The retained spatial lettering editor stays reachable from the Studio");
            const authorTools = await evaluate(`(() => {
                const buttons = [...document.querySelectorAll(".assistant-author-tools button[aria-controls]")];
                return {
                    labels: buttons.map(button => button.textContent.trim()),
                    unresolved: buttons.filter(button => !document.getElementById(button.getAttribute("aria-controls"))).length,
                    pressed: buttons.filter(button => button.getAttribute("aria-pressed") !== "false").length
                };
            })()`);
            assert.deepEqual(authorTools.labels, ["Scénario", "Brouillon du storyboard", "Continuité", "Bible visuelle", "Planche libre", "Détails et traces IA"],
                "Every focused author tool stays reachable under the conversation");
            assert.equal(authorTools.unresolved, 0, "Each tool button controls an existing region");
            assert.equal(authorTools.pressed, 0, "No tool is open until the author opens it");
            for (const label of ["Scénario", "Planche libre", "Détails et traces IA"])
                assert.ok(tree.some(node => node.role?.value === "button" && node.name?.value === label), `${label} has an accessible name`);
            const regenerate = tree.find(node => node.role?.value === "button" && node.name?.value === "Appliquer et régénérer");
            // Since the generation phase the Studio wires this action: it only prepares a separate paid confirmation.
            assert.ok(regenerate, "Apply and regenerate is a distinct action");
            assert.ok(!regenerate.properties.some(property => property.name === "disabled" && property.value.value === true));
            assert.match(regenerate.description?.value ?? "", /aucune génération automatique/);
            assert.ok(tree.some(node => node.name?.value.includes("Votre message")));
            await evaluate(`document.getElementById("studio-history").focus()`);
            await cdp.send("Input.dispatchKeyEvent", { type: "keyDown", key: "Tab", code: "Tab", windowsVirtualKeyCode: 9 });
            await cdp.send("Input.dispatchKeyEvent", { type: "keyUp", key: "Tab", code: "Tab", windowsVirtualKeyCode: 9 });
            const keyboard = await evaluate(`({
                text: document.activeElement.textContent.trim(),
                outline: getComputedStyle(document.activeElement).outlineStyle
            })`);
            assert.equal(keyboard.text, "Appliquer");
            assert.notEqual(keyboard.outline, "none");

            const focused = await evaluate(`(async () => {
                const card = document.querySelector("article.assistant-change");
                const heading = card.querySelector("h3");
                card.querySelector("button").remove();
                card.closest("details").open = false;
                const stream = await import(${JSON.stringify(moduleUrl)});
                stream.focusChange(heading.id.slice("studio-change-".length));
                return document.activeElement === heading && card.closest("details").open && heading.tabIndex === -1;
            })()`);
            assert.equal(focused, true, "Focus survives removal of the Apply button");
            t.diagnostic(`${theme}/${width}: accessible actions, keyboard outline, stable focus and no overflow`);
        }
        assert.notEqual(colors[0], colors[1], "Light and dark use different theme backgrounds");
    } finally {
        if (cdp) {
            // Browser.close can drop the socket before answering; never let that hide the real result.
            await Promise.race([cdp.send("Browser.close").catch(() => {}), delay(2000)]);
            cdp.close();
        }
        for (let attempt = 0; attempt < 30 && browser.exitCode === null; attempt++) await delay(100);
        if (browser.exitCode === null) browser.kill();
        await fs.rm(profile, { recursive: true, force: true, maxRetries: 10, retryDelay: 100 }).catch(() => {});
    }
});
