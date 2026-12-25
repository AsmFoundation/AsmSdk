# same.py - the versions of the function must give the same picture for the same link.
#
#   python3 same.py <events> name=folder ...        (Linux; measure.sh calls it)
#
# Plays AWS Lambda's side of the conversation itself: starts each program, hands it random events, some in
# one piece and some in chunks of random size, and compares the answers. The first version is the reference.
import json
import random
import socket
import subprocess
import sys
import urllib.parse

count = int(sys.argv[1])
variants = [a.split("=", 1) for a in sys.argv[2:]]
rng = random.Random(2026)
LETTERS = "abc XYZ<>&\"'\\/%+=?#;äöüéß漢字🙂.,-_()09"


def event():
    """A random event as AWS would send it: a link with up to twenty bars, among other fields."""
    bars = []
    for _ in range(rng.randrange(0, 20)):
        name = "".join(rng.choice(LETTERS) for _ in range(rng.randrange(1, 14)))
        value = str(rng.randrange(0, 10 ** rng.randrange(1, 7)))
        if rng.random() < 0.5:
            value += "." + "".join(rng.choice("0123456789") for _ in range(rng.randrange(1, 4)))
        bars.append(urllib.parse.quote_plus(name) if rng.random() < 0.9 else urllib.parse.quote(name, safe=""))
        bars[-1] += "=" + value
        if rng.random() < 0.05:
            bars.append("novalue")
    text = json.dumps({"version": "2.0", "rawPath": "/", "headers": {"x-filler": "y" * rng.choice([0, 0, 10, 3000])}, "rawQueryString": "&".join(bars), "isBase64Encoded": False},
                      separators=(",", ":"), ensure_ascii=rng.random() < 0.5)
    return (text.replace("&", "\\u0026") if rng.random() < 0.3 else text).encode()


events = [event() for _ in range(count)]


def answers(folder):
    """Runs one program through all events and returns the pictures it drew."""
    door = socket.create_server(("127.0.0.1", 0))
    door.settimeout(20)
    env = {"AWS_LAMBDA_RUNTIME_API": "127.0.0.1:%d" % door.getsockname()[1], "PATH": "/usr/bin:/bin", "LANG": "C.UTF-8", "HOME": "/tmp"}
    program = subprocess.Popen([folder + "/bootstrap"], env=env)
    line, _ = door.accept()
    line.settimeout(20)
    line.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
    data, found, pieces = b"", [], random.Random(7)

    def message():
        """Reads one HTTP request of the program; returns its head and its body."""
        nonlocal data
        while b"\r\n\r\n" not in data:
            part = line.recv(1 << 16)
            if not part:
                raise EOFError(folder + " hung up")
            data += part
        head, data = data.split(b"\r\n\r\n", 1)
        length = next((int(l.split(b":")[1]) for l in head.split(b"\r\n") if l.lower().startswith(b"content-length:")), 0)
        while len(data) < length:
            data += line.recv(1 << 16)
        body, data = data[:length], data[length:]
        return head, body

    try:
        for n, e in enumerate(events):
            head, _ = message()
            assert head.startswith(b"GET /2018-06-01/runtime/invocation/next "), head
            ident = b"%08d-0000-4000-8000-%012d" % (n, n)
            top = b"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nLambda-Runtime-Aws-Request-Id: " + ident + b"\r\n"
            if pieces.random() < 0.5:
                line.sendall(top + b"Content-Length: %d\r\n\r\n" % len(e) + e)
            else:
                line.sendall(top + b"Transfer-Encoding: chunked\r\n\r\n")
                at = 0
                while at < len(e):
                    size = pieces.randrange(1, 700)
                    part = e[at:at + size]
                    line.sendall(b"%x\r\n" % len(part) + part + b"\r\n")
                    at += size
                line.sendall(b"0\r\n\r\n")
            head, body = message()
            assert head.startswith(b"POST /2018-06-01/runtime/invocation/" + ident + b"/response "), head
            found.append(json.loads(body)["body"])
            line.sendall(b"HTTP/1.1 202 Accepted\r\nContent-Length: 16\r\n\r\n{\"status\":\"OK\"}\n")
    finally:
        program.kill()
        program.wait()
    return found


reference, wrong = None, 0
for name, folder in variants:
    pictures = answers(folder)
    if reference is None:
        reference = pictures
        print(f"{name}: {len(pictures):,} pictures, {sum(p.count('<rect') for p in pictures):,} bars, the reference")
        continue
    different = [i for i in range(count) if pictures[i] != reference[i]]
    wrong += len(different)
    print(f"{name}: {len(different)} of {count:,} differ")
    for i in different[:2]:
        print("  ", events[i][:300].decode(), "\n  ", reference[i][:400], "\n  ", pictures[i][:400])
sys.exit(wrong > 0)
