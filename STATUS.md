# STATUS

**Dernière mise à jour : 2026-11-17 — session 2, troisième incrément : passerelle de signature (POC G1)**

## Cadre en vigueur
- Produit **multi-plateforme** (ADR-010) : remplissage des signatures dans les logiciels + blocage à l'envoi, ciblage **utilisateur / groupe / tous**, installé chez le client.
- **Aucune action technique du commanditaire** (ADR-015) ; il teste sur son **poste Windows** ce qui peut l'être (console « mode poste », ADR-016). Validation réelle Outlook / Microsoft 365 / Gmail / Exchange en phase pilote menée par un tiers.

## Livrable testable
**`SignatureManager.exe`** (Windows, autonome, ~50 Mo) : artefact « SignatureManager-win-x64 » de chaque exécution CI réussie. Guide : `docs/GUIDE_DEMO_WINDOWS.md`.
Fonctions : qui reçoit quoi (aperçu HTML + texte par personne), éditeur de modèles avec aperçu en direct sur une personne choisie, règles tous / groupe / personne, import d'annuaire CSV (export Excel), publication signée versionnée.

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
| **Passerelle** `SigMgr.Gateway` — module milter C# pour Postfix : ajout/restauration de la signature, anti-doublon, placement sous la réponse, exclusions (S/MIME, PGP, rapports, invitations, auto-réponses), intégrité des pièces jointes, tampon anti-boucle authentifié, fail-open, rechargement à chaud | 39 (corpus synthétique + client milter simulé) |
| **Passerelle + Postfix 3.8.6 réel** (`tools/gateway-e2e.sh`, en CI) | 11/11 : signature, restauration, pièce jointe intacte, S/MIME intact, faux tampon, **passerelle arrêtée / bloquée → messages délivrés**, 300 messages signés ; traitement p50 0,97 ms / p99 3,12 ms |

**Total : 183 tests automatisés + 11 vérifications de bout en bout, 0 échec ; aucun paquet vulnérable connu.**

## Limites connues
- Mode poste = démonstration : un seul utilisateur, pas d'authentification, pas d'audit, pas de sauvegarde automatisée.
- Exécutable **non signé** (avertissement SmartScreen) — dépend du certificat (Q-I07).
- Éditeur : blocs « colonnes » et conditions d'affichage non modifiables dans la console (conservés tels quels) ; exclusions de règles non éditables.
- Images : adresse https uniquement (pas encore de téléversement d'assets).
- La passerelle n'est pas encore raccordée à une vraie messagerie (Microsoft 365, Google, Exchange) : il faut un domaine public et un environnement de test (phase pilote).
- Passerelle : pas encore d'endurance 72 h, de haute disponibilité à 2 instances, de signature DKIM, ni de corpus de messages réels. Un redémarrage du module laisse passer quelques secondes de messages non signés (R-22).

## Prochaines étapes proposées
1. Passerelle : image de déploiement (conteneur Postfix + module, configuration fermée par défaut, pas de relais ouvert), signature DKIM (remise directe Google), endurance et HA à 2 instances, supervision du taux de fail-open, activation par socket (R-22).
2. Console : édition des conditions, exclusions et colonnes ; images embarquées ; rollback de publication.
3. Connecteurs (complément Outlook, API Gmail) contre simulateurs, en attendant la phase pilote.
4. Phase pilote (Q-I18) : un client ou un testeur, avec un domaine de test, pour raccorder la passerelle à Microsoft 365 ou Google.
