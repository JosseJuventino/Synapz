#!/usr/bin/env bash
set -euo pipefail

# systemd espera esta comprobación antes de iniciar Synapz.
if [[ ${1:-} == --ready ]]; then
    exec python3 - <<'PY'
import json, os, time, urllib.error, urllib.request
req = urllib.request.Request("http://127.0.0.1:2333/v4/info",
    headers={"Authorization": os.environ["SYNAPZ_AUDIO_PASSWORD"]})
client = urllib.request.build_opener(urllib.request.ProxyHandler({}))
for _ in range(90):
    if os.environ.get("MAINPID") and not os.path.exists("/proc/" + os.environ["MAINPID"]):
        raise SystemExit("Java terminó antes de iniciar Lavalink. Revisá journalctl -u lavalink.")
    try:
        with client.open(req, timeout=2) as response:
            sources = json.load(response)["sourceManagers"]
        if not {"youtube", "soundcloud"}.issubset(sources):
            raise SystemExit("Fuentes de audio incompletas: " + str(sources))
        print("Lavalink listo con YouTube y SoundCloud.")
        break
    except urllib.error.HTTPError as error:
        raise SystemExit(f"Lavalink devolvió HTTP {error.code} en /v4/info.")
    except OSError:
        time.sleep(1)
else:
    raise SystemExit("Lavalink no respondió en 127.0.0.1:2333.")
PY
fi

[[ $EUID == 0 ]] || { echo 'Ejecutá con sudo bash.'; exit 1; }
for cmd in java python3 systemctl; do command -v "$cmd" >/dev/null; done
[[ -x /opt/synapz/Synapz && -f /etc/synapz/synapz.env ]]
config=${1:-/home/administrator/application.yml}
grep -Fq 'SYNAPZ_AUDIO_PASSWORD' "$config"
grep -Fq 'address: 127.0.0.1' "$config"
unit=/etc/systemd/system/lavalink.service
if systemctl cat lavalink.service >/dev/null 2>&1 && ! grep -qs '^# Synapz audio' "$unit"; then
    echo 'Ya existe otro servicio Lavalink. No hice cambios.'
    exit 1
fi

trap 'echo "Falló el paso de la línea $LINENO. Revisá sudo journalctl -u lavalink -u synapz -n 40 --no-pager" >&2' ERR
dir=/opt/lavalink
install -d -m 755 "$dir" /etc/systemd/system/synapz.service.d
echo 'Verificando Lavalink 4.2.2...'
python3 - <<'PY'
import hashlib, json, pathlib, shutil, urllib.request
url = "https://api.github.com/repos/lavalink-devs/Lavalink/releases/tags/4.2.2"
with urllib.request.urlopen(url, timeout=30) as response:
    asset = next(a for a in json.load(response)["assets"] if a["name"] == "Lavalink.jar")
jar = pathlib.Path("/opt/lavalink/Lavalink-4.2.2.jar")
def valid(path):
    sha = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            sha.update(chunk)
    return "sha256:" + sha.hexdigest() == asset["digest"]
if not jar.exists() or not valid(jar):
    tmp = jar.with_suffix(".part")
    with urllib.request.urlopen(asset["browser_download_url"], timeout=120) as src, tmp.open("wb") as out:
        shutil.copyfileobj(src, out)
    if not valid(tmp):
        raise SystemExit("El SHA-256 del archivo no coincide con GitHub.")
    tmp.chmod(0o644)
    tmp.replace(jar)
PY
install -m 644 "$config" "$dir/application.yml"
install -m 755 "$0" "$dir/comprobar.sh"
audio=/etc/synapz/audio.env
if [[ ! -s $audio ]]; then
    (umask 077
     key=$(python3 -c 'import secrets; print(secrets.token_hex(32))')
     printf 'SYNAPZ_AUDIO_PASSWORD=%s\nLavalink__Password=%s\n' "$key" "$key" > "$audio")
fi
chmod 600 "$audio"
cat > "$unit" <<'UNIT'
# Synapz audio
[Unit]
Description=Lavalink para Synapz
After=network-online.target
Wants=network-online.target

[Service]
DynamicUser=yes
StateDirectory=lavalink
WorkingDirectory=/var/lib/lavalink
EnvironmentFile=/etc/synapz/audio.env
Environment=SPRING_CLOUD_CONFIG_ENABLED=false
ExecStart=/usr/bin/java -Xms64m -Xmx384m -jar /opt/lavalink/Lavalink-4.2.2.jar --spring.config.additional-location=file:/opt/lavalink/application.yml
ExecStartPost=/bin/bash /opt/lavalink/comprobar.sh --ready
TimeoutStartSec=180
Restart=on-failure
RestartSec=15
PrivateTmp=yes
ProtectHome=yes
NoNewPrivileges=yes

[Install]
WantedBy=multi-user.target
UNIT
cat > /etc/systemd/system/synapz.service.d/audio.conf <<'UNIT'
[Unit]
Wants=lavalink.service
After=lavalink.service

[Service]
EnvironmentFile=/etc/synapz/audio.env
StateDirectory=synapz
Environment=XDG_DATA_HOME=/var/lib/synapz
UNIT
systemctl daemon-reload
systemctl enable lavalink.service
echo 'Iniciando Lavalink y comprobando las fuentes de audio...'
systemctl restart lavalink.service
systemctl restart synapz.service
sleep 12
systemctl is-active --quiet lavalink.service
systemctl is-active --quiet synapz.service
systemctl show -p Id -p ActiveState -p NRestarts lavalink.service synapz.service
journalctl -u synapz.service --since '20 seconds ago' --no-pager | grep -E 'Comandos registrados|Hosting failed|Unhandled exception' || true
