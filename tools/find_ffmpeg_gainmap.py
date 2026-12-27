import os

needle = b"Invalid ISO 21496-1"
root = r"C:\PLAN\3FCompare"
for dirpath, dirnames, filenames in os.walk(root):
    for name in filenames:
        if name.lower().startswith("avformat") and name.lower().endswith(".dll"):
            path = os.path.join(dirpath, name)
            try:
                data = open(path, "rb").read()
            except OSError:
                continue
            if needle in data:
                print("HIT", path, len(data))
