# STATUS

**Dernière mise à jour : 2026-11-25 — signature des messages internes / vers l'extérieur (règles « Pour quels messages ? », domaines de l'organisation, agent à l'envoi, passerelle avec envoi séparé des messages mixtes) ; avant : « Destinataires et périodes » en cartes, la plus précise l'emporte, jours de la semaine, boîtes partagées.**

## Cadre en vigueur
- Produit **multi-plateforme** (ADR-010) : remplissage des signatures dans les logiciels + blocage à l'envoi, ciblage **utilisateur / groupe / tous**, installé chez le client.
- **Aucune action technique du commanditaire** (ADR-015) ; il teste sur son **poste Windows** ce qui peut l'être (console « mode poste », ADR-016). Validation réelle Outlook / Microsoft 365 / Gmail / Exchange en phase pilote menée par un tiers.

## Livrables testables
- **Paquet Windows `SignatureManager-win-x64`** (zip transmis directement au commanditaire tant que la CI GitHub ne tourne pas — facturation du compte) : `SignatureManager.exe` (console, ~52 Mo), `SignatureManagerAgent.exe` (agent Outlook classique, ~38 Mo), `COMMENCER ICI.txt`, `Installer l'agent.cmd`, `Installer la console (serveur).cmd`, `Retirer la signature Outlook.cmd`, `Diagnostic agent.cmd`, `LISEZMOI.md` (= `docs/GUIDE_DEMO_WINDOWS.md`).
  - **Mode poste** (double-clic, démonstration) : tableau de bord, modèles (éditeur par blocs : colonnes, conditions, bannière, réseaux sociaux, logo du PC, mode expert), règles (exceptions, périodes, « pour qui »), qui reçoit quoi (« pourquoi »), annuaire (saisie, import avec aperçu, Active Directory), publications (historique, retour arrière, kit passerelle), postes (alertes, fiche, mode strict par groupe), paramètres (dont l'outil « Tester la passerelle »).
  - **Console partagée** (service Windows chez un client, HTTPS, comptes administrateur, enrôlement des agents, sauvegardes) : `docs/GUIDE_INSTALLATION_CLIENT.md`.
  - **Agent** : installé par utilisateur sans droits d'administrateur, démarrage automatique sans fenêtre, verrou de la signature, mode strict (autres signatures masquées, signature remise à l'envoi). **À confirmer sur Outlook 2019** (essai du commanditaire).
- **`sigmgr-gateway-linux-x64.tar.gz`** (passerelle, lot 2, en attente) : exécutable Linux autonome + Dockerfile + unité systemd. Guide : `docs/GUIDE_PASSERELLE.md`. Nécessite un serveur Linux.

## Terminé et testé
| Composant | Tests |
|---|---|
| `SigMgr.Signature.Core` — empreinte, marqueurs, paquets signés ECDSA, activation atomique | 56 |
| `SigMgr.Rendering` — modèle par blocs (colonnes, conditions, bannière, réseaux sociaux), HTML email + texte, validation, mode expert assaini, images du PC | 100 |
| `SigMgr.Rules` — règles tous / groupe / utilisateur, exceptions, périodes, **jours de la semaine**, **la plus précise l'emporte** (personne > groupe > tout le personnel ; campagne pendant ses dates), égalités « À décider », compilation par adresse, explication « pourquoi / pour qui » | voir total |
| `SigMgr.Publishing` — compilation de publication, variantes dédupliquées, calendrier, images embarquées, paquet signé, comparaison de versions | 17 |
| `SigMgr.Server` — API par domaine, stockage atomique, mode poste et **console partagée** (comptes, sessions, anti-CSRF par session, HTTPS, enrôlement et secret par poste, sauvegarde et restauration), annuaire (saisie, import avec aperçu, **synchronisation Active Directory** contre un annuaire simulé), paramètres, règles et publications (historique, retour arrière), éditeur (miniatures, renommage, duplication), **agent Outlook contre la vraie console** (installation, verrou, images, périodes, mode strict par groupe, contrôle à l'envoi, alertes du parc, désinstallation) | 162 (serveur réel), dont **8 contre un OpenLDAP réel** (conteneur, `tools/ldap-test-server.sh`) |
| Console web | **7 parcours Chromium** (`tools/console-e2e.sh`, chacun sur une console neuve) : guide Windows, administration (tableau de bord, paramètres, confirmations, téléphone), console partagée (premier compte, connexion, blocage, enrôlement, sauvegarde), postes (parc, alertes, fiche, mode strict par groupe), éditeur (colonnes, conditions, bannière, réseaux, glisser-déposer), annuaire et Active Directory, règles et publications (exceptions, pourquoi, retour arrière) ; 0 erreur JavaScript |
| Paquet Windows | Construction croisée vérifiée ici ; **test de fumée sur un vrai Windows en CI** (démarrage, console, simulation de passerelle, publication, kit, clé DPAPI, refus anti-CSRF) |
| **Passerelle** `SigMgr.Gateway` — module milter C# pour Postfix : ajout/restauration de la signature, exclusions (S/MIME, PGP, rapports, invitations, auto-réponses), intégrité des pièces jointes, tampon anti-boucle authentifié, fail-open, rechargement à chaud ; **DKIM** (RFC 6376, rotation, rechargement à chaud, message intact si DKIM impossible) ; **jeton de soumission** (T-33) ; signatures temporaires ; images du PC (hébergées ou retirées) ; **signature tapée à la main** et **ancienne signature choisie dans Outlook** remplacées avec prudence | 118 (corpus synthétique, client milter simulé, vérificateur DKIM MimeKit, fuzzing MIME : 2 000 messages malformés, imbrication 5 000 niveaux) |
| **Passerelle + Postfix 3.8.6 réel** (`tools/gateway-e2e.sh`, en CI) | 23/23 : signature, restauration, pièce jointe et S/MIME intacts, **DKIM vérifié par dkimpy** (y compris lignes de 997 à 5 000 caractères), refus sans jeton, jeton jamais délivré, passerelle arrêtée / bloquée → messages délivrés, 300 messages signés ; p50 1,7 ms / p99 5,4 ms avec DKIM |
| **Image conteneur construite depuis le paquet** (`tools/gateway-container.sh`, en CI) | 28/28 : configuration fermée par défaut (5 refus dont relais ouvert et injection), compte de service, import, jeton, DKIM créé au démarrage, domaine étranger refusé, relance automatique du module, persistance, sonde de santé, arrêt propre, 2e instance avec secrets partagés |

**Total : 671 tests automatisés (dont 8 contre OpenLDAP) + 17 parcours Chromium (dont « signature interne / externe », « Destinataires en cartes » (frise, à décider, jours de la semaine, avertissement), « Mes coordonnées » (correction depuis le PC, personne hors annuaire), « Noël repris le lendemain puis envoyé », « logo remplacé », « plusieurs anciens logos puis toutes les images », « deux collègues », « signature d'une personne et PC en retard », et le parcours complet « communication puis technicien ») + 51 vérifications de bout en bout (Postfix, image), 0 échec ; aucun paquet vulnérable connu.**

Démonstration : page « Essais de la passerelle » (dix messages réels avant / après, capturés le 18/11 à travers Postfix + passerelle) publiée pour le commanditaire.

## Limites connues
- Sur le poste, la signature ne peut pas être rendue impossible à effacer pendant l'écriture (aucun outil ne le peut dans Outlook) : en mode strict, l'agent empêche d'en choisir une autre et la **remet à l'envoi** (Outlook classique du poste, agent en marche) ; pour le téléphone et le web, c'est la passerelle. Contrôle à l'envoi et repère `_MailAutoSig` **à confirmer sur Outlook 2019**.
- Mode poste = démonstration : un seul utilisateur, pas d'authentification. La **console partagée** (lot 1) apporte comptes, HTTPS et sauvegardes ; non encore exécutée sur un vrai Windows (service, certificat, pare-feu : 🟡, `docs/chantiers/console-partagee.md`). Restauration sur une autre machine non prévue (Q-L1-03) ; un seul rôle administrateur (Q-L1-01).
- Active Directory : testé contre OpenLDAP uniquement ; chemins propres à Windows (Kerberos, validation du certificat par le système) compilés mais non exécutés (🟡, `docs/chantiers/annuaire-ad.md`).
- La CI GitHub ne tourne plus (facturation du compte) : tous les tests sont passés en local à chaque fusion ; les étapes Windows de la CI (service, agent installé) n'ont jamais été exécutées.
- Exécutable Windows **non signé** (avertissement SmartScreen) — dépend du certificat (Q-I07).
- Éditeur : pas de colonnes imbriquées (3 au plus), conditions « et » seulement, pas d'annulation générale (Ctrl+Z) ; glisser-déposer non testé dans Firefox.
- Images choisies sur le PC : intégrées par Outlook classique (**à confirmer sur Outlook 2019**, guide étape 7) ; la passerelle les retire si aucune adresse d'hébergement n'est configurée (`SIGMGR_ASSET_BASE_URL`) — intégration directe dans le message (CID) à étudier. Formats PNG, JPG, GIF (pas de SVG, mal affiché par les messageries).
- La passerelle n'est pas encore raccordée à une vraie messagerie (Microsoft 365, Google, Exchange) : les étapes plateforme du guide sont **à valider en pilote** ; pour Google, l'ajout de l'en-tête de jeton est à confirmer (Q-I19).
- Passerelle : pas encore d'endurance 72 h, de bascule HA réelle, ni de corpus de messages réels ; unité systemd non testée. Module arrêté ⇒ quelques secondes sans signature et sans contrôle du jeton (R-22, R-23 ; relance en 2 s).

## Prochaines étapes proposées
1. **Essai du commanditaire** sur son PC (Outlook 2019) avec le paquet du lot 1 : parcours `docs/GUIDE_DEMO_WINDOWS.md` (9 étapes), dont l'agent installé et le contrôle à l'envoi (diagnostic à transmettre en cas de souci).
2. **Pilote du lot 1** chez un premier client : console partagée sur un serveur Windows, Active Directory, quelques PC pilotes (`docs/GUIDE_INSTALLATION_CLIENT.md`) ; lever les faits 🟡 des rapports `docs/chantiers/*.md`.
3. Réponses aux questions du lot 1 (`docs/QUESTIONS.md`, Q-L1-01 à Q-L1-16) ; signature Authenticode des exécutables (Q-I07) avant toute diffusion.
4. Rétablir la CI GitHub (facturation) pour réexécuter les tests Windows (service, agent installé, contrôle à l'envoi).
5. **Lot 2 — passerelle** (téléphones, webmail) : endurance, contrôle d'autorisation « fermé » (R-23), images intégrées (CID), raccordement pilote à Microsoft 365 ou Google.
