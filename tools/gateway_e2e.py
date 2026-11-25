#!/usr/bin/env python3
"""Test de bout en bout de la passerelle avec un vrai Postfix (POC G1, ADR-011).

Chaîne testée : console (publication signée) -> import du paquet dans la passerelle -> Postfix (smtpd + milter)
-> passerelle -> Postfix (relais) -> faux serveur destinataire.
Scénarios : ajout, versions texte/HTML, signature modifiée, pièces jointes intactes, S/MIME non modifié,
expéditeur non géré, tampon forgé, envoi séparé (collègues et extérieurs dans le même message, réinjection sans milter,
et repli si la réinjection est impossible), passerelle arrêtée (fail-open), passerelle bloquée (fail-open par délai),
mesures de latence et de débit.

Nécessite : root (configuration de Postfix), Postfix installé, SDK .NET, bibliothèque standard Python uniquement.
Usage : tools/gateway-e2e.sh [répertoire de travail]
"""
import argparse
import base64
import email
import email.policy
import json
import os
import random
import smtplib
import socket
import socketserver
import statistics
import subprocess
import sys
import threading
import time
import urllib.request

import dkim  # dkimpy : implémentation DKIM indépendante, utilisée pour vérifier ce que reçoit le destinataire

SINK_PORT = 2626
MILTER_PORT = 8892
SPLIT_PORT = 10026  # écoute de réinjection sans milter (envoi séparé), comme configure-postfix.sh
SPLIT_SERVICE = "127.0.0.1:%d" % SPLIT_PORT
SPLIT_OPTIONS = [
    "smtpd_milters=",
    "non_smtpd_milters=",
    "content_filter=",
    "receive_override_options=no_address_mappings",
    "mynetworks=127.0.0.0/8",
    "smtpd_client_restrictions=permit_mynetworks,reject",
    "smtpd_tls_security_level=none",
]
INTERNAL_MARK = "10 rue de l"           # signature des messages internes (modèle « Boîte partagée »)
EXTERNAL_MARK = "sont confidentiels"    # signature habituelle (modèle « Signature classique »)
SERVER_PORT = 5095
POSTFIX_LOG = "/var/log/sigmgr-e2e-postfix.log"  # Postfix n'accepte que /var ou /dev/stdout (maillog_file_prefixes)
RESULTS = []
DKIM_SELECTOR = "sigmgr-e2e"
DKIM_DNS = {}  # nom -> enregistrement TXT publié (DNS simulé)
TOKEN = None  # jeton de soumission exigé par la passerelle (T-33), ajouté par message()
HEADER_CHECKS = "/etc/postfix/sigmgr_smtp_header_checks"


def dkim_valid(raw):
    def dnsfunc(name, timeout=5):
        key = (name.decode() if isinstance(name, bytes) else name).rstrip(".").lower()
        return DKIM_DNS.get(key, "").encode()
    try:
        return dkim.verify(raw, dnsfunc=dnsfunc)
    except dkim.DKIMException:
        return False


# ---------------------------------------------------------------- faux serveur destinataire (SMTP minimal)

class Sink:
    def __init__(self):
        self.messages = []
        self.envelopes = []  # (message, destinataires d'enveloppe) dans l'ordre de réception
        self.lock = threading.Condition()

    def add(self, raw, recipients=()):
        with self.lock:
            self.messages.append(raw)
            self.envelopes.append((raw, list(recipients)))
            self.lock.notify_all()

    def wait_all(self, marker, count, timeout=30, settle=2.0):
        """Tous les messages qui portent le marqueur (au moins « count »), après un court délai pour voir les doublons."""
        deadline = time.time() + timeout
        with self.lock:
            while len([e for e in self.envelopes if marker.encode() in e[0]]) < count:
                remaining = deadline - time.time()
                if remaining <= 0:
                    break
                self.lock.wait(remaining)
        time.sleep(settle)
        with self.lock:
            return [e for e in self.envelopes if marker.encode() in e[0]]

    def wait_for(self, marker, timeout=30):
        deadline = time.time() + timeout
        with self.lock:
            while True:
                for raw in self.messages:
                    if marker.encode() in raw:
                        return raw
                remaining = deadline - time.time()
                if remaining <= 0:
                    raise TimeoutError("message non reçu : " + marker)
                self.lock.wait(remaining)


SINK = Sink()


class SmtpHandler(socketserver.StreamRequestHandler):
    def reply(self, line):
        self.wfile.write((line + "\r\n").encode())

    def handle(self):
        self.reply("220 sink ESMTP")
        recipients = []
        while True:
            line = self.rfile.readline()
            if not line:
                return
            cmd = line.decode(errors="replace").strip().upper()
            if cmd.startswith("EHLO"):
                self.wfile.write(b"250-sink\r\n250-8BITMIME\r\n250 SIZE 52428800\r\n")
            elif cmd.startswith("MAIL") or cmd.startswith("RSET"):
                recipients = []
                self.reply("250 OK")
            elif cmd.startswith("RCPT"):
                recipients.append(line.decode(errors="replace").split(":", 1)[1].strip().split(" ")[0].strip("<>").lower())
                self.reply("250 OK")
            elif cmd.startswith("HELO") or cmd.startswith("NOOP"):
                self.reply("250 OK")
            elif cmd == "DATA":
                self.reply("354 go")
                data = bytearray()
                while True:
                    chunk = self.rfile.readline()
                    if chunk in (b".\r\n", b".\n") or not chunk:
                        break
                    if chunk.startswith(b".."):
                        chunk = chunk[1:]
                    data += chunk
                SINK.add(bytes(data), recipients)
                recipients = []
                self.reply("250 queued")
            elif cmd == "QUIT":
                self.reply("221 bye")
                return
            else:
                self.reply("502 unsupported")


class ThreadedServer(socketserver.ThreadingMixIn, socketserver.TCPServer):
    allow_reuse_address = True
    daemon_threads = True


# ---------------------------------------------------------------- utilitaires

def run(cmd, **kw):
    return subprocess.run(cmd, check=True, capture_output=True, text=True, **kw)


def wait_port(port, timeout=30):
    deadline = time.time() + timeout
    while time.time() < deadline:
        try:
            with socket.create_connection(("127.0.0.1", port), timeout=1):
                return
        except OSError:
            time.sleep(0.2)
    raise TimeoutError("port %d indisponible" % port)


def configure_postfix(work):
    settings = {
        "myhostname": "passerelle.test",
        "mydestination": "",
        "inet_interfaces": "loopback-only",
        "inet_protocols": "ipv4",
        "mynetworks": "127.0.0.0/8",
        "relayhost": "[127.0.0.1]:%d" % SINK_PORT,
        "smtpd_relay_restrictions": "permit_mynetworks, reject",
        "smtp_tls_security_level": "none",
        "smtpd_milters": "inet:127.0.0.1:%d" % MILTER_PORT,
        "non_smtpd_milters": "",
        # Fail-open explicite (ADR-011) : la valeur par défaut n'est PAS « accept ».
        "milter_default_action": "accept",
        "milter_protocol": "6",
        "milter_connect_timeout": "3s",
        "milter_command_timeout": "3s",
        "milter_content_timeout": "5s",
        # DKIM : aucune réécriture après signature (en-têtes, conversion 8 bits -> quoted-printable).
        "disable_mime_output_conversion": "yes",
        "local_header_rewrite_clients": "",
        "smtp_line_length_limit": "998",  # coupure connue de la passerelle (DKIM)
        "smtpd_forbid_bare_newline": "normalize",
        "maillog_file": POSTFIX_LOG,
        "compatibility_level": "3.6",
        # Le jeton de soumission ne sort jamais, même passerelle arrêtée (filet de sécurité en sortie).
        "smtp_header_checks": "regexp:" + HEADER_CHECKS,
    }
    with open(HEADER_CHECKS, "w", encoding="ascii") as f:
        f.write("/^X-SigMgr-Token:/ IGNORE\n")
    if not os.path.exists("/etc/postfix/main.cf"):
        open("/etc/postfix/main.cf", "w").close()  # installation « sans configuration » : valeurs par défaut
    for key, value in settings.items():
        run(["postconf", "-e", "%s=%s" % (key, value)])
    # Envoi séparé : écoute locale de réinjection, sans milter (lignes documentées dans le guide de la passerelle).
    run(["postconf", "-M", "%s/inet=%s inet n - n - - smtpd" % (SPLIT_SERVICE, SPLIT_SERVICE)])
    for option in SPLIT_OPTIONS:
        run(["postconf", "-P", "%s/inet/%s" % (SPLIT_SERVICE, option)])
    run(["postconf", "-F", "*/*/chroot = n"])
    subprocess.run(["newaliases"], capture_output=True)
    status = subprocess.run(["postfix", "status"], capture_output=True)
    run(["postfix", "reload" if status.returncode == 0 else "start"])
    wait_port(25)
    wait_port(SPLIT_PORT)


def http(method, url, headers=None, body=None):
    data = None if body is None else json.dumps(body).encode()
    headers = dict(headers or {})
    if data is not None:
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(url, method=method, headers=headers, data=data)
    with urllib.request.urlopen(req, timeout=30) as resp:
        return json.loads(resp.read().decode() or "null")


def publish(work, server_dll):
    ws = os.path.join(work, "console")
    proc = subprocess.Popen(["dotnet", server_dll, "--port", str(SERVER_PORT), "--workspace", ws, "--no-browser"],
                            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        wait_port(SERVER_PORT)
        # Signature propre aux messages internes pour Alice (envoi séparé) ; vers l'extérieur, rien ne change.
        http("PUT", "http://127.0.0.1:%d/api/rules/interne-alice" % SERVER_PORT, {"X-SigMgr-Csrf": "1"}, {
            "id": "interne-alice", "name": "Alice entre collègues", "priority": 0, "enabled": True,
            "target": {"kind": "User", "value": "alice.martin@exemple.fr"}, "exclusions": [],
            "action": "ApplyTemplate", "templateId": "boite-partagee", "lock": "Enforced", "messages": "Internal"})
        summary = http("POST", "http://127.0.0.1:%d/api/publish" % SERVER_PORT, {"X-SigMgr-Csrf": "1"})
    finally:
        proc.terminate()
        proc.wait(timeout=30)
    info = json.load(open(os.path.join(ws, "workspace.json"), encoding="utf-8"))
    return ws, info["installationId"], summary["version"]


class Gateway:
    def __init__(self, dll, work, installation, key):
        self.dll, self.work, self.installation, self.key = dll, work, installation, key
        self.store = os.path.join(work, "gateway-store")
        self.log = os.path.join(work, "gateway.log")
        self.proc = None

    def args(self):
        return ["--store", self.store, "--trusted-key", self.key, "--installation", self.installation]

    def token(self):
        out = run(["dotnet", self.dll, "token", "--store", self.store]).stdout
        return next(l.split(":", 1)[1].strip() for l in out.splitlines() if l.strip().startswith("X-SigMgr-Token:"))

    def dkim_keygen(self, domain, selector):
        out = run(["dotnet", self.dll, "dkim-keygen", "--store", self.store, "--domain", domain, "--selector", selector]).stdout
        lines = [l.strip() for l in out.splitlines()]
        name = next(l for l in lines if l.endswith("._domainkey." + domain))
        value = next(l for l in lines if l.startswith('"v=DKIM1')).strip('"')
        DKIM_DNS[name.lower()] = value
        return name

    def import_package(self, package):
        return run(["dotnet", self.dll, "import", "--package", package] + self.args()).stdout.strip()

    def start(self, split_port=SPLIT_PORT):
        offset = os.path.getsize(self.log) if os.path.exists(self.log) else 0
        self.proc = subprocess.Popen(["dotnet", self.dll, "run", "--listen", "127.0.0.1:%d" % MILTER_PORT,
                                      "--submission-token-file", os.path.join(self.store, "submission.token"),
                                      "--split-reinject-port", str(split_port)] + self.args(),
                                     stdout=open(self.log, "a"), stderr=subprocess.STDOUT)
        # Prêt = la passerelle elle-même a annoncé son écoute (et non un autre processus sur le port).
        deadline = time.time() + 30
        while time.time() < deadline:
            with open(self.log, encoding="utf-8") as f:
                f.seek(offset)
                if '"event":"start"' in f.read():
                    return
            if self.proc.poll() is not None:
                raise RuntimeError("la passerelle s'est arrêtée au démarrage")
            time.sleep(0.2)
        raise TimeoutError("la passerelle n'a pas démarré")

    def stop(self):
        if self.proc:
            self.proc.terminate()
            self.proc.wait(timeout=30)
            self.proc = None


class HangingMilter:
    """Accepte la connexion du MTA mais ne répond jamais (passerelle bloquée)."""

    def __init__(self):
        self.sock = socket.socket()
        self.sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        self.sock.bind(("127.0.0.1", MILTER_PORT))
        self.sock.listen(16)
        self.conns = []
        self.running = True
        self.thread = threading.Thread(target=self.loop, daemon=True)
        self.thread.start()

    def loop(self):
        while self.running:
            try:
                conn, _ = self.sock.accept()
                self.conns.append(conn)
            except OSError:
                return

    def close(self):
        self.running = False
        for c in self.conns:
            c.close()
        try:
            self.sock.shutdown(socket.SHUT_RDWR)  # débloque accept() avant fermeture effective
        except OSError:
            pass
        self.sock.close()
        self.thread.join(timeout=5)


def send(raw, sender, recipient="client@externe.example"):
    with smtplib.SMTP("127.0.0.1", 25, timeout=60) as smtp:
        smtp.sendmail(sender, [recipient], raw.encode("utf-8") if isinstance(raw, str) else raw)


def message(case, sender, body_headers, body, extra_headers="", token=True):
    # Le jeton est ajouté comme le ferait la règle de routage de la plateforme du client.
    token_header = "X-SigMgr-Token: %s\r\n" % TOKEN if token and TOKEN else ""
    return ("%sFrom: %s\r\nTo: client@externe.example\r\nSubject: Test %s\r\nMessage-ID: <%s-%d@exemple.fr>\r\n"
            "X-Test-Case: %s\r\nMIME-Version: 1.0\r\n%s%s\r\n%s" % (
                token_header, sender, case, case, random.randint(0, 10**9), case, extra_headers, body_headers, body))


def parts(raw):
    msg = email.message_from_bytes(raw, policy=email.policy.default)
    html = msg.get_body(preferencelist=("html",))
    text = msg.get_body(preferencelist=("plain",))
    return msg, (html.get_content() if html else ""), (text.get_content() if text else "")


def check(name, condition, detail=""):
    RESULTS.append((name, bool(condition), detail))
    print(("  OK    " if condition else "  ÉCHEC ") + name + ((" — " + detail) if detail and not condition else ""))


ALICE = "Alice Martin <alice.martin@exemple.fr>"


def scenarios(gateway, sink_timeout=30):
    print("Scénarios avec passerelle active :")
    send(message("html", ALICE, "Content-Type: text/html; charset=utf-8\r\n", "<html><body><p>Bonjour,</p></body></html>\r\n"), "alice.martin@exemple.fr")
    msg, html, _ = parts(SINK.wait_for("X-Test-Case: html", sink_timeout))
    check("nouveau message HTML signé", "Alice Martin" in html and "sm1-b." in html)
    check("tampon de traitement présent", msg.get("X-SigMgr-Processed", "").startswith("v1;"))
    check("DKIM valide chez le destinataire (message modifié)", dkim_valid(SINK.wait_for("X-Test-Case: html", sink_timeout)))
    check("jeton de soumission retiré", b"X-SigMgr-Token" not in SINK.wait_for("X-Test-Case: html", sink_timeout))

    # Relais refusé sans jeton (autre client de la même plateforme, T-33) : 550, rien n'est délivré.
    try:
        send(message("notoken", "Usurpateur <pdg@exemple.fr>", "Content-Type: text/plain\r\n", "Relais ?\r\n", token=False), "pdg@exemple.fr")
        refused = ""
    except smtplib.SMTPDataError as ex:
        refused = "%d %s" % (ex.smtp_code, ex.smtp_error.decode(errors="replace"))
    check("message sans jeton refusé (550 5.7.1)", refused.startswith("550 5.7.1"), refused or "accepté")
    try:
        SINK.wait_for("X-Test-Case: notoken", 3)
        delivered = True
    except TimeoutError:
        delivered = False
    check("message sans jeton jamais délivré", not delivered)

    alt = ("Content-Type: multipart/alternative; boundary=\"alt\"\r\n", "--alt\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nBonjour\r\n"
           "--alt\r\nContent-Type: text/html; charset=utf-8\r\n\r\n<p>Bonjour</p>\r\n--alt--\r\n")
    send(message("alternative", ALICE, *alt), "alice.martin@exemple.fr")
    _, html, text = parts(SINK.wait_for("X-Test-Case: alternative", sink_timeout))
    check("versions texte et HTML signées", "Alice Martin" in html and "-- \nAlice Martin" in text.replace("\r\n", "\n"))

    first = SINK.wait_for("X-Test-Case: html", sink_timeout)
    signed_html = parts(first)[1]
    start = signed_html.index("<a name=\"sm1-b.")
    end = signed_html.index("<a name=\"sm1-e\"></a>") + len("<a name=\"sm1-e\"></a>")
    tampered = signed_html[start:end].replace("Alice Martin", "Alice Pirate")
    send(message("tampered", ALICE, "Content-Type: text/html; charset=utf-8\r\n", "<p>Bonjour</p>" + tampered + "\r\n"), "alice.martin@exemple.fr")
    _, html, _ = parts(SINK.wait_for("X-Test-Case: tampered", sink_timeout))
    check("signature modifiée restaurée", "Alice Pirate" not in html and html.count("sm1-b.") == 1 and "Alice Martin" in html)

    pdf = os.urandom(50_000)
    b64 = base64.encodebytes(pdf).decode().replace("\n", "\r\n")
    mixed = ("Content-Type: multipart/mixed; boundary=\"mix\"\r\n",
             "--mix\r\nContent-Type: text/html; charset=utf-8\r\n\r\n<p>Ci-joint</p>\r\n"
             "--mix\r\nContent-Type: application/pdf\r\nContent-Disposition: attachment; filename=\"a.pdf\"\r\n"
             "Content-Transfer-Encoding: base64\r\n\r\n" + b64 + "--mix--\r\n")
    send(message("attachment", ALICE, *mixed), "alice.martin@exemple.fr")
    msg, html, _ = parts(SINK.wait_for("X-Test-Case: attachment", sink_timeout))
    attachment = next(p for p in msg.iter_attachments())
    check("pièce jointe identique octet pour octet", attachment.get_content() == pdf and "Alice Martin" in html)
    check("DKIM valide (message avec pièce jointe)", dkim_valid(SINK.wait_for("X-Test-Case: attachment", sink_timeout)))

    smime_body = ("--s\r\nContent-Type: text/plain\r\n\r\nContenu signé\r\n--s\r\nContent-Type: application/pkcs7-signature; name=smime.p7s\r\n"
                  "Content-Transfer-Encoding: base64\r\n\r\nMIAGCSqGSIb3DQEHAqCAMIACAQExDzANBglghkgBZQMEAgEFADCABgkqhkiG9w0BBwEAAA==\r\n--s--\r\n")
    send(message("smime", ALICE, "Content-Type: multipart/signed; protocol=\"application/pkcs7-signature\"; micalg=sha-256; boundary=\"s\"\r\n", smime_body), "alice.martin@exemple.fr")
    raw = SINK.wait_for("X-Test-Case: smime", sink_timeout)
    check("S/MIME transmis sans modification du corps", raw.split(b"\r\n\r\n", 1)[1].replace(b"\r\n", b"\n") == smime_body.encode().replace(b"\r\n", b"\n"))
    check("DKIM valide (S/MIME non modifié)", dkim_valid(raw))

    send(message("unknown", "Inconnu <inconnu@ailleurs.example>", "Content-Type: text/plain\r\n", "Bonjour\r\n"), "inconnu@ailleurs.example")
    _, _, text = parts(SINK.wait_for("X-Test-Case: unknown", sink_timeout))
    check("expéditeur non géré inchangé", text.strip() == "Bonjour")
    check("domaine sans clé DKIM : pas de signature DKIM", b"DKIM-Signature" not in SINK.wait_for("X-Test-Case: unknown", sink_timeout))

    # Signature DKIM amont (celle que poserait la plateforme), rendue invalide par l'ajout de la signature :
    # la nôtre doit être insérée avant elle (RFC 6376 §5.6) — dkimpy vérifie la première.
    upstream = "DKIM-Signature: v=1; a=rsa-sha256; c=relaxed/relaxed; d=exemple.fr; s=amont; h=from:subject;\r\n\tbh=AAAA; b=BBBB\r\n"
    send(upstream + message("upstream", ALICE, "Content-Type: text/html; charset=utf-8\r\n", "<p>Bonjour</p>\r\n"), "alice.martin@exemple.fr")
    raw = SINK.wait_for("X-Test-Case: upstream", sink_timeout)
    first = email.message_from_bytes(raw, policy=email.policy.compat32).get_all("DKIM-Signature")
    check("signature DKIM insérée avant la signature amont et valide",
          dkim_valid(raw) and len(first) == 2 and "s=sigmgr-e2e" in first[0].replace("\r\n", ""), str([f[:60] for f in first]))

    # Lignes de plus de 998 octets : Postfix les coupe APRÈS la signature (postconf(5), smtp_line_length_limit).
    # Message non modifié (compte technique) et message modifié avec une pièce jointe texte non modifiée.
    lengths = (997, 998, 999, 1995, 1996, 1997, 2047, 2048, 2049, 3586, 5000)
    long_text = "".join("%05d" % n + "x" * (n - 5) + "\r\n" for n in lengths)
    send(message("longlines", "Robot <noreply@exemple.fr>", "Content-Type: text/plain; charset=us-ascii\r\nContent-Transfer-Encoding: 7bit\r\n", long_text), "noreply@exemple.fr")
    raw = SINK.wait_for("X-Test-Case: longlines", sink_timeout)
    check("lignes longues coupées par Postfix : DKIM valide (message non modifié)", dkim_valid(raw) and max(len(l) for l in raw.split(b"\r\n")) <= 998)
    mixed_long = ("Content-Type: multipart/mixed; boundary=\"mixl\"\r\n",
                  "--mixl\r\nContent-Type: text/html; charset=utf-8\r\n\r\n<p>Rapport en pièce jointe</p>\r\n"
                  "--mixl\r\nContent-Type: text/plain; charset=us-ascii\r\nContent-Disposition: attachment; filename=\"export.csv\"\r\n\r\n"
                  + long_text + "--mixl--\r\n")
    send(message("longattach", ALICE, *mixed_long), "alice.martin@exemple.fr")
    raw = SINK.wait_for("X-Test-Case: longattach", sink_timeout)
    check("lignes longues dans une partie non modifiée : DKIM valide", dkim_valid(raw) and "Alice Martin" in parts(raw)[1])

    forged = "X-SigMgr-Processed: v1;pub=1;res=AlreadyValid;mac=00000000000000000000000000000000\r\n"
    send(message("forged", ALICE, "Content-Type: text/plain; charset=utf-8\r\n", "Sans signature\r\n", forged), "alice.martin@exemple.fr")
    msg, _, text = parts(SINK.wait_for("X-Test-Case: forged", sink_timeout))
    stamps = msg.get_all("X-SigMgr-Processed") or []
    check("tampon forgé ignoré, signature imposée", "Alice Martin" in text and len(stamps) == 1 and "mac=0000" not in stamps[0])


def send_many(raw, sender, recipients):
    with smtplib.SMTP("127.0.0.1", 25, timeout=60) as smtp:
        smtp.sendmail(sender, recipients, raw.encode("utf-8") if isinstance(raw, str) else raw)


def mixed_message(case):
    token_header = "X-SigMgr-Token: %s\r\n" % TOKEN if TOKEN else ""
    return ("%sFrom: %s\r\nTo: Emma Petit <emma.petit@exemple.fr>, Client <client@externe.example>\r\nCc: chloe.dubois@exemple.fr\r\n"
            "Subject: Test %s\r\nMessage-ID: <%s-%d@exemple.fr>\r\nX-Test-Case: %s\r\nMIME-Version: 1.0\r\n"
            "Content-Type: text/html; charset=utf-8\r\n\r\n<p>Bonjour à tous</p>\r\n" % (token_header, ALICE, case, case, random.randint(0, 10**9), case))


MIXED = ["emma.petit@exemple.fr", "client@externe.example", "chloe.dubois@exemple.fr"]


def split_delivery(gateway):
    print("Envoi séparé (collègues et extérieurs dans le même message) :")
    send_many(mixed_message("split"), "alice.martin@exemple.fr", MIXED)
    received = SINK.wait_all("X-Test-Case: split\r", 2)
    delivered = sorted(r for _, rcpts in received for r in rcpts)
    check("chaque destinataire reçoit le message une seule fois", delivered == sorted(MIXED), str([rcpts for _, rcpts in received]))
    inside = [raw for raw, rcpts in received if set(rcpts) == {"emma.petit@exemple.fr", "chloe.dubois@exemple.fr"}]
    outside = [raw for raw, rcpts in received if rcpts == ["client@externe.example"]]
    check("deux copies : collègues d'un côté, destinataire extérieur de l'autre", len(received) == 2 and len(inside) == 1 and len(outside) == 1)
    if inside and outside:
        msg_in, html_in, _ = parts(inside[0])
        msg_out, html_out, _ = parts(outside[0])
        check("collègues : signature des messages internes", INTERNAL_MARK in html_in and EXTERNAL_MARK not in html_in)
        check("extérieur : signature vers l'extérieur", EXTERNAL_MARK in html_out and INTERNAL_MARK not in html_out)
        same = all(msg_in.get(h) == msg_out.get(h) for h in ("To", "Cc", "Message-ID", "Subject"))
        check("« À », « Cc », objet et Message-ID identiques dans les deux copies", same and "client@externe.example" in msg_in.get("To", ""))
        check("copie extérieure marquée anti-boucle", msg_out.get("X-SigMgr-Split") == gateway.installation and msg_in.get("X-SigMgr-Split") is None)
        check("DKIM valide sur les deux copies", dkim_valid(inside[0]) and dkim_valid(outside[0]))
        check("jeton de soumission retiré des deux copies", b"X-SigMgr-Token" not in inside[0] and b"X-SigMgr-Token" not in outside[0])
    with open(gateway.log, encoding="utf-8") as f:
        check("envoi séparé journalisé sans adresse", any('"outcome":"SplitInserted"' in l and "@" not in l for l in f))

    print("Réinjection impossible (écoute fermée) : rien n'est perdu :")
    gateway.stop()
    gateway.start(split_port=SPLIT_PORT + 73)  # port fermé
    try:
        send_many(mixed_message("splitfail"), "alice.martin@exemple.fr", MIXED)
        received = SINK.wait_all("X-Test-Case: splitfail\r", 1)
        check("un seul message, remis à tous les destinataires", len(received) == 1 and sorted(received[0][1]) == sorted(MIXED), str([r for _, r in received]))
        if received:
            _, html, _ = parts(received[0][0])
            check("signature vers l'extérieur pour tous", EXTERNAL_MARK in html and INTERNAL_MARK not in html)
        with open(gateway.log, encoding="utf-8") as f:
            check("repli journalisé", any("envoi non séparé" in l for l in f))
    finally:
        gateway.stop()
        gateway.start()


def fail_open(gateway):
    print("Panne de la passerelle (arrêtée) :")
    gateway.stop()
    t0 = time.time()
    send(message("down", ALICE, "Content-Type: text/plain; charset=utf-8\r\n", "Passerelle arrêtée\r\n"), "alice.martin@exemple.fr")
    msg, _, text = parts(SINK.wait_for("X-Test-Case: down", 60))
    check("message délivré malgré la passerelle arrêtée", "Passerelle arrêtée" in text and "Alice Martin" not in text, "%.1fs" % (time.time() - t0))
    check("jeton retiré par Postfix quand la passerelle est arrêtée", msg.get("X-SigMgr-Token") is None)

    print("Passerelle bloquée (ne répond plus) :")
    hang = HangingMilter()
    try:
        t0 = time.time()
        send(message("hang", ALICE, "Content-Type: text/plain\r\n", "Passerelle bloquee\r\n"), "alice.martin@exemple.fr")
        _, _, text = parts(SINK.wait_for("X-Test-Case: hang", 60))
        elapsed = time.time() - t0
        check("message délivré malgré une passerelle bloquée", "Passerelle bloquee" in text, "%.1fs" % elapsed)
        print("    délai observé : %.1f s (délai milter configuré : 3 s)" % elapsed)
    finally:
        hang.close()
    gateway.start()


def performance(gateway, count=300, threads=6, warmup=30):
    print("Charge : %d messages, %d connexions parallèles (après %d messages de chauffe) :" % (count, threads, warmup))
    body = "<p>" + "Message de test. " * 200 + "</p>\r\n"  # ~3,5 Ko
    for i in range(warmup):
        send(message("warmup-%d" % i, ALICE, "Content-Type: text/html; charset=utf-8\r\n", body), "alice.martin@exemple.fr")
    for i in range(warmup):
        SINK.wait_for("X-Test-Case: warmup-%d\r" % i, 120)
    log_offset = os.path.getsize(gateway.log)

    def worker(ids):
        for i in ids:
            send(message("perf-%d" % i, ALICE, "Content-Type: text/html; charset=utf-8\r\n", body), "alice.martin@exemple.fr")

    t0 = time.time()
    chunks = [list(range(t, count, threads)) for t in range(threads)]
    ts = [threading.Thread(target=worker, args=(c,)) for c in chunks]
    for t in ts:
        t.start()
    for t in ts:
        t.join()
    for i in range(count):
        SINK.wait_for("X-Test-Case: perf-%d\r" % i, 120)
    elapsed = time.time() - t0
    durations = []
    with open(gateway.log, encoding="utf-8") as f:
        f.seek(log_offset)
        for line in f:
            try:
                entry = json.loads(line)
            except ValueError:
                continue
            if entry.get("event") == "message" and entry.get("outcome") == "Inserted":
                durations.append(entry["ms"])
    durations.sort()
    q = lambda p: durations[min(len(durations) - 1, int(round(p * (len(durations) - 1))))]
    stats = {"messages": count, "seconds": round(elapsed, 2), "per_second": round(count / elapsed, 1),
             "p50_ms": q(0.50), "p95_ms": q(0.95), "p99_ms": q(0.99), "max_ms": durations[-1], "measured": len(durations)}
    signed = sum(1 for i in range(count) if b"sm1-b." in SINK.wait_for("X-Test-Case: perf-%d\r" % i, 1))
    stats["signed"] = signed
    stats["dkim_valid_sample"] = sum(1 for i in range(0, count, 15) if dkim_valid(SINK.wait_for("X-Test-Case: perf-%d\r" % i, 1)))
    stats["dkim_sample_size"] = len(range(0, count, 15))
    check("tous les messages de charge délivrés et signés", signed == count and len(durations) >= count, json.dumps(stats))
    check("DKIM valide sur l'échantillon de charge", stats["dkim_valid_sample"] == stats["dkim_sample_size"], json.dumps(stats))
    print("    " + json.dumps(stats))
    return stats


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--work", required=True)
    parser.add_argument("--server-dll", required=True)
    parser.add_argument("--gateway-dll", required=True)
    args = parser.parse_args()
    os.makedirs(args.work, exist_ok=True)

    sink = ThreadedServer(("127.0.0.1", SINK_PORT), SmtpHandler)
    threading.Thread(target=sink.serve_forever, daemon=True).start()

    print("Publication depuis la console (données de démonstration)…")
    ws, installation, version = publish(args.work, args.server_dll)
    key = os.path.join(ws, "keys", "publication-key.public.json")
    gateway = Gateway(args.gateway_dll, args.work, installation, key)
    print("  " + gateway.import_package(os.path.join(ws, "publications", str(version), "package")))
    print("  clé DKIM : " + gateway.dkim_keygen("exemple.fr", DKIM_SELECTOR))
    global TOKEN
    TOKEN = gateway.token()
    gateway.start()
    configure_postfix(args.work)
    try:
        scenarios(gateway)
        split_delivery(gateway)
        fail_open(gateway)
        stats = performance(gateway)
    finally:
        gateway.stop()
        subprocess.run(["postfix", "stop"], capture_output=True)
        if os.path.exists(POSTFIX_LOG):
            subprocess.run(["cp", POSTFIX_LOG, os.path.join(args.work, "postfix.log")])

    outbox = os.path.join(args.work, "received")
    os.makedirs(outbox, exist_ok=True)
    for i, raw in enumerate(SINK.messages):
        with open(os.path.join(outbox, "%04d.eml" % i), "wb") as f:
            f.write(raw)

    failed = [r for r in RESULTS if not r[1]]
    report = {"results": [{"name": n, "ok": ok, "detail": d} for n, ok, d in RESULTS], "performance": stats,
              "postfix": run(["postconf", "-h", "mail_version"]).stdout.strip()}
    with open(os.path.join(args.work, "report.json"), "w", encoding="utf-8") as f:
        json.dump(report, f, ensure_ascii=False, indent=2)
    print("\n%d/%d vérifications réussies (Postfix %s)." % (len(RESULTS) - len(failed), len(RESULTS), report["postfix"]))
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
