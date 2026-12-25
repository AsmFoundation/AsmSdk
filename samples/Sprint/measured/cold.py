# cold.py - how long a stranger waits for a function that is not running yet, measured with the emulator that
# AWS publishes for its custom runtimes (aws-lambda-rie). Nothing leaves the machine.
#
#   python3 cold.py <emulator> <rounds> <out.json> name=folder ...        (Linux; measure.sh calls it)
#
# One cold start: a fresh emulator, then one request. The emulator starts the function's program when the
# request comes, waits until it asks for its first event, hands it over, and passes the answer back.
# The variants take turns, and every round starts with another one. Times: CLOCK_MONOTONIC_RAW.
import glob
import json
import os
import re
import socket
import subprocess
import sys
import time

RIE, rounds, out = sys.argv[1], int(sys.argv[2]), sys.argv[3]
variants = [a.split("=", 1) for a in sys.argv[4:]]
DOOR, INSIDE = 9182, 9183                               # the emulator's own port, and the one the function asks
EVENT = json.dumps({"version": "2.0", "rawPath": "/", "headers": {"accept": "image/svg+xml", "host": "example.org"},
                    "requestContext": {"http": {"method": "GET", "path": "/"}}, "isBase64Encoded": False,
                    "rawQueryString": "Tea=12&Coffee=30.5&%3CWater%20%26%20ice%3E=7.25&caf%C3%A9=0"}).encode()
env = {"PATH": "/usr/bin:/bin", "HOME": os.environ["HOME"], "DOTNET_ROOT": os.environ.get("DOTNET_ROOT", ""), "LANG": "C.UTF-8"}


def now():
    """Milliseconds of a clock that nobody corrects: WSL slows the usual ones down and speeds them up."""
    return time.clock_gettime(time.CLOCK_MONOTONIC_RAW) * 1000


def ask(s):
    """One request on this connection; returns the answer's body."""
    s.sendall(b"POST /2015-03-31/functions/function/invocations HTTP/1.1\r\nHost: x\r\nContent-Length: %d\r\n\r\n" % len(EVENT) + EVENT)
    data = b""
    while b"\r\n\r\n" not in data:
        data += s.recv(1 << 16)
    head, body = data.split(b"\r\n\r\n", 1)
    length = re.search(rb"(?i)content-length: (\d+)", head)
    if length:
        while len(body) < int(length[1]):
            body += s.recv(1 << 16)
    else:
        while not body.endswith(b"0\r\n\r\n"):
            body += s.recv(1 << 16)
        whole, rest = b"", body
        while rest:
            size, rest = rest.split(b"\r\n", 1)
            whole, rest = whole + rest[:int(size, 16)], rest[int(size, 16) + 2:]
        body = whole
    return body


def cost(program):
    """Processor time in ms and memory in KB (PSS) of the function's processes so far."""
    cpu = memory = 0
    for exe in glob.glob("/proc/[0-9]*/exe"):
        pid = exe.split("/")[2]
        try:
            command = open(f"/proc/{pid}/cmdline").read()
            if program not in command or RIE in command:
                continue
            cpu += sum(int(open(t).read().split()[0]) for t in glob.glob(f"/proc/{pid}/task/*/schedstat")) / 1e6
            memory += int(next(l for l in open(f"/proc/{pid}/smaps_rollup") if l.startswith("Pss:")).split()[1])
        except (OSError, StopIteration, ProcessLookupError):
            pass
    return cpu, memory


results = {name: {"cold": [], "init": [], "first": [], "warm": [], "cpu": [], "memory": []} for name, _ in variants}
answers = {}
for r in range(rounds):
    for k in range(len(variants)):
        name, folder = variants[(r + k) % len(variants)]
        program = folder + "/bootstrap"
        log = open(out + ".log", "w+b")
        rie = subprocess.Popen([RIE, "--runtime-interface-emulator-address", f"127.0.0.1:{DOOR}", "--runtime-api-address", f"127.0.0.1:{INSIDE}", program, "handler"], stdout=log, stderr=log, env=env, cwd=folder)
        while True:
            try:
                s = socket.create_connection(("127.0.0.1", DOOR), timeout=20)
                break
            except OSError:
                time.sleep(0.002)
        s.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        time.sleep(0.02)
        start = now()
        body = ask(s)
        cold = now() - start
        cpu, memory = cost(program)
        warm = []
        for _ in range(30):
            start = now()
            ask(s)
            warm.append(now() - start)
        rie.kill()
        rie.wait()
        subprocess.run(["pkill", "-9", "-f", program], check=False)
        log.seek(0)
        text = log.read().decode("latin-1")
        log.close()
        into = results[name]
        into["cold"].append(cold)
        into["warm"].append(sorted(warm)[15])
        into["cpu"].append(cpu)
        into["memory"].append(memory)
        into["init"].append(float(re.search(r"INIT REPORT\(durationMs: ([\d.]+)", text)[1]))
        into["first"].append(float(re.search(r"INVOKE RTDONE\([^)]*duration: ([\d.]+)ms", text)[1]))
        try:
            answers.setdefault(json.loads(body)["body"], set()).add(name)
        except (ValueError, KeyError):
            answers.setdefault("not an answer: " + body.decode("latin-1")[:200], set()).add(name)

size = {name: sum(os.path.getsize(f) for f in glob.glob(folder + "/*") if os.path.isfile(f)) for name, folder in variants}
print(f"{'':<14}{'cold, ms':>10}{'  middle half':>16}{'init, ms':>10}{'first, ms':>11}{'warm, ms':>10}{'cpu, ms':>9}{'memory, KB':>12}{'size':>12}")
for name, _ in variants:
    x = {k: sorted(v) for k, v in results[name].items()}
    mid = lambda k: x[k][len(x[k]) // 2]
    print(f"{name:<14}{mid('cold'):>10.2f}{x['cold'][rounds // 4]:>9.2f}-{x['cold'][-1 - rounds // 4]:<6.2f}{mid('init'):>10.2f}{mid('first'):>11.2f}{mid('warm'):>10.3f}{mid('cpu'):>9.2f}{mid('memory'):>12,}{size[name]:>12,}")
print(f"{len(answers)} different answers:", [sorted(v) for v in answers.values()])
for text in answers:
    if text.startswith("not"):
        print(text)
json.dump({"rounds": rounds, "size": size, "results": results}, open(out, "w"))
