"""Use the installed Azure CLI's authenticated Container Apps console, not a new transport/account."""
import base64
import codecs
import gzip
import hashlib
import json
import logging
import pathlib
import re
import subprocess
import sys
import time
import types
import uuid

from azure.cli.core import get_default_cli
from azure.cli.command_modules.containerapp._ssh_utils import (
    WebSocketConnection, SSH_INPUT_PREFIX, SSH_TERM_RESIZE_PREFIX, SSH_PROXY_FORWARD, SSH_PROXY_ERROR,
    SSH_CLUSTER_STDOUT, SSH_CLUSTER_STDERR,
)
import websocket
from knack.util import CLIError

logging.disable(logging.INFO)
root, binary, output = map(pathlib.Path, sys.argv[1:4])
if root.resolve() != pathlib.Path(__file__).resolve().parent \
        or binary.resolve() != (root / "Spike" / "bin" / "Release" / "net10.0" / "Spike.dll").resolve():
    raise ValueError("Only this isolated synthetic evaluation payload is authorized.")
schedule = json.load(sys.stdin)
corpus = json.loads((root / "cases.json").read_text(encoding="utf-8"))
ids = {case["id"] for case in corpus["cases"]}
if not isinstance(schedule, list) or not 1 <= len(schedule) <= 96:
    raise ValueError("Expected 1..96 explicitly reserved turns.")
for turn in schedule:
    if turn["Id"] not in ids or turn["Transport"] not in ("plain", "stream", "stream-direct") \
            or turn["Context"] not in ("small", "12k") or turn["Choice"] not in ("auto", "required", "none", "parallel") \
            or turn.get("Profile", "v1") not in ("v1", "revision-2"):
        raise ValueError("Invalid synthetic schedule.")
if output.exists() or output.with_suffix(".state.json").exists() or output.resolve().is_relative_to(root.resolve().parents[2]):
    raise ValueError("Use a new external result ledger; never overwrite or silently replay.")


def azure(*arguments):
    result = subprocess.run([sys.executable, "-IBm", "azure.cli", *arguments, "--only-show-errors"],
                            capture_output=True, text=True, check=False)
    if result.returncode:
        raise RuntimeError("Azure read failed; no credentials or response body recorded.")
    return json.loads(result.stdout)


accounts = [account for account in azure("cognitiveservices", "account", "list", "-o", "json")
            if account["kind"] == "AIServices" and "foundry" in account["name"]
            and account["properties"]["publicNetworkAccess"] == "Disabled"
            and account["properties"]["disableLocalAuth"] is True]
if len(accounts) != 1:
    raise RuntimeError("Private keyless account selection is ambiguous.")
apps = [app for app in azure("containerapp", "list", "--resource-group", accounts[0]["resourceGroup"], "-o", "json")
        if re.search(r"(?:^|-)api(?:-|$)", app["name"])]
if len(apps) != 1:
    raise RuntimeError("Existing API selection is ambiguous.")
app = apps[0]
revision = app["properties"]["latestReadyRevisionName"]
container = app["properties"]["template"]["containers"][0]["name"]
replicas = [replica for replica in azure("containerapp", "replica", "list", "-g", app["resourceGroup"],
                                       "-n", app["name"], "--revision", revision, "-o", "json")
            if any(item["name"] == container and item["ready"] and item["runningState"] == "Running"
                   for item in replica["properties"]["containers"])]
if not replicas:
    raise RuntimeError("No running ready API replica; no model invocation.")
replica = sorted(replicas, key=lambda item: item["name"])[0]["name"]
command_context = types.SimpleNamespace(cli_ctx=get_default_cli())
connection = None
decoder = None
scratch = "/tmp/assistant-spike-" + uuid.uuid4().hex
state_path = output.with_suffix(".state.json")
state = {"phase": "connecting", "scratch": scratch, "completed": 0, "requests": 0, "inFlightReservation": 0}
pid = None
failed = False


def save_state():
    state_path.write_text(json.dumps(state), encoding="utf-8")


def connect():
    global connection, decoder
    connection = WebSocketConnection(
        command_context, app["resourceGroup"], app["name"], revision, replica, container, "sh -i")
    decoder = codecs.getincrementaldecoder("utf-8")()
    # The WebSocket handshake precedes terminal attachment; sending stdin before the prompt loses it.
    state["phase"] = "console-readiness"
    save_state()
    connection._socket.settimeout(30)
    connection.send(SSH_TERM_RESIZE_PREFIX + b'{"Width": 120, "Height": 30}')
    while True:
        frame = connection.recv()
        if not frame or frame[0] == SSH_PROXY_ERROR:
            raise ConnectionError("console_attachment_failed")
        if frame[0] == SSH_PROXY_FORWARD and len(frame) >= 2 and frame[1] == SSH_CLUSTER_STDOUT:
            decoder.decode(frame[2:])
            break
    execute("stty -echo", timeout=30)


def execute(command, timeout=150):
    global pid
    marker = "SPIKE_DONE_" + uuid.uuid4().hex
    wrapped = f"( {command} ); code=$?; printf '\\n{marker}:%s\\n' \"$code\"\n"
    connection.send(SSH_INPUT_PREFIX + wrapped.encode("utf-8"))
    deadline = time.monotonic() + timeout
    buffer = ""
    while time.monotonic() < deadline:
        connection._socket.settimeout(max(1, deadline - time.monotonic()))
        frame = connection.recv()
        if not frame:
            raise ConnectionError("console_closed")
        if isinstance(frame, str):
            frame = frame.encode("utf-8")
        if frame[0] == SSH_PROXY_ERROR:
            raise ConnectionError("console_proxy_error")
        if frame[0] != SSH_PROXY_FORWARD:
            continue
        if len(frame) < 2 or frame[1] not in (SSH_CLUSTER_STDOUT, SSH_CLUSTER_STDERR):
            raise ConnectionError("unexpected_console_frame")
        buffer += decoder.decode(frame[2:])
        process = re.search(r"SPIKE_PID:(\d+)", buffer)
        if process:
            pid = int(process.group(1))
            state["pid"] = pid
            save_state()
        finished = re.search(re.escape(marker) + r":(\d+)", buffer)
        if finished:
            if int(finished.group(1)):
                raise RuntimeError("remote_command_failed_exit_" + finished.group(1))
            return buffer
    raise TimeoutError("console_deadline")


def rows(text):
    return [json.loads(match.group(1)) for match in re.finditer(r"SPIKE_RESULT (\{[^\r\n]+\})", text)]


save_state()
try:
    connect()
    state["phase"] = "uploading"
    save_state()
    execute(f"mkdir -m 700 {scratch}")
    state["scratchCreated"] = True
    save_state()
    files = {name: (root / name).read_bytes() for name in
             ("cases.json", "fixtures.json", "tools.json", "instructions.txt", "instructions-revision-2.txt")}
    files["Spike.dll"] = binary.read_bytes()
    for name, content in files.items():
        encoded = base64.b64encode(gzip.compress(content)).decode("ascii")
        for offset in range(0, len(encoded), 1200):
            execute(f"printf '%s' '{encoded[offset:offset+1200]}' >> {scratch}/part-{name}.b64", timeout=30)
        execute(f"base64 -d {scratch}/part-{name}.b64 | gzip -d > {scratch}/{name} && rm {scratch}/part-{name}.b64", timeout=30)
        if hashlib.sha256(content).hexdigest() not in execute(f"sha256sum {scratch}/{name}"):
            raise RuntimeError("synthetic_payload_hash_mismatch")
    execute(f'for assembly in /app/*.dll; do ln -s "$assembly" "{scratch}/$(basename "$assembly")" || exit 1; done')
    runner = f"dotnet exec --runtimeconfig /app/MaiImageGenerator.Api.runtimeconfig.json --depsfile /app/MaiImageGenerator.Api.deps.json {scratch}/Spike.dll"
    probe = rows(execute(f"{runner} fake {scratch} hair-001 plain small auto"))
    if len(probe) != 1 or probe[0]["outcome"] != "completed":
        raise RuntimeError("remote_offline_probe_failed")
    print("Private console runtime probe passed; starting reserved synthetic model turns.", flush=True)
    with output.open("x", encoding="utf-8") as ledger:
        for index, turn in enumerate(schedule):
            if state["requests"] + 4 > 398:
                raise RuntimeError("aggregate_request_reservation_exceeded")
            if index and index % 8 == 0:
                connection.disconnect()
                connect()
            state.update(phase="model", caseId=turn["Id"], inFlightReservation=4)
            save_state()
            text = execute(f'{runner} live {scratch} {turn["Id"]} {turn["Transport"]} {turn["Context"]} {turn["Choice"]} {turn.get("Profile", "v1")} & process=$!; printf "%s" "$process" > {scratch}/active.pid; printf "SPIKE_PID:%s\\n" "$process"; wait "$process"; result=$?; rm {scratch}/active.pid; exit "$result"')
            result = rows(text)
            if len(result) != 1 or result[0]["mode"] != "live":
                raise RuntimeError("incomplete_model_result_do_not_retry")
            ledger.write(json.dumps(result[0], ensure_ascii=False) + "\n")
            ledger.flush()
            state["requests"] += result[0]["requests"]
            state["completed"] += 1
            state["inFlightReservation"] = 0
            state.pop("pid", None)
            pid = None
            save_state()
            print(f"SPIKE_PROGRESS {index+1}/{len(schedule)} {turn['Id']}: {result[0]['outcome']}; requests={state['requests']}", flush=True)
    state["phase"] = "completed"
except (websocket.WebSocketException, OSError, RuntimeError, CLIError) as error:
    failed = True
    state["phase"] = "blocked"
    state["error"] = type(error).__name__
    state["errorCode"] = getattr(error, "winerror", None) or getattr(error, "errno", None)
    if getattr(error, "response", None) is not None:
        state["errorCode"] = error.response.status_code
    if isinstance(error, RuntimeError):
        state["error"] = str(error)
    print(f"SPIKE_BLOCKED {state['error']}; code={state['errorCode']}; completed={state['completed']}; requests={state['requests']}; uncertainReservation={state['inFlightReservation']}", flush=True)
finally:
    try:
        if state.get("scratchCreated"):
            if connection is None or not connection._socket.connected:
                if connection:
                    connection.disconnect()
                connect()
            if state["inFlightReservation"] and pid is None:
                active = re.search(r"SPIKE_ACTIVE_PID:(\d+)", execute(f'if [ -f {scratch}/active.pid ]; then printf "SPIKE_ACTIVE_PID:"; cat {scratch}/active.pid; fi'))
                if active:
                    pid = int(active.group(1))
            if pid:
                execute(f'if [ -r /proc/{pid}/cmdline ] && tr "\\000" " " < /proc/{pid}/cmdline | grep -F -q "{scratch}/Spike.dll"; then kill -TERM {pid}; fi')
            execute(f"rm -f {scratch}/* && rmdir {scratch}", timeout=30)
        state["scratchCleaned"] = True
    except (websocket.WebSocketException, OSError, RuntimeError, CLIError):
        failed = True
        state["scratchCleaned"] = False
        print("SPIKE_CLEANUP_BLOCKED; use the external state file's exact scratch path.", flush=True)
    finally:
        if connection:
            connection.disconnect()
        save_state()
if failed:
    sys.exit(1)
print(f"Measured {state['completed']} turns; real model requests: {state['requests']}.", flush=True)
