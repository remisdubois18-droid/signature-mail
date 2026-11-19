# STATUS

**Dernière mise à jour : 2026-11-18 — session 2, neuvième incrément : signature tapée à la main remplacée par la passerelle ; images (logos) choisies sur le PC ; agent Outlook classique ; signatures temporaires ; mode expert (HTML)**

## Cadre en vigueur
- Produit **multi-plateforme** (ADR-010) : remplissage des signatures dans les logiciels + blocage à l'envoi, ciblage **utilisateur / groupe / tous**, installé chez le client.
- **Aucune action technique du commanditaire** (ADR-015) ; il teste sur son **poste Windows** ce qui peut l'être (console « mode poste », ADR-016). Validation réelle Outlook / Microsoft 365 / Gmail / Exchange en phase pilote menée par un tiers.

## Livrables testables
- **`SignatureManager.exe`** (Windows, autonome, ~50 Mo) : artefact « SignatureManager-win-x64 » de chaque exécution CI réussie. Guide : `docs/GUIDE_DEMO_WINDOWS.md`.
  Fonctions : qui reçoit quoi (aperçu HTML + texte par personne, **à une date choisie**), **signatures temporaires** (règles avec période), **tester la passerelle** (moteur réel de la passerelle : message avant / après, 5 situations dont la signature tapée à la main, tout expéditeur), éditeur de modèles avec aperçu en direct (**logo choisi sur le PC**, **onglet Expert HTML** assaini), règles tous / groupe / personne, import d'annuaire CSV (export Excel), publication signée versionnée, **kit passerelle** à télécharger par publication.
- **`SignatureManagerAgent.exe`** (dans le même zip) : agent Outlook classique — installe la signature (avec votre nom et le logo) dans votre Outlook et la remet en place si elle est modifiée. Essai guidé dans la console (« Postes (Outlook) » → « Installer dans mon Outlook ») ; démarrage en une page : `COMMENCER ICI.txt` du zip. Testé automatiquement sur Windows (registre simulé) ; **à confirmer avec votre Outlook 2019**.
- **`sigmgr-gateway-linux-x64.tar.gz`** (passerelle, ~32 Mo) : artefact « sigmgr-gateway-linux-x64 » de chaque exécution CI. Exécutable Linux autonome + Dockerfile (image construite chez le client : Ubuntu 24.04 + Postfix) + unité systemd. Guide : `docs/GUIDE_PASSERELLE.md`. Nécessite un serveur Linux : **non testable sur le poste Windows**.

## Terminé et testé
| Composant | Tests |
|---|---|
| `SigMgr.Signature.Core` — empreinte, marqueurs, paquets signés ECDSA, activation atomique | 56 |
| `SigMgr.Rendering` — modèle par blocs, HTML email + texte, validation, mode expert assaini, images du PC | 60 |
| `SigMgr.Rules` — règles tous / groupe / utilisateur, périodes, compilation par adresse | 24 |
| `SigMgr.Publishing` — compilation de publication, variantes dédupliquées, calendrier, images embarquées, paquet signé | 11 |
| `SigMgr.Server` — API, stockage atomique, import CSV (UTF-8 / Windows-1252, « ; »), clé DPAPI, sécurité locale (127.0.0.1, Host, anti-CSRF, CSP), simulation de passerelle, kit passerelle (importé comme le ferait la passerelle), **agent Outlook contre la vraie console** (installation, verrou, image dans `_files`, période, désinstallation), envoi d'images (contenu vérifié, 1 Mo), essai « avec mon nom » (fiche, publication, installation), **mode strict** (autres signatures mises de côté puis restaurées, rien d'effacé ; signature remise à l'envoi, jamais doublée), adresse de la console de l'agent installé | 45 (serveur réel) |
| Console web | **Parcours du guide Windows dans Chromium, en CI** : qui reçoit quoi, éditeur, Tester la passerelle (6 situations), modèle et règle modifiés puis simulés, **logo envoyé depuis le PC** (aperçu et simulation), signature tapée à la main, signature temporaire, mode expert, publication, téléchargement du kit, **essai dans Outlook en 3 étapes** (agent simulé), 0 erreur JavaScript |
| Paquet Windows | Construction croisée vérifiée ici ; **test de fumée sur un vrai Windows en CI** (démarrage, console, simulation de passerelle, publication, kit, clé DPAPI, refus anti-CSRF) |
| **Passerelle** `SigMgr.Gateway` — module milter C# pour Postfix : ajout/restauration de la signature, exclusions (S/MIME, PGP, rapports, invitations, auto-réponses), intégrité des pièces jointes, tampon anti-boucle authentifié, fail-open, rechargement à chaud ; **DKIM** (RFC 6376, rotation, rechargement à chaud, message intact si DKIM impossible) ; **jeton de soumission** (T-33) ; signatures temporaires ; images du PC (hébergées ou retirées) ; **signature tapée à la main** et **ancienne signature choisie dans Outlook** remplacées avec prudence | 118 (corpus synthétique, client milter simulé, vérificateur DKIM MimeKit, fuzzing MIME : 2 000 messages malformés, imbrication 5 000 niveaux) |
| **Passerelle + Postfix 3.8.6 réel** (`tools/gateway-e2e.sh`, en CI) | 23/23 : signature, restauration, pièce jointe et S/MIME intacts, **DKIM vérifié par dkimpy** (y compris lignes de 997 à 5 000 caractères), refus sans jeton, jeton jamais délivré, passerelle arrêtée / bloquée → messages délivrés, 300 messages signés ; p50 1,7 ms / p99 5,4 ms avec DKIM |
| **Image conteneur construite depuis le paquet** (`tools/gateway-container.sh`, en CI) | 28/28 : configuration fermée par défaut (5 refus dont relais ouvert et injection), compte de service, import, jeton, DKIM créé au démarrage, domaine étranger refusé, relance automatique du module, persistance, sonde de santé, arrêt propre, 2e instance avec secrets partagés |

**Total : 314 tests automatisés + parcours Chromium + 51 vérifications de bout en bout (Postfix, image), 0 échec ; aucun paquet vulnérable connu.**

Démonstration : page « Essais de la passerelle » (dix messages réels avant / après, capturés le 18/11 à travers Postfix + passerelle) publiée pour le commanditaire.

## Limites connues
- Sur le poste, la signature ne peut pas être rendue impossible à effacer pendant l'écriture (aucun outil ne le peut dans Outlook) : en mode strict, l'agent empêche d'en choisir une autre et la **remet à l'envoi** (Outlook classique du poste, agent en marche) ; pour le téléphone et le web, c'est la passerelle. Contrôle à l'envoi et repère `_MailAutoSig` **à confirmer sur Outlook 2019**.
- Mode poste = démonstration : un seul utilisateur, pas d'authentification, pas d'audit, pas de sauvegarde automatisée.
- Exécutable Windows **non signé** (avertissement SmartScreen) — dépend du certificat (Q-I07).
- Éditeur : blocs « colonnes » et conditions d'affichage non modifiables dans la console (conservés tels quels) ; exclusions de règles non éditables.
- Images choisies sur le PC : intégrées par Outlook classique (**à confirmer sur Outlook 2019**, guide étape 7) ; la passerelle les retire si aucune adresse d'hébergement n'est configurée (`SIGMGR_ASSET_BASE_URL`) — intégration directe dans le message (CID) à étudier. Formats PNG, JPG, GIF (pas de SVG, mal affiché par les messageries).
- La passerelle n'est pas encore raccordée à une vraie messagerie (Microsoft 365, Google, Exchange) : les étapes plateforme du guide sont **à valider en pilote** ; pour Google, l'ajout de l'en-tête de jeton est à confirmer (Q-I19).
- Passerelle : pas encore d'endurance 72 h, de bascule HA réelle, ni de corpus de messages réels ; unité systemd non testée. Module arrêté ⇒ quelques secondes sans signature et sans contrôle du jeton (R-22, R-23 ; relance en 2 s).

## Prochaines étapes proposées
0. **Lot 1 « PC uniquement » (décision du 19/11, voir `ROADMAP.md`)** : agent installé (en cours), console partagée, gestion des postes, espace signatures finalisé + Active Directory, guide client. La passerelle (lot 2) est en attente.
1. Retours du commanditaire sur le parcours de test (`docs/GUIDE_DEMO_WINDOWS.md`, étape 3).
2. Passerelle : endurance et charge prolongées, fuzzing MIME, supervision (taux de fail-open, refus), contrôle d'autorisation « fermé » indépendant du module (R-23), vérification documentaire Google (Q-I19), réencodage des lignes trop longues plutôt que leur coupure par Postfix.
3. Console : édition des conditions, exclusions et colonnes ; rollback de publication ; passerelle : images intégrées au message (CID) sans hébergement.
4. Connecteurs (complément Outlook, API Gmail) contre simulateurs, en attendant la phase pilote.
5. Phase pilote (Q-I18) : un client ou un testeur, avec un domaine de test, pour raccorder la passerelle à Microsoft 365 ou Google (kit passerelle prêt).
