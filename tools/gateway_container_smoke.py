#!/usr/bin/env python3
"""Test de l'image conteneur de la passerelle : Postfix et module DANS l'image, configurés par l'environnement.

Complète tools/gateway_e2e.py (Postfix de la machine) : on vérifie ici ce que livre le paquet — configuration
fermée par défaut, compte de service, jeton de soumission, DKIM créé au démarrage, relance automatique du module,
persistance des volumes, sonde de santé, arrêt propre. Prérequis : Docker, port 25 libre, exécution en root.
"""
import argparse
import json
import os
import smtplib
import subprocess
import sys
import threading
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))  # -I retire le répertoire du script du chemin
import gateway_e2e as e2e  # noqa: E402  (puits SMTP, publication depuis la console, vérification DKIM)

NAME = "sigmgr-smoke"
VOLUMES = ("sigmgr-smoke-store", "sigmgr-smoke-spool")
VOLUMES_B = ("sigmgr-smoke-store-b", "sigmgr-smoke-spool-b")
check = e2e.check


def docker(*args, check_rc=True, timeout=120):
    result = subprocess.run(["docker", *args], capture_output=True, text=True, timeout=timeout)
    if check_rc and result.returncode != 0:
        raise RuntimeError("docker %s : %s" % (" ".join(args[:2]), result.stderr.strip() or result.stdout.strip()))
    return result


def logs():
    result = docker("logs", NAME, check_rc=False)
    return result.stdout + result.stderr


def wait_log(marker, count=1, timeout=60):
    deadline = time.time() + timeout
    while time.time() < deadline:
        if logs().count(marker) >= count:
            return True
        time.sleep(0.5)
    return False


def gateway_pid():
    script = 'for d in /proc/[0-9]*; do [ "$(cat $d/comm 2>/dev/null)" = sigmgr-gateway ] && echo "${d#/proc/} $(stat -c %U $d)"; done; true'
    lines = docker("exec", NAME, "bash", "-c", script).stdout.split()
    return (lines[0], lines[1]) if len(lines) >= 2 else (None, None)


def environment(installation, **overrides):
    env = {
        "SIGMGR_HOSTNAME": "passerelle.test",
        "SIGMGR_INSTALLATION_ID": installation,
        "SIGMGR_ALLOWED_NETWORKS": "127.0.0.0/8",
        "SIGMGR_SENDER_DOMAINS": "exemple.fr",
        "SIGMGR_DELIVERY": "relay",
        "SIGMGR_RELAYHOST": "[127.0.0.1]:%d" % e2e.SINK_PORT,
        "SIGMGR_OUTBOUND_TLS": "may",  # le puits de test ne propose pas STARTTLS
        "SIGMGR_DKIM_DOMAINS": "exemple.fr",
        "SIGMGR_DKIM_SELECTOR": "sigmgr-ct",
        "SIGMGR_SPLIT_ENABLED": "yes",  # désactivé par défaut : activé ici pour l'éprouver
    }
    env.update(overrides)
    return [x for k, v in env.items() if v is not None for x in ("-e", "%s=%s" % (k, v))]


def start(image, installation, key, package, volumes=VOLUMES, extra=(), **overrides):
    docker("run", "-d", "--name", NAME, "--network", "host", "--hostname", "passerelle.test",
           "--health-interval", "2s", "--health-start-period", "5s",
           *environment(installation, **overrides), *extra,
           "-v", "%s:/etc/sigmgr/trusted-key.json:ro" % key, "-v", "%s:/import:ro" % package,
           "-v", "%s:/var/lib/sigmgr" % volumes[0], "-v", "%s:/var/spool/postfix" % volumes[1], image)


def refused_config(image, installation, key, label, **overrides):
    result = docker("run", "--rm", "--network", "host", *environment(installation, **overrides),
                    "-v", "%s:/etc/sigmgr/trusted-key.json:ro" % key, image, check_rc=False, timeout=60)
    output = (result.stdout + result.stderr).strip().splitlines()
    check("démarrage refusé : " + label, result.returncode != 0, output[-1] if output else "")


def html(case, token=True):
    return e2e.message(case, e2e.ALICE, "Content-Type: text/html; charset=utf-8\r\n", "<p>Bonjour %s</p>\r\n" % case, token=token)


def signed(case, timeout=30):
    raw = e2e.SINK.wait_for("X-Test-Case: %s\r" % case, timeout)
    _, body, _ = e2e.parts(raw)
    return raw, "sm1-b." in body and "Alice Martin" in body


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--work", required=True)
    parser.add_argument("--server-dll", required=True)
    parser.add_argument("--image", required=True)
    args = parser.parse_args()
    os.makedirs(args.work, exist_ok=True)

    sink = e2e.ThreadedServer(("127.0.0.1", e2e.SINK_PORT), e2e.SmtpHandler)
    threading.Thread(target=sink.serve_forever, daemon=True).start()
    print("Publication depuis la console (données de démonstration)…")
    ws, installation, version = e2e.publish(args.work, args.server_dll)
    key = os.path.join(ws, "keys", "publication-key.public.json")
    package = os.path.join(ws, "publications", str(version), "package")

    docker("rm", "-f", NAME, check_rc=False)
    for volume in VOLUMES + VOLUMES_B:
        docker("volume", "rm", "-f", volume, check_rc=False)

    print("Configuration fermée par défaut :")
    refused_config(args.image, installation, key, "réseaux autorisés absents", SIGMGR_ALLOWED_NETWORKS=None)
    refused_config(args.image, installation, key, "relais ouvert (0.0.0.0/0)", SIGMGR_ALLOWED_NETWORKS="0.0.0.0/0")
    refused_config(args.image, installation, key, "domaines expéditeurs absents", SIGMGR_SENDER_DOMAINS=None)
    refused_config(args.image, installation, key, "mode de remise absent", SIGMGR_DELIVERY=None)
    refused_config(args.image, installation, key, "valeur injectant un paramètre", SIGMGR_HOSTNAME="a.test\nrelayhost=evil")
    refused_config(args.image, installation, key, "envoi séparé : valeur inconnue", SIGMGR_SPLIT_ENABLED="peut-etre")
    refused_config(args.image, installation, key, "envoi séparé : port de réinjection invalide", SIGMGR_SPLIT_REINJECT_PORT="25x")

    stats = {}
    try:
        print("Démarrage du conteneur :")
        t0 = time.time()
        start(args.image, installation, key, package)
        check("passerelle démarrée dans le conteneur", wait_log('"event":"start"'), logs()[-800:])
        e2e.wait_port(25)
        stats["startup_seconds"] = round(time.time() - t0, 1)
        pid, user = gateway_pid()
        check("module exécuté sous le compte de service", user == "sigmgr", str(user))
        listener = docker("exec", NAME, "postconf", "-M", "127.0.0.1:10026/inet", check_rc=False).stdout
        check("écoute de réinjection locale sans milter (envoi séparé)", "smtpd_milters=" in listener and listener.startswith("127.0.0.1:10026"), listener.strip())
        check("envoi séparé actif (SIGMGR_SPLIT_ENABLED=yes)", wait_log('"event":"split","outcome":"On"', timeout=10))

        out = docker("exec", NAME, "sigmgr", "import", "/import").stdout.strip()
        check("publication importée", "activé" in out, out)
        check("politique chargée à chaud", wait_log('"event":"policy","outcome":"Loaded"', timeout=30))
        token_out = docker("exec", NAME, "sigmgr", "token").stdout
        e2e.TOKEN = next(l.split(":", 1)[1].strip() for l in token_out.splitlines() if l.strip().startswith("X-SigMgr-Token:"))
        records = docker("exec", NAME, "sigmgr", "dkim-records").stdout.strip()
        name, _, value = records.partition(" TXT ")
        e2e.DKIM_DNS[name.lower()] = value.strip().strip('"')
        check("clé DKIM créée au démarrage (SIGMGR_DKIM_DOMAINS)", name == "sigmgr-ct._domainkey.exemple.fr", records)

        print("Messages :")
        e2e.send(html("ct-html"), "alice.martin@exemple.fr")
        raw, ok = signed("ct-html")
        check("message signé par le conteneur", ok)
        check("DKIM valide (dkimpy)", e2e.dkim_valid(raw))
        check("jeton de soumission retiré", b"X-SigMgr-Token" not in raw)
        try:
            e2e.send(html("ct-notoken", token=False), "alice.martin@exemple.fr")
            refused = ""
        except smtplib.SMTPDataError as ex:
            refused = "%d" % ex.smtp_code
        check("message sans jeton refusé", refused == "550", refused or "accepté")
        try:
            e2e.send(e2e.message("ct-foreign", "Autre <x@ailleurs.example>", "Content-Type: text/plain\r\n", "Relais ?\r\n"), "x@ailleurs.example")
            foreign = ""
        except (smtplib.SMTPSenderRefused, smtplib.SMTPRecipientsRefused) as ex:
            foreign = str(getattr(ex, "smtp_code", "")) or "refusé"
        check("expéditeur d'un autre domaine refusé par Postfix", foreign != "", foreign or "accepté")

        print("Arrêt brutal du module :")
        docker("exec", NAME, "kill", "-9", pid)
        e2e.send(html("ct-killed"), "alice.martin@exemple.fr")
        raw = e2e.SINK.wait_for("X-Test-Case: ct-killed\r", 60)
        check("message délivré pendant la relance (fail-open)", b"X-SigMgr-Token" not in raw)
        check("module relancé automatiquement", wait_log('"event":"start"', count=2, timeout=30))
        e2e.send(html("ct-after-restart"), "alice.martin@exemple.fr")
        check("signature imposée après relance", signed("ct-after-restart")[1])

        print("Redémarrage du conteneur (volumes conservés) :")
        docker("restart", NAME, timeout=60)
        check("redémarrage", wait_log('"event":"start"', count=3, timeout=60))  # 3e démarrage du module
        e2e.wait_port(25)
        time.sleep(1)
        same = docker("exec", NAME, "sigmgr", "dkim-records").stdout.strip() == records
        check("clé DKIM conservée", same)
        e2e.send(html("ct-persist"), "alice.martin@exemple.fr")
        raw, ok = signed("ct-persist")
        check("politique et clé conservées après redémarrage", ok and e2e.dkim_valid(raw))

        deadline = time.time() + 30
        health = ""
        while time.time() < deadline and health != "healthy":
            health = docker("inspect", "--format", "{{.State.Health.Status}}", NAME).stdout.strip()
            time.sleep(1)
        check("sonde de santé : healthy", health == "healthy", health)
        healthchecks = logs().count('"event":"session"') + logs().count("Exception")
        check("sonde de santé sans bruit dans le journal", healthchecks == 0, str(healthchecks))

        t0 = time.time()
        docker("stop", "-t", "30", NAME, timeout=60)
        stats["stop_seconds"] = round(time.time() - t0, 1)
        check("arrêt propre en moins de 10 s", stats["stop_seconds"] < 10, "%.1f s" % stats["stop_seconds"])
        docker("rm", "-f", NAME)

        # Deuxième instance (haute disponibilité) : secret anti-boucle et jeton partagés en secrets Docker,
        # clé DKIM propre à l'instance (autre sélecteur, autre volume).
        print("Deuxième instance avec secrets partagés :")
        secrets = os.path.join(args.work, "secrets")
        os.makedirs(secrets, exist_ok=True)
        shared_token = "partage-" + "0123456789abcdef" * 3
        with open(os.path.join(secrets, "sigmgr-submission-token"), "w", encoding="ascii") as f:
            f.write(shared_token + "\n")
        with open(os.path.join(secrets, "sigmgr-gateway-secret"), "wb") as f:
            f.write(os.urandom(32))
        for name in os.listdir(secrets):
            os.chmod(os.path.join(secrets, name), 0o444)  # comme les secrets montés par Docker Compose
        start(args.image, installation, key, package, volumes=VOLUMES_B, SIGMGR_DKIM_SELECTOR="sigmgr-ct-b",
              extra=("-v", "%s:/run/secrets:ro" % secrets))
        check("instance B démarrée", wait_log('"event":"start"'), logs()[-600:])
        e2e.wait_port(25)
        docker("exec", NAME, "sigmgr", "import", "/import")
        wait_log('"event":"policy","outcome":"Loaded"', timeout=30)
        token_b = docker("exec", NAME, "sigmgr", "token").stdout
        check("jeton lu dans le secret partagé", shared_token in token_b, token_b.strip())
        pid_b, _ = gateway_pid()
        cmdline = docker("exec", NAME, "cat", "/proc/%s/cmdline" % pid_b).stdout.replace("\0", " ")
        check("secret anti-boucle partagé utilisé", "/run/secrets/sigmgr-gateway-secret" in cmdline, cmdline)
        records_b = docker("exec", NAME, "sigmgr", "dkim-records").stdout.strip()
        name_b, _, value_b = records_b.partition(" TXT ")
        e2e.DKIM_DNS[name_b.lower()] = value_b.strip().strip('"')
        e2e.TOKEN = shared_token
        e2e.send(html("ct-instance-b"), "alice.martin@exemple.fr")
        raw, ok = signed("ct-instance-b")
        check("instance B : signature et DKIM avec son propre sélecteur", ok and e2e.dkim_valid(raw) and b"s=sigmgr-ct-b" in raw)
    finally:
        with open(os.path.join(args.work, "container.log"), "w", encoding="utf-8") as f:
            f.write(logs())
        docker("rm", "-f", NAME, check_rc=False)
        for volume in VOLUMES + VOLUMES_B:
            docker("volume", "rm", "-f", volume, check_rc=False)

    failed = [r for r in e2e.RESULTS if not r[1]]
    report = {"results": [{"name": n, "ok": ok, "detail": d} for n, ok, d in e2e.RESULTS], "stats": stats,
              "image_size": docker("image", "inspect", "--format", "{{.Size}}", args.image).stdout.strip()}
    with open(os.path.join(args.work, "container-report.json"), "w", encoding="utf-8") as f:
        json.dump(report, f, ensure_ascii=False, indent=2)
    print("\n%d/%d vérifications réussies (%s)." % (len(e2e.RESULTS) - len(failed), len(e2e.RESULTS), json.dumps(stats)))
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
