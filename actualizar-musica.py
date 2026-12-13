"""Actualización dirigida a la instalación Linux existente de Synapz."""
import hashlib
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import time

APP = Path("/opt/synapz/Synapz")
CONFIG = Path("/opt/lavalink/application.yml")


def enable_music(text):
    block = re.search(r"(?m)^    clients:[ \t]*(?:\n[ \t]+- [A-Z_]+[ \t]*)+", text)
    if not block:
        raise ValueError("No reconozco la lista de clientes, no modifiqué el VPS.")
    clients = block.group()
    if "TV" not in clients or "WEB" not in clients:
        raise ValueError("Revisá los clientes TV y WEB de YouTube.")
    if re.search(r"(?m)^\s*- MUSIC\s*$", clients):
        return text
    indent = clients.splitlines()[1].split("-")[0]
    return text[:block.end()] + "\n" + indent + "- MUSIC" + text[block.end():]


def ctl(*args):
    subprocess.run(["systemctl", *args], check=True)


def replace(src, dst):
    with tempfile.NamedTemporaryFile(dir=dst.parent, delete=False) as tmp:
        with src.open("rb") as f:
            shutil.copyfileobj(f, tmp)
    try:
        stat = dst.stat()
        os.chown(tmp.name, stat.st_uid, stat.st_gid)
        os.chmod(tmp.name, stat.st_mode & 0o777)
        os.replace(tmp.name, dst)
    finally:
        Path(tmp.name).unlink(missing_ok=True)


def main():
    if os.geteuid() or os.uname().machine != "x86_64":
        sys.exit("Ejecutá con sudo en Linux x86_64.")
    binary = Path(__file__).with_name("Synapz-musica")
    with binary.open("rb") as f:
        if hashlib.file_digest(f, "sha256").hexdigest() != sys.argv[1].lower():
            sys.exit("El ejecutable no coincide con el archivo local.")
    for name in ("synapz-cipher", "lavalink", "synapz"):
        ctl("is-active", "--quiet", name)
    original = CONFIG.read_text()
    updated = enable_music(original)
    backup = Path(tempfile.mkdtemp(prefix="synapz-", dir="/var/backups"))
    shutil.copy2(APP, backup / APP.name)
    shutil.copy2(CONFIG, backup / CONFIG.name)
    print("Respaldo:", backup, flush=True)
    try:
        ctl("stop", "synapz")
        if updated != original:
            new = backup / "updated.yml"
            new.write_text(updated)
            replace(new, CONFIG)
            ctl("restart", "lavalink")
        replace(binary, APP)
        ctl("start", "synapz")
        for _ in range(30):
            time.sleep(2)
            ctl("is-active", "--quiet", "synapz")
            instance = subprocess.check_output(["systemctl", "show", "synapz", "-p", "InvocationID", "--value"], text=True).strip()
            logs = subprocess.check_output(["journalctl", "_SYSTEMD_INVOCATION_ID=" + instance, "--no-pager"], text=True)
            if "Comandos registrados en " in logs:
                print("Synapz actualizado y conectado a Discord.")
                return
        raise RuntimeError("No se confirmó el registro de comandos.")
    except BaseException:
        print("Restaurando la versión anterior...", flush=True)
        replace(backup / APP.name, APP)
        if updated != original:
            replace(backup / CONFIG.name, CONFIG)
            ctl("restart", "lavalink")
        ctl("restart", "synapz")
        raise


if __name__ == "__main__":
    main()
