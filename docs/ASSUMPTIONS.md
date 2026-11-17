# Hypothèses de travail

Une hypothèse n'est **pas** un fait. Statuts : `OUVERTE` · `VALIDÉE` · `INVALIDÉE` (remplacée).
Révision du 2026-11-17 : réorientation multi-plateforme (ADR-010).

| ID | Hypothèse | Impact si fausse | Validation | Statut |
|---|---|---|---|---|
| H-001 | Nom de travail « Signature Manager », préfixe technique `SigMgr`. | Renommage (faible avant phase 2). | Q-N01 | OUVERTE |
| H-002 | Console en français d'abord, traduisible. | Faible. | Q-N02 | OUVERTE |
| H-003 | Une installation = une organisation cliente ; plusieurs domaines de messagerie et plusieurs sources d'annuaire possibles. Pas de multi-locataires (pas de SaaS) en V1. | Moyen si SaaS demandé plus tard (isolation à concevoir). | Arbitrage 2026-11-17 | OUVERTE |
| H-004 | ~~Serveur central sur Windows Server joint au domaine.~~ Remplacée : serveur central et passerelle livrés **d'abord en conteneurs Linux**, serveur central aussi installable comme service Windows. | — | ADR-007 révisé | INVALIDÉE → remplacée |
| H-005 | Le serveur central peut ne pas avoir d'accès Internet sortant **sauf** vers les API des plateformes utilisées (Graph, API Google) ; la passerelle doit être joignable depuis Internet pour Microsoft 365 et Google Workspace. | Moyen (architecture réseau du client). | Q-I12 | OUVERTE |
| H-006 | Par défaut, la signature est imposée par la passerelle sur les messages ayant **au moins un destinataire externe** ; les messages internes ne sont routés vers la passerelle que si le client le choisit. | Moyen (charge, règles de routage). | Q-I02 | OUVERTE |
| H-007 | « Envoyer en tant que » : signature de la boîte expéditrice (`From`). « De la part de » : signature de la boîte `From`. | Règle métier. | Q-I03 | OUVERTE |
| H-008 | S/MIME, PGP/MIME, IRM/messages chiffrés : jamais modifiés, comptabilisés. Pas de mode fail-closed par défaut. | — | Cahier §11, §68 | OUVERTE |
| H-009 | Invitations calendrier, NDR, accusés, réponses automatiques : non modifiés en V1. | Moyen (demande métier possible). | Q-I04 | OUVERTE |
| H-010 | ~~Agent non installé sur Edge Transport.~~ Sans objet depuis l'abandon de l'agent Exchange. | — | ADR-010 | INVALIDÉE (sans objet) |
| H-011 | Volumétrie cible : 5 000 boîtes par installation, pic 20 messages/s, médiane < 100 Ko, 2 instances de passerelle. | Moyen. | Q-N03 | OUVERTE |
| H-012 | Licence produit propriétaire ; seules les licences catégorie A sont intégrées tant que Q-I01 n'est pas tranchée. | Élevé si copyleft retenu. | Q-I01 | OUVERTE |
| H-013 | New Outlook est couvert **pour Microsoft 365** (via complément) mais pas pour Exchange on-premise (non supporté par Microsoft). | Moyen. | POC C2 | OUVERTE |
| H-014 | Les DLL Exchange propriétaires ne sont plus nécessaires en V1 (plus d'agent de transport). | — | ADR-010 | OUVERTE |
| H-015 | Rétention par défaut : audit 1 an, journaux techniques de la passerelle 30 jours, sans contenu de mail. | Faible. | Q-N04 | OUVERTE |
| H-016 | Le contenu de la signature dépend de données connues à la publication (annuaire) et de critères connus à l'envoi (interne/externe, nouveau/réponse, date). | Élevé si des règles doivent dépendre du contenu du message (exclu). | Q-I04 | OUVERTE |
| H-017 | Le client sait router son courrier sortant vers un smart host / service externe (Microsoft 365 : connecteurs ; Google : routage ; Exchange : connecteur d'envoi ; MTA : relayhost). Une plateforme qui ne le permet pas est « non supportée ». | Élevé pour certaines messageries hébergées grand public. | POC G2–G5 | OUVERTE |
| H-018 | La passerelle repose sur un MTA open source éprouvé ; nous n'écrivons que le module de signature. | Élevé si aucun MTA ne convient (licence ou fail-open). | ADR-011 | OUVERTE |
