import os, subprocess, sys, time

exe = sys.argv[1]
media = sys.argv[2]
seconds = float(sys.argv[3])
log = sys.argv[4]
env = os.environ.copy()
for pair in sys.argv[5:]:
    k, v = pair.split("=", 1)
    env[k] = v
with open(log, "wb") as f:
    p = subprocess.Popen([exe, media], stdout=f, stderr=subprocess.STDOUT, env=env)
    try:
        p.wait(timeout=seconds)
    except subprocess.TimeoutExpired:
        p.kill()
        p.wait(timeout=5)
print("exit", p.returncode)
