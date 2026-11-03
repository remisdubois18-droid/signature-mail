# Questions au commanditaire

- **Date** : 2026-11-03
- Chaque question indique ma recommandation. Sans réponse à une question IMPORTANTE ou NON BLOQUANTE, l'hypothèse indiquée s'applique (`docs/ASSUMPTIONS.md`).

## BLOQUANT

**Q-B01 — Note de cadrage V3 absente.**
Elle n'est ni dans le dépôt ni dans les pièces jointes de la session. L'audit actuel porte uniquement sur le cahier des charges.
→ Merci de la déposer (par exemple dans `docs/reference/`) ou de la joindre. Je l'auditerai ligne à ligne et compléterai `docs/AUDIT_CADRAGE.md`.

**Q-B02 — Laboratoire Exchange et moyen d'y exécuter du code.**
Je travaille dans un conteneur Linux sans Windows ni Exchange. Les POC 2, 3, 4 et 5 sont donc impossibles ici.
- Disposez-vous d'une infrastructure de labo (Hyper-V, VMware, cloud) avec licences Windows Server et Exchange ?
- Avez-vous légalement les médias d'Exchange 2013 CU23, 2016 CU23, 2019 CU15 et SE ? Pour 2013, les médias peuvent être difficiles à obtenir aujourd'hui.
- Comment le code produit ici sera-t-il exécuté au labo ?
  - Option 1 (recommandée) : un runner GitHub Actions auto-hébergé, sous Windows, dans le labo.
  - Option 2 : vous exécutez des scripts fournis et me renvoyez les rapports.

Rappel : SE ne peut pas coexister avec Exchange 2013. Il faut donc **au moins deux forêts AD** : labo A pour 2013 (+2016), labo B pour 2019 + SE.

**Q-B03 — Assemblies Exchange de référence pour compiler l'agent.**
`Microsoft.Exchange.Data.Transport.dll` et `Microsoft.Exchange.Data.Common.dll` sont propriétaires Microsoft. Elles ne sont pas redistribuables et aucun paquet officiel ne les fournit. Les paquets NuGet non officiels qui les republient sont exclus.
→ Pouvez-vous les copier depuis vos serveurs Exchange sous licence (une copie par génération) vers un emplacement de build privé (runner du labo), hors Git ?

## IMPORTANT

**Q-I01 — Licence du produit.** Propriétaire commerciale, open source permissive ou copyleft ?
→ Recommandation : **propriétaire** (ADR-009). Ce choix ne change rien pour Set-OutlookSignatures : son intégration est exclue dans tous les cas à cause de sa DLL propriétaire obligatoire.

**Q-I02 — Périmètre de l'enforcement.** Faut-il forcer la signature uniquement pour les messages ayant au moins un destinataire externe, ou aussi pour les messages internes ?
→ Hypothèse H-006 : externe uniquement. Un message mixte (internes + externes) reçoit la signature pour tous ses destinataires.

**Q-I03 — Send As / Send on behalf.** Quelle signature appliquer quand Jean envoie depuis la boîte partagée « RH » ?
- (a) Signature de la boîte RH (H-007).
- (b) Signature de Jean.
- (c) Signature combinée, par exemple « Jean Dupont — pour le Service RH ».

Le choix peut-il différer entre Send As et Send on behalf ?

**Q-I04 — Comportements de messagerie.**
- (a) Quand l'utilisateur a supprimé la signature dans une réponse, faut-il la réinsérer sous sa réponse ? C'est mon choix par défaut, mais il repose sur une heuristique imparfaite selon le client. L'alternative est de l'ajouter en fin de message, sous l'historique.
- (b) Faut-il une signature courte pour les réponses et transferts ?
- (c) Les invitations de calendrier doivent-elles recevoir la signature ? Par défaut, non en V1 (H-009).

**Q-I05 — Base de données.** Vos clients cibles ont-ils plutôt SQL Server (avec des DBA et une sauvegarde déjà en place) ou acceptent-ils PostgreSQL ?
→ Je recommande **un seul moteur qualifié en V1** (ADR-003). PostgreSQL reste le choix par défaut, mais je passerais à SQL Server si votre panel de clients est majoritairement équipé.

**Q-I06 — Hébergement du serveur central.** Le serveur central peut-il être hébergé sur un Windows Server joint au domaine, en service natif sans conteneur ?
→ Recommandation : oui (ADR-007). Y a-t-il une exigence Linux ou conteneurs chez certains clients ?

**Q-I07 — Certificat de signature de code (Authenticode).**
Il est requis pour l'agent, le connecteur, les MSI et les scripts PowerShell. Qui le fournit ?
- Une autorité publique (certificat OV ou EV : coût annuel, stockage matériel imposé).
- Un service de signature managé.
- La PKI interne de chaque client (cas plus rare pour un éditeur).

**Q-I08 — Images.** Est-il acceptable, chez vos clients, d'exposer sur Internet un point HTTPS public servant les images de signature (DMZ ou reverse proxy) ?
→ Sinon, mode « images embarquées » uniquement. Je recommande de rendre le mode configurable et de mettre par défaut les images embarquées côté Outlook (à confirmer au POC).

**Q-I09 — Ordre des POC : Exchange 2013 d'abord ?**
- Pour : c'est la version la plus contrainte.
- Contre : elle est hors support depuis 2023, sur un OS hors support, non coexistante avec SE et ses médias sont difficiles à obtenir. L'API d'agent est la même sur toute la lignée 15.x.

→ Avez-vous des clients 2013 réels et prioritaires ? Si non, je recommande de commencer par **2019 CU15 / SE**, puis de descendre vers 2016 et 2013.

**Q-I10 — Multi-forêts / multi-organisations.** Une installation doit-elle gérer plusieurs forêts AD ou organisations Exchange ?
→ Hypothèse H-003 : non en V1.

**Q-I11 — Outillage MSI (WiX).** WiX est la seule chaîne MSI complète et maintenue identifiée. Elle est sous MS-RL et, depuis la v6, demande des « Open Source Maintenance Fee » aux utilisateurs générant du revenu. La v7 bloque le build tant que l'EULA n'est pas acceptée.
→ Acceptez-vous ce coût récurrent ? C'est ma recommandation, plutôt qu'une version ancienne non maintenue.

## NON BLOQUANT

**Q-N01 — Nom du produit.** Nom de travail : « Signature Manager », préfixe `SigMgr` (H-001).

**Q-N02 — Langue de l'interface.** Français d'abord, traduisible (H-002).

**Q-N03 — Seuils de performance.** Les seuils proposés sont dans `docs/POC_PLAN.md`, par exemple une latence ajoutée de p95 < 50 ms pour un message < 1 Mo. Ce sont des propositions de travail ; je redemanderai validation s'ils doivent devenir contractuels. Volumétrie supposée : H-011.

**Q-N04 — Rétention par défaut.** Audit 1 an, journaux techniques de l'agent 30 jours (H-015). Le DPO a-t-il des exigences particulières ?

**Q-N05 — Double validation des publications.** Faut-il un workflow de validation dès la V1 ? Il réduit le risque d'une publication malveillante ou erronée. Par défaut : V1.x.

**Q-N06 — Edge Transport.** L'agent n'est pas installé sur les serveurs Edge (H-010). Un client impose-t-il le contraire ?

**Q-N07 — Accès réseau de l'environnement de développement.** learn.microsoft.com, support.microsoft.com et techcommunity.microsoft.com ne sont pas joignables depuis cet environnement. Les vérifications sont passées par les dépôts sources publics de la documentation Microsoft. Autoriser ces domaines dans les paramètres réseau de l'environnement permettrait de relire les pages exactes. C'est souhaitable avant toute décision contractuelle.
