# STATUS

**Dernière mise à jour : 2026-11-17 — session 2, quatrième incrément : DKIM et paquet d'installation de la passerelle**

## Cadre en vigueur
- Produit **multi-plateforme** (ADR-010) : remplissage des signatures dans les logiciels + blocage à l'envoi, ciblage **utilisateur / groupe / tous**, installé chez le client.
- **Aucune action technique du commanditaire** (ADR-015) ; il teste sur son **poste Windows** ce qui peut l'être (console « mode poste », ADR-016). Validation réelle Outlook / Microsoft 365 / Gmail / Exchange en phase pilote menée par un tiers.

## Livrables testables
- **`SignatureManager.exe`** (Windows, autonome, ~50 Mo) : artefact « SignatureManager-win-x64 » de chaque exécution CI réussie. Guide : `docs/GUIDE_DEMO_WINDOWS.md`.
  Fonctions : qui reçoit quoi (aperçu HTML + texte par personne), éditeur de modèles avec aperçu en direct sur une personne choisie, règles tous / groupe / personne, import d'annuaire CSV (export Excel), publication signée versionnée.
- **`sigmgr-gateway-linux-x64.tar.gz`** (passerelle, ~32 Mo) : artefact « sigmgr-gateway-linux-x64 » de chaque exécution CI. Exécutable Linux autonome + Dockerfile (image construite chez le client : Ubuntu 24.04 + Postfix) + unité systemd. Guide : `docs/GUIDE_PASSERELLE.md`. Nécessite un serveur Linux : **non testable sur le poste Windows**.

## Terminé et testé
| Composant | Tests |
|---|---|
| `SigMgr.Signature.Core` — empreinte, marqueurs, paquets signés ECDSA, activation atomique | 56 |
| `SigMgr.Rendering` — modèle par blocs, HTML email + texte, validation | 41 |
| `SigMgr.Rules` — règles tous / groupe / utilisateur, compilation par adresse | 22 |
| `SigMgr.Publishing` — compilation de publication, variantes dédupliquées, paquet signé | 9 |
| `SigMgr.Server` — API, stockage atomique, import CSV (UTF-8 / Windows-1252, « ; »), clé DPAPI, sécurité locale (127.0.0.1, Host, anti-CSRF, CSP) | 16 (serveur réel) |
| Console web | Parcours Chromium (`tests/e2e/console-smoke.cjs`) : navigation, édition + aperçu, publication, 0 erreur JavaScript |
| Paquet Windows | Construction croisée vérifiée ici ; **test de fumée sur un vrai Windows en CI** (démarrage, console, publication, clé DPAPI, refus anti-CSRF) |
| **Passerelle** `SigMgr.Gateway` — module milter C# pour Postfix : ajout/restauration de la signature, exclusions (S/MIME, PGP, rapports, invitations, auto-réponses), intégrité des pièces jointes, tampon anti-boucle authentifié, fail-open, rechargement à chaud ; **DKIM** (RFC 6376, rotation, rechargement à chaud, message intact si DKIM impossible) ; **jeton de soumission** (T-33) | 73 (corpus synthétique, client milter simulé, vérificateur DKIM MimeKit) |
| **Passerelle + Postfix 3.8.6 réel** (`tools/gateway-e2e.sh`, en CI) | 21/21 : signature, restauration, pièce jointe et S/MIME intacts, **DKIM vérifié par dkimpy**, refus sans jeton, jeton jamais délivré (340 messages), passerelle arrêtée / bloquée → messages délivrés, 300 messages signés ; p50 1,8 ms / p99 6,3 ms avec DKIM |
| **Image conteneur construite depuis le paquet** (`tools/gateway-container.sh`, en CI) | 28/28 : configuration fermée par défaut (5 refus dont relais ouvert et injection), compte de service, import, jeton, DKIM créé au démarrage, domaine étranger refusé, relance automatique du module, persistance, sonde de santé, arrêt propre, 2e instance avec secrets partagés |

**Total : 217 tests automatisés + 49 vérifications de bout en bout, 0 échec ; aucun paquet vulnérable connu.**

## Limites connues
- Mode poste = démonstration : un seul utilisateur, pas d'authentification, pas d'audit, pas de sauvegarde automatisée.
- Exécutable Windows **non signé** (avertissement SmartScreen) — dépend du certificat (Q-I07).
- Éditeur : blocs « colonnes » et conditions d'affichage non modifiables dans la console (conservés tels quels) ; exclusions de règles non éditables.
- Images : adresse https uniquement (pas encore de téléversement d'assets).
- La passerelle n'est pas encore raccordée à une vraie messagerie (Microsoft 365, Google, Exchange) : les étapes plateforme du guide sont **à valider en pilote** ; pour Google, l'ajout de l'en-tête de jeton est à confirmer (Q-I19).
- Passerelle : pas encore d'endurance 72 h, de bascule HA réelle, ni de corpus de messages réels ; unité systemd non testée. Module arrêté ⇒ quelques secondes sans signature et sans contrôle du jeton (R-22, R-23 ; relance en 2 s).

## Prochaines étapes proposées
1. Passerelle : endurance et charge prolongées, fuzzing MIME, supervision (taux de fail-open, refus), contrôle d'autorisation « fermé » indépendant du module (R-23), vérification documentaire Google (Q-I19).
2. Console : édition des conditions, exclusions et colonnes ; images embarquées ; rollback de publication ; export de la publication vers la passerelle.
3. Connecteurs (complément Outlook, API Gmail) contre simulateurs, en attendant la phase pilote.
4. Phase pilote (Q-I18) : un client ou un testeur, avec un domaine de test, pour raccorder la passerelle à Microsoft 365 ou Google.
