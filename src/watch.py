# Sent over ssh by deskface and run from memory; nothing is installed on this machine.
# Prints Claude Code's live sessions as a JSON line when they change, and every 10 s regardless.
import glob, json, os, time

HOME = os.path.expanduser("~/.claude")

def outcome(session_id):
    """How the last turn ended: ok, failed or interrupted. The transcript itself stays here."""
    for path in glob.glob(HOME + "/projects/*/" + glob.escape(session_id) + ".jsonl"):
        with open(path, "rb") as f:
            f.seek(max(0, os.path.getsize(path) - 262144))
            lines = f.read().split(b"\n")
        for line in reversed(lines):
            try:
                entry = json.loads(line)
            except ValueError:
                continue
            if entry.get("isSidechain") or entry.get("type") not in ("user", "assistant"):
                continue
            if entry.get("isApiErrorMessage"):
                return "failed"
            if entry["type"] == "user" and b"[Request interrupted by user" in line:
                return "interrupted"
            return "ok"
    return "none"

def alive(pid):
    try:
        os.kill(pid, 0)
    except ProcessLookupError:
        return False
    except PermissionError:
        pass
    return True

def sessions():
    found = []
    for path in glob.glob(HOME + "/sessions/*.json"):
        try:
            with open(path) as f:
                s = json.load(f)
            if not alive(s["pid"]):
                continue
            since = s.get("statusUpdatedAt") or s.get("updatedAt") or 0
            idle = s.get("status") not in ("busy", "waiting")
            recent = time.time() * 1000 - since < 900000
            found.append({
                "id": s["sessionId"], "cwd": s["cwd"], "status": s.get("status"),
                "waitingFor": s.get("waitingFor"), "since": since,
                "outcome": outcome(s["sessionId"]) if idle and recent else None,
            })
        except (OSError, ValueError, KeyError):
            continue  # half-written or just removed: the next look gets it
    return sorted(found, key=lambda s: s["id"])

last, sent = None, 0
while True:
    now = sessions()
    if now != last or time.time() - sent > 10:
        print(json.dumps({"now": time.time() * 1000, "sessions": now}), flush=True)
        last, sent = now, time.time()
    time.sleep(1)
