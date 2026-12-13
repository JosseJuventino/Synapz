"""Instalación de yt-cipher para Synapz en Ubuntu 24.04 con systemd."""
import hashlib
import os
import platform
import re
import secrets
import shutil
import socket
import subprocess
import sys
import tarfile
import tempfile
import time
import urllib.request
from pathlib import Path

ROOT = Path("/opt/synapz-cipher")
UNIT = Path("/etc/systemd/system/synapz-cipher.service")
DROP = Path("/etc/systemd/system/lavalink.service.d/synapz-cipher.conf")
ENV = Path("/etc/synapz/cipher.env")
URL = "http://127.0.0.1:8001"
REV = "7f1b4df8720bbc36cc30117bef0abe2cf74b4403"
EJS = "c47fb1b54215afa4f6a3d557ad65bb724022f6ba"


def run(*args, **kw):
    return subprocess.run(args, check=True, **kw)


def ctl(*args):
    run("systemctl", *args)


def fetch(url, target):
    with urllib.request.urlopen(url, timeout=90) as response, target.open("wb") as out:
        shutil.copyfileobj(response, out)


def extract(archive, target):
    with tarfile.open(archive) as tf:
        base = tf.getmembers()[0].name.split("/")[0]
        tf.extractall(archive.parent, filter="data")
    (archive.parent / base).rename(target)


def prepare(stage):
    arch = {"x86_64": "x64", "aarch64": "arm64"}[platform.machine()]
    base = "https://nodejs.org/dist/latest-v24.x/"
    fetch(base + "SHASUMS256.txt", stage / "checksums")
    digest, name = next(line.split() for line in (stage / "checksums").read_text().splitlines()
                        if re.fullmatch(r"[a-f0-9]{64}\s+node-v24\.\d+\.\d+-linux-" + arch + r"\.tar\.xz", line))
    print("Descargando", name, flush=True)
    fetch(base + name, stage / name)
    with (stage / name).open("rb") as f:
        if hashlib.file_digest(f, "sha256").hexdigest() != digest:
            raise RuntimeError("Falló la verificación de Node.js")
    dist = stage / "dist"
    dist.mkdir()
    extract(stage / name, dist / "node")
    app = dist / "app"
    for repo, rev, target in [("kikkia/yt-cipher", REV, app), ("yt-dlp/ejs", EJS, app / "ejs")]:
        print("Descargando", repo, flush=True)
        fetch(f"https://codeload.github.com/{repo}/tar.gz/{rev}", stage / "source.tgz")
        if target.is_dir():
            target.rmdir()
        extract(stage / "source.tgz", target)
    node = dist / "node/bin/node"
    run(node, dist / "node/bin/npm", "install", "--omit=dev", "--ignore-scripts",
        "--no-audit", "--no-fund", "--no-package-lock", cwd=app,
        env={"HOME": str(stage), "PATH": f"{node.parent}:/usr/bin:/bin"})
    run(node, "--check", "server.ts", cwd=app)
    run("chmod", "-R", "a+rX,go-w", dist)
    shutil.move(str(dist), ROOT)


SERVICE = """[Unit]
Description=Synapz yt-cipher
After=network-online.target
Wants=network-online.target

[Service]
DynamicUser=yes
WorkingDirectory=/opt/synapz-cipher/app
CacheDirectory=synapz-cipher
Environment=XDG_CACHE_HOME=/var/cache/synapz-cipher
Environment=HOST=127.0.0.1 PORT=8001 MAX_THREADS=1 OVERRIDE_SCRIPT_VARIANT=IAS
EnvironmentFile=/etc/synapz/cipher.env
ExecStart=/opt/synapz-cipher/node/bin/node server.ts
Restart=on-failure
RestartSec=5
CPUQuota=50%
MemoryMax=256M
Nice=10
NoNewPrivileges=yes
PrivateTmp=yes
ProtectSystem=strict
ProtectHome=yes

[Install]
WantedBy=multi-user.target
"""

CONFIG = """[Unit]
Wants=synapz-cipher.service
After=synapz-cipher.service

[Service]
EnvironmentFile=/etc/synapz/cipher.env
Environment=PLUGINS_YOUTUBE_REMOTECIPHER_URL=http://127.0.0.1:8001
Environment=PLUGINS_YOUTUBE_REMOTECIPHER_USERAGENT=Synapz
"""


def ready():
    client = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    for _ in range(30):
        try:
            with client.open(URL + "/swagger.yaml", timeout=2) as r:
                if b"decrypt_signature" in r.read():
                    return
        except OSError:
            pass
        time.sleep(1)
    raise RuntimeError("yt-cipher no respondió. Revisá sudo journalctl -u synapz-cipher -n 30")


def restart_audio():
    ctl("daemon-reload")
    ctl("restart", "lavalink")
    instance = subprocess.check_output(["systemctl", "show", "lavalink", "-p", "InvocationID", "--value"], text=True).strip()
    logs = subprocess.check_output(["journalctl", "_SYSTEMD_INVOCATION_ID=" + instance, "--no-pager"], text=True)
    if not any("Using remote cipher server" in line and URL in line for line in logs.splitlines()):
        raise RuntimeError("Lavalink no confirmó el uso de yt-cipher")
    ctl("restart", "synapz")
    time.sleep(8)
    for service in ("synapz-cipher", "lavalink", "synapz"):
        ctl("is-active", "--quiet", service)


def main():
    if os.geteuid() or sys.version_info < (3, 12):
        sys.exit("Se necesita sudo y Python 3.12 o posterior.")
    os.umask(0o022)
    for service in ("lavalink", "synapz"):
        ctl("is-active", "--quiet", service)
    if DROP.exists():
        sys.exit("La integración ya existe. No se modificó nada.")
    if UNIT.exists() and UNIT.read_text() != SERVICE:
        sys.exit("Ya existe otro servicio synapz-cipher.")
    if not UNIT.exists():
        with socket.socket() as s:
            s.bind(("127.0.0.1", 8001))
    if not ROOT.exists():
        with tempfile.TemporaryDirectory() as tmp:
            prepare(Path(tmp))
    if not ENV.exists():
        key = secrets.token_hex(32)
        with os.fdopen(os.open(ENV, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600), "w") as f:
            f.write(f"API_TOKEN={key}\nPLUGINS_YOUTUBE_REMOTECIPHER_PASSWORD={key}\n")
    UNIT.write_text(SERVICE)
    ctl("daemon-reload")
    ctl("enable", "--now", "synapz-cipher")
    ready()
    print("yt-cipher responde. Reiniciando el audio y Synapz...", flush=True)
    DROP.parent.mkdir(exist_ok=True)
    DROP.write_text(CONFIG)
    try:
        restart_audio()
    except BaseException:
        print("Restaurando la configuración anterior de Lavalink...", flush=True)
        DROP.unlink()
        ctl("daemon-reload")
        ctl("restart", "lavalink")
        ctl("restart", "synapz")
        raise
    print("Lavalink confirmó yt-cipher. Probá /play en Discord.")


if __name__ == "__main__":
    main()
