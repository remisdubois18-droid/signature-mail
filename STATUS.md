# STATUS

**Dernière mise à jour : 2026-11-17 — session 2, deuxième incrément de code**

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

**Total : 144 tests automatisés, 0 échec ; aucun paquet vulnérable connu.**

## Limites connues
- Mode poste = démonstration : un seul utilisateur, pas d'authentification, pas d'audit, pas de sauvegarde automatisée.
- Exécutable **non signé** (avertissement SmartScreen) — dépend du certificat (Q-I07).
- Éditeur : blocs « colonnes » et conditions d'affichage non modifiables dans la console (conservés tels quels) ; exclusions de règles non éditables.
- Images : adresse https uniquement (pas encore de téléversement d'assets).
- Rien n'est encore poussé vers Outlook, Gmail ou une passerelle.

## Prochaines étapes proposées
1. Retours du commanditaire sur la console (ergonomie, vocabulaire).
2. Édition des conditions, exclusions et colonnes ; téléversement d'images (embarquées) ; rollback de publication.
3. Passerelle locale (POC G1 : Postfix + milter C#, fail-open) — entièrement testable ici.
4. Connecteurs (Gmail API, complément Outlook) contre simulateurs, en attendant la phase pilote.
