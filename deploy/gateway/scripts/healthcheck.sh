#!/usr/bin/env bash
# Sonde de santé : Postfix actif ET passerelle en écoute. Une passerelle arrêtée n'empêche pas le courrier
# de passer (fail-open), mais les signatures ne sont plus imposées : l'état « unhealthy » doit alerter.
postfix status > /dev/null 2>&1 || exit 1
(exec 3<>"/dev/tcp/127.0.0.1/${SIGMGR_MILTER_PORT:-8892}") 2>/dev/null || exit 1
