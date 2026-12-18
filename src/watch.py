# Sent over ssh by deskface and run from memory; nothing is installed on this machine.
# Prints Claude Code's live sessions as a JSON line when they change, and every 10 s regardless.
import glob, json, os, time
from datetime import datetime

HOME = os.path.expanduser("~/.claude")

def backwards(path):
    """The last lines of a file, newest first. One large record after the last reply can fill the usual tail, so it looks further back before giving up."""
    for tail in (262144, 4194304):
        with open(path, "rb") as f:
            f.seek(max(0, os.path.getsize(path) - tail))
            lines = f.read().split(b"\n")
        yield from reversed(lines)

def outcome(session_id):
    """How the last turn ended (ok, failed, interrupted or none) and when, in ms. The transcript itself stays here."""
    for path in glob.glob(HOME + "/projects/*/" + glob.escape(session_id) + ".jsonl"):
        for line in backwards(path):
            try:
                entry = json.loads(line)
            except ValueError:
                continue
            if entry.get("isSidechain") or entry.get("type") not in ("user", "assistant"):
                continue
            if entry.get("isMeta") or b"<command-name>" in line or b"<local-command-" in line:
                continue  # a slash command, not a turn
            at = datetime.fromisoformat(entry["timestamp"].replace("Z", "+00:00")).timestamp() * 1000
            if entry.get("isApiErrorMessage"):
                return "failed", at
            if entry["type"] == "assistant":
                return "ok", at
            return "interrupted" if b"[Request interrupted by user" in line else "none", at
    return "none", 0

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
            # An open dialog is the user busy in a menu, not a question.
            idle = s.get("status") not in ("busy", "waiting") or s.get("waitingFor") == "dialog open"
            how = None
            if idle and time.time() * 1000 - since < 3 * 3600000:
                how, since = outcome(s["sessionId"])
            found.append({
                "id": s["sessionId"], "cwd": s["cwd"], "name": s.get("name"), "kind": s.get("kind"), "status": s.get("status"),
                "waitingFor": s.get("waitingFor"), "since": since, "outcome": how,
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
