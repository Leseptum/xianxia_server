#!/usr/bin/env python3
"""Weltsicherung: lokale SpacetimeDB-Welt als ZIP auf den Netzwerkshare sichern und wiederherstellen.

Aufruf ueber scripts/weltsicherung.sh (legt die venv mit smbprotocol an):

    weltsicherung.sh passwort                  NT-Hash des Share-Passworts in ./netzwerksharepasswort schreiben
    weltsicherung.sh sichern [--lokal DIR]     ZIP bauen, auf den Share schieben, dort aufraeumen (BEHALTEN neueste)
    weltsicherung.sh liste                     Sicherungen auf dem Share auflisten
    weltsicherung.sh pruefen [NAME]            Sicherung herunterladen und auf einem Wegwerf-Server (Port 3011) starten
    weltsicherung.sh wiederherstellen [NAME] [--ziel DIR] [--ersetzen]

NAME ist ein Dateiname auf dem Share oder ein lokaler ZIP-Pfad; ohne NAME die neueste Sicherung.

Inhalt einer Sicherung ("schlank"): metadata.toml, config.toml, control-db/, program-bytes/ und von der
aktuellen Replica (zuletzt geschriebener Commitlog) nur der neueste fertige Snapshot plus die
Commitlog-Segmente ab diesem Snapshot. Beim Start spielt SpacetimeDB den Snapshot ein und danach das Log
(getestet 2026-12-06 mit CLI 2.7.0, auch mit abgeschnittenem Log-Ende wie bei einer Kopie im laufenden
Betrieb). Nicht enthalten: aeltere Log-Historie, alte Replicas geloeschter Datenbanken, module_logs/,
cache/, logs/, .ofs-Offsetindizes (werden neu aufgebaut) und ~/.config/spacetime (Identitaet/JWT-Schluessel).

Die Anmeldung am Share laeuft per NTLM mit dem NT-Hash aus ./netzwerksharepasswort (smbpasswd-Format,
von pyspnego ueber NTLM_USER_FILE gelesen). Der Hash ersetzt das Passwort beim Anmelden: chmod 600, gitignored.
"""

from __future__ import annotations

import argparse
import datetime as dt
import fcntl
import getpass
import json
import os
import re
import shutil
import signal
import socket
import subprocess
import sys
import tempfile
import time
import zipfile
from pathlib import Path

# --- Einstellungen ----------------------------------------------------------------------------------

SHARE_SERVER = os.environ.get("WELTSICHERUNG_SERVER", "192.168.178.118")
SHARE_NAME = os.environ.get("WELTSICHERUNG_SHARE", "share")
SHARE_BENUTZER = os.environ.get("WELTSICHERUNG_BENUTZER", "leseptum")
SHARE_ORDNER = os.environ.get("WELTSICHERUNG_ORDNER", "xianxia-backups")
BEHALTEN = int(os.environ.get("WELTSICHERUNG_BEHALTEN", "7"))

REPO = Path(__file__).resolve().parent.parent
PASSWORT_DATEI = Path(os.environ.get("WELTSICHERUNG_PASSWORT_DATEI", REPO / "netzwerksharepasswort"))
DATEN = Path(os.environ.get("SPACETIME_DATA_DIR", Path.home() / ".local/share/spacetime/data"))
ARBEIT = Path.home() / ".cache/xianxia_weltsicherung"

NAME_PRAEFIX = "xianxia-welt_"
NAME_MUSTER = re.compile(r"^xianxia-welt_(\d{4}-\d{2}-\d{2}_\d{6})\.zip$")
TEIL_MUSTER = re.compile(r"^xianxia-welt_\d{4}-\d{2}-\d{2}_\d{6}\.zip\.part$")
MANIFEST = "weltsicherung.json"
# Ein Snapshot, der juenger ist, wird bei laufendem Server evtl. noch geschrieben -> den davor nehmen.
SNAPSHOT_MINDESTALTER_S = 120
PRUEF_ADRESSE = "127.0.0.1:3011"


def log(text: str) -> None:
    print(f"[{dt.datetime.now():%H:%M:%S}] {text}", flush=True)


def fehler(text: str) -> "NoReturn":  # type: ignore[name-defined]
    print(f"Fehler: {text}", file=sys.stderr)
    sys.exit(1)


def mb(n: int) -> str:
    return f"{n / 1e6:,.0f} MB".replace(",", ".")


# --- Share ------------------------------------------------------------------------------------------

def share_pfad(*teile: str) -> str:
    return "\\".join([f"\\\\{SHARE_SERVER}\\{SHARE_NAME}", *teile])


def share_verbinden():
    if not PASSWORT_DATEI.is_file():
        fehler(f"{PASSWORT_DATEI} fehlt - zuerst 'weltsicherung.sh passwort' ausfuehren.")
    zeile = PASSWORT_DATEI.read_text().strip()
    if len(zeile.split(":")) != 6:
        fehler(f"{PASSWORT_DATEI} ist nicht im NT-Hash-Format (z.B. noch der alte yescrypt-Hash) - "
               "'weltsicherung.sh passwort' ausfuehren.")
    if PASSWORT_DATEI.stat().st_mode & 0o077:
        os.chmod(PASSWORT_DATEI, 0o600)
    os.environ["NTLM_USER_FILE"] = str(PASSWORT_DATEI)
    import smbclient  # aus der venv

    try:
        smbclient.register_session(SHARE_SERVER, username=SHARE_BENUTZER, auth_protocol="ntlm",
                                   connection_timeout=20)
    except Exception as e:  # noqa: BLE001 - Meldung fuer den Benutzer
        fehler(f"Anmeldung an \\\\{SHARE_SERVER}\\{SHARE_NAME} als {SHARE_BENUTZER} fehlgeschlagen: {e}")
    ordner = share_pfad(SHARE_ORDNER)
    if not smbclient.path.isdir(ordner):
        smbclient.makedirs(ordner, exist_ok=True)
    return smbclient


def share_sicherungen(smb) -> list[tuple[str, int]]:
    """(Name, Groesse) aller eigenen Sicherungen, aelteste zuerst (Datum steckt sortierbar im Namen)."""
    eintraege = []
    for e in smb.scandir(share_pfad(SHARE_ORDNER)):
        if e.is_file() and NAME_MUSTER.match(e.name):
            eintraege.append((e.name, e.stat().st_size))
    return sorted(eintraege)


def aufraeumen(smb, aktuell: str) -> None:
    sicherungen = share_sicherungen(smb)
    zu_alt = sicherungen[:-BEHALTEN] if len(sicherungen) > BEHALTEN else []
    for name, _ in zu_alt:
        log(f"Aufraeumen: loesche {name}")
        smb.remove(share_pfad(SHARE_ORDNER, name))
    # Reste abgebrochener Uploads (nur unser eigenes Muster).
    for e in smb.scandir(share_pfad(SHARE_ORDNER)):
        if e.is_file() and TEIL_MUSTER.match(e.name) and e.name != aktuell + ".part":
            log(f"Aufraeumen: loesche abgebrochenen Upload {e.name}")
            smb.remove(share_pfad(SHARE_ORDNER, e.name))
    log(f"Auf dem Share: {min(len(sicherungen), BEHALTEN)} Sicherung(en), behalten werden die {BEHALTEN} neuesten.")


# --- Sicherung bauen --------------------------------------------------------------------------------

def server_laeuft() -> list[int]:
    """PIDs laufender 'spacetime ... start'-Prozesse (CLI oder standalone)."""
    pids = []
    for p in Path("/proc").iterdir():
        if not p.name.isdigit() or int(p.name) == os.getpid():
            continue
        try:
            argv = (p / "cmdline").read_bytes().split(b"\0")
        except OSError:
            continue
        if argv and b"spacetime" in os.path.basename(argv[0]) and b"start" in argv[1:]:
            pids.append(int(p.name))
    return pids


def offset(name: str) -> int:
    return int(name.split(".", 1)[0])


def aktuelle_replica() -> Path:
    """Replica mit dem zuletzt geschriebenen Commitlog = die laufende Datenbank."""
    beste, beste_zeit = None, -1.0
    for r in (DATEN / "replicas").iterdir():
        logs = list((r / "clog").glob("*.stdb.log"))
        if logs:
            t = max(f.stat().st_mtime for f in logs)
            if t > beste_zeit:
                beste, beste_zeit = r, t
    if beste is None:
        fehler(f"keine Replica mit Commitlog unter {DATEN / 'replicas'}")
    return beste


def dateien_waehlen(laeuft: bool) -> tuple[list[tuple[Path, str]], dict]:
    for pflicht in ("metadata.toml", "control-db", "program-bytes"):
        if not (DATEN / pflicht).exists():
            fehler(f"{DATEN / pflicht} fehlt - ist {DATEN} das SpacetimeDB-Datenverzeichnis?")
    auswahl: list[tuple[Path, str]] = []

    def dazu(pfad: Path) -> None:
        if pfad.is_dir():
            for f in sorted(pfad.rglob("*")):
                if f.is_file():
                    auswahl.append((f, f.relative_to(DATEN).as_posix()))
        elif pfad.is_file():
            auswahl.append((pfad, pfad.relative_to(DATEN).as_posix()))

    for name in ("metadata.toml", "config.toml", "control-db", "program-bytes"):
        dazu(DATEN / name)

    replica = aktuelle_replica()
    jetzt = time.time()
    snapshots = sorted((d for d in (replica / "snapshots").glob("*.snapshot_dir")
                        if any(d.glob("*.snapshot_bsatn"))), key=lambda d: offset(d.name))
    if laeuft:
        alt_genug = [d for d in snapshots if jetzt - d.stat().st_mtime >= SNAPSHOT_MINDESTALTER_S]
        snapshots = alt_genug or snapshots
    segmente = sorted((replica / "clog").glob("*.stdb.log"), key=lambda f: offset(f.name))
    if snapshots:
        snap = snapshots[-1]
        snap_offset = offset(snap.name)
        dazu(snap)
        # Segmente ab dem, das snap_offset+1 enthaelt (Segmentname = erster Offset darin).
        start = 0
        for i, seg in enumerate(segmente):
            if offset(seg.name) <= snap_offset + 1:
                start = i
        segmente = segmente[start:]
    else:
        snap_offset = None
    for seg in segmente:
        dazu(seg)

    info = {
        "erstellt": dt.datetime.now().astimezone().isoformat(timespec="seconds"),
        "rechner": socket.gethostname(),
        "datenverzeichnis": str(DATEN),
        "replica": replica.name,
        "snapshot_offset": snap_offset,
        "segmente": [s.name for s in segmente],
        "server_lief": laeuft,
        "spacetime_version": next((z.split('"')[1] for z in (DATEN / "metadata.toml").read_text().splitlines()
                                   if z.startswith("version")), None),
    }
    return auswahl, info


def zip_bauen(ziel: Path) -> dict:
    laeuft = bool(server_laeuft())
    auswahl, info = dateien_waehlen(laeuft)
    gesamt = 0
    log(f"Replica {info['replica']}, Snapshot {info['snapshot_offset']}, {len(info['segmente'])} Log-Segment(e), "
        f"Server {'laeuft (Kopie im laufenden Betrieb)' if laeuft else 'gestoppt'}")
    teil = ziel.with_name(ziel.name + ".part")
    with zipfile.ZipFile(teil, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
        for pfad, arcname in auswahl:
            # Genau die Groesse beim Start lesen: ein wachsendes Log-Segment endet dann an einer
            # Commit-Grenze oder mittendrin - beides spielt SpacetimeDB beim Start sauber ein.
            groesse = pfad.stat().st_size
            zi = zipfile.ZipInfo.from_file(pfad, arcname)
            zi.compress_type = zipfile.ZIP_DEFLATED
            with open(pfad, "rb") as quelle, zf.open(zi, "w", force_zip64=groesse > 2**31) as senke:
                rest = groesse
                while rest > 0:
                    block = quelle.read(min(rest, 4 << 20))
                    if not block:
                        break
                    senke.write(block)
                    rest -= len(block)
            gesamt += groesse
        zf.writestr(MANIFEST, json.dumps(info, indent=2, ensure_ascii=False))
    teil.rename(ziel)
    log(f"ZIP fertig: {ziel.name}, {mb(gesamt)} -> {mb(ziel.stat().st_size)}")
    return info


def befehl_sichern(args) -> None:
    ARBEIT.mkdir(parents=True, exist_ok=True)
    sperre = open(ARBEIT / "sperre", "w")
    try:
        fcntl.flock(sperre, fcntl.LOCK_EX | fcntl.LOCK_NB)
    except BlockingIOError:
        fehler("eine andere Weltsicherung laeuft gerade")

    name = f"{NAME_PRAEFIX}{dt.datetime.now():%Y-%m-%d_%H%M%S}.zip"
    lokal_dir = Path(args.lokal).expanduser() if args.lokal else ARBEIT
    lokal_dir.mkdir(parents=True, exist_ok=True)
    smb = None if args.lokal else share_verbinden()  # Anmeldung vor der langen ZIP-Phase pruefen
    zip_pfad = lokal_dir / name
    try:
        zip_bauen(zip_pfad)
        if args.lokal:
            log(f"Nur lokal gesichert: {zip_pfad}")
            return
        ziel = share_pfad(SHARE_ORDNER, name)
        log(f"Lade hoch nach {ziel} ...")
        with open(zip_pfad, "rb") as quelle, smb.open_file(ziel + ".part", mode="wb") as senke:
            shutil.copyfileobj(quelle, senke, 4 << 20)
        if smb.stat(ziel + ".part").st_size != zip_pfad.stat().st_size:
            fehler("Groesse auf dem Share stimmt nicht - Upload unvollstaendig, nichts aufgeraeumt")
        smb.rename(ziel + ".part", ziel)
        log("Upload fertig.")
        aufraeumen(smb, name)
    finally:
        if not args.lokal:
            zip_pfad.unlink(missing_ok=True)
            zip_pfad.with_name(name + ".part").unlink(missing_ok=True)


# --- Liste / Herunterladen --------------------------------------------------------------------------

def befehl_liste(_args) -> None:
    smb = share_verbinden()
    sicherungen = share_sicherungen(smb)
    if not sicherungen:
        print(f"Keine Sicherungen in {share_pfad(SHARE_ORDNER)}")
    for name, groesse in sicherungen:
        print(f"{name}  {mb(groesse):>10}")


def sicherung_holen(name: str | None) -> tuple[Path, bool]:
    """Lokaler ZIP-Pfad und ob er eine heruntergeladene Temp-Datei ist."""
    if name and Path(name).expanduser().is_file():
        return Path(name).expanduser(), False
    smb = share_verbinden()
    sicherungen = [n for n, _ in share_sicherungen(smb)]
    if not sicherungen:
        fehler(f"keine Sicherungen in {share_pfad(SHARE_ORDNER)}")
    if name is None:
        name = sicherungen[-1]
    elif name not in sicherungen:
        fehler(f"{name} nicht auf dem Share. Vorhanden: {', '.join(sicherungen)}")
    ARBEIT.mkdir(parents=True, exist_ok=True)
    lokal = ARBEIT / name
    log(f"Lade {name} herunter ...")
    with smb.open_file(share_pfad(SHARE_ORDNER, name), mode="rb") as quelle, open(lokal, "wb") as senke:
        shutil.copyfileobj(quelle, senke, 4 << 20)
    return lokal, True


def entpacken(zip_pfad: Path, ziel: Path) -> dict:
    with zipfile.ZipFile(zip_pfad) as zf:
        kaputt = zf.testzip()
        if kaputt:
            fehler(f"ZIP beschaedigt (CRC-Fehler in {kaputt})")
        try:
            info = json.loads(zf.read(MANIFEST))
        except KeyError:
            fehler(f"{zip_pfad.name} ist keine Weltsicherung ({MANIFEST} fehlt)")
        for n in zf.namelist():
            if n.startswith("/") or ".." in Path(n).parts:
                fehler(f"unsicherer Pfad im ZIP: {n}")
        zf.extractall(ziel)
    (ziel / MANIFEST).unlink(missing_ok=True)
    return info


# --- Pruefen ----------------------------------------------------------------------------------------

def befehl_pruefen(args) -> None:
    zip_pfad, temp = sicherung_holen(args.name)
    tmp = Path(tempfile.mkdtemp(prefix="weltpruefung_", dir=ARBEIT))
    proc = None
    try:
        info = entpacken(zip_pfad, tmp / "data")
        log(f"Sicherung vom {info['erstellt']} (Replica {info['replica']}, Snapshot {info['snapshot_offset']})")
        log(f"Starte Wegwerf-Server auf {PRUEF_ADRESSE} ...")
        with open(tmp / "server.log", "w") as server_log:
            proc = subprocess.Popen(["spacetime", "start", "--data-dir", str(tmp / "data"),
                                     "--listen-addr", PRUEF_ADRESSE, "--non-interactive"],
                                    stdout=server_log, stderr=subprocess.STDOUT, start_new_session=True)
        ergebnis = None
        for _ in range(300):
            if proc.poll() is not None:
                break
            r = subprocess.run(["spacetime", "sql", "-s", f"http://{PRUEF_ADRESSE}", "xianxia",
                                "SELECT tick, faktor FROM sim_uhr"], capture_output=True, text=True)
            if r.returncode == 0 and re.search(r"^\s*\d+\s*\|", r.stdout, re.M):
                ergebnis = r.stdout
                break
            time.sleep(1)
        server_text = (tmp / "server.log").read_text(errors="replace")
        geladen = re.findall(r"Loaded 100% \((\d+)/\d+\)", server_text)
        if ergebnis is None:
            print(server_text[-3000:], file=sys.stderr)
            fehler("Wegwerf-Server hat die Datenbank nicht geladen (Server-Log oben)")
        tick = re.search(r"^\s*(\d+)\s*\|", ergebnis, re.M).group(1)
        log(f"OK: Datenbank geladen bis Transaktion {geladen[-1] if geladen else '?'}, Spieluhr-Tick {tick}.")
    finally:
        if proc and proc.poll() is None:
            os.killpg(proc.pid, signal.SIGTERM)  # nur die selbst gestartete Prozessgruppe
            try:
                proc.wait(10)
            except subprocess.TimeoutExpired:
                os.killpg(proc.pid, signal.SIGKILL)
        shutil.rmtree(tmp, ignore_errors=True)
        if temp:
            zip_pfad.unlink(missing_ok=True)


# --- Wiederherstellen -------------------------------------------------------------------------------

def befehl_wiederherstellen(args) -> None:
    stempel = f"{dt.datetime.now():%Y-%m-%d_%H%M%S}"
    if args.ersetzen and server_laeuft():
        fehler(f"SpacetimeDB laeuft noch (PID {', '.join(map(str, server_laeuft()))}) - erst stoppen.")
    ziel = Path(args.ziel).expanduser() if args.ziel else DATEN.parent / f"wiederhergestellt_{stempel}"
    if ziel.exists() and any(ziel.iterdir()):
        fehler(f"{ziel} existiert und ist nicht leer")
    zip_pfad, temp = sicherung_holen(args.name)
    try:
        info = entpacken(zip_pfad, ziel)
    finally:
        if temp:
            zip_pfad.unlink(missing_ok=True)
    log(f"Entpackt nach {ziel} (Sicherung vom {info['erstellt']}, Replica {info['replica']}).")

    if not args.ersetzen:
        print(f"""
Testweise starten (neben dem normalen Server, eigener Port):
  spacetime start --data-dir {ziel} --listen-addr 127.0.0.1:3010
  spacetime sql -s http://127.0.0.1:3010 xianxia "SELECT * FROM sim_uhr"

Als Live-Welt uebernehmen: Server stoppen, dann
  scripts/weltsicherung.sh wiederherstellen {zip_pfad.name if temp else zip_pfad} --ersetzen
oder von Hand:
  mv {DATEN} {DATEN}.vor-wiederherstellung_{stempel}
  mv {ziel} {DATEN}""")
        return

    if server_laeuft():  # koennte waehrend des Downloads gestartet worden sein
        fehler(f"SpacetimeDB laeuft inzwischen - nichts ersetzt, Wiederherstellung liegt in {ziel}")
    alt = DATEN.with_name(f"{DATEN.name}.vor-wiederherstellung_{stempel}")
    DATEN.rename(alt)
    shutil.move(str(ziel), str(DATEN))  # --ziel kann auf einem anderen Dateisystem liegen
    log(f"Live-Daten ersetzt. Die bisherigen liegen unveraendert in {alt} (nichts geloescht).")
    print("Server wieder starten wie gewohnt (spacetime start).")


# --- Passwort ---------------------------------------------------------------------------------------

def befehl_passwort(_args) -> None:
    if PASSWORT_DATEI.exists():
        antwort = input(f"{PASSWORT_DATEI} existiert bereits. Ueberschreiben? [j/N] ")
        if antwort.strip().lower() not in ("j", "ja", "y", "yes"):
            print("Abgebrochen.")
            return
    pw = getpass.getpass(f"Passwort fuer \\\\{SHARE_SERVER}\\{SHARE_NAME} (Benutzer {SHARE_BENUTZER}): ")
    if pw != getpass.getpass("Nochmal: "):
        fehler("Passwoerter stimmen nicht ueberein")
    from spnego._ntlm_raw.crypto import ntowfv1  # MD4(UTF-16LE), OpenSSL 3 hat kein md4 mehr

    nt = ntowfv1(pw).hex().upper()
    zeile = f"{SHARE_BENUTZER}:{os.getuid()}:{'0' * 32}:{nt}:[U]:LCT-{int(time.time()):X}\n"
    tmp = PASSWORT_DATEI.with_name(PASSWORT_DATEI.name + ".neu")
    fd = os.open(tmp, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
    with os.fdopen(fd, "w") as f:
        f.write(zeile)
    tmp.replace(PASSWORT_DATEI)
    print(f"NT-Hash in {PASSWORT_DATEI} gespeichert (chmod 600). Test: scripts/weltsicherung.sh liste")


def main() -> None:
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = p.add_subparsers(dest="befehl", required=True)
    sub.add_parser("passwort", help="NT-Hash des Share-Passworts speichern").set_defaults(f=befehl_passwort)
    s = sub.add_parser("sichern", help="Sicherung bauen, hochladen, aufraeumen")
    s.add_argument("--lokal", metavar="DIR", help="nur als ZIP in DIR ablegen, nichts hochladen")
    s.set_defaults(f=befehl_sichern)
    sub.add_parser("liste", help="Sicherungen auf dem Share").set_defaults(f=befehl_liste)
    s = sub.add_parser("pruefen", help="Sicherung auf Wegwerf-Server testweise laden")
    s.add_argument("name", nargs="?")
    s.set_defaults(f=befehl_pruefen)
    s = sub.add_parser("wiederherstellen", help="Sicherung entpacken (und optional als Live-Daten einsetzen)")
    s.add_argument("name", nargs="?")
    s.add_argument("--ziel", metavar="DIR", help="Zielverzeichnis (Standard: neben dem Datenverzeichnis)")
    s.add_argument("--ersetzen", action="store_true",
                   help="Live-Datenverzeichnis beiseite schieben (nicht loeschen) und ersetzen; Server muss gestoppt sein")
    s.set_defaults(f=befehl_wiederherstellen)
    args = p.parse_args()
    args.f(args)


if __name__ == "__main__":
    main()
