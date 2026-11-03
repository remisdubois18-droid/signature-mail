# ADR-005 — Configuration compilée : le moteur de règles reste sur le serveur central

- **Statut** : Proposé
- **Date** : 2026-11-03
- **Liens** : cahier §6, §9, §16 ; ADR-004 ; ADR-006 ; H-016

## Contexte

Le cahier exige à la fois :
- que le même ensemble de règles produise le même résultat quel que soit le connecteur (§16) ;
- que l'agent Exchange reste « extrêmement petit » (§9), sans appel réseau ;
- que l'agent tourne sous .NET Framework (imposé par Exchange), alors que le serveur tournera sous .NET moderne.

Embarquer le moteur de templates **et** le moteur de règles dans l'agent contredit §9 et oblige à maintenir deux runtimes cohérents.

## Options

### A — Moteurs embarqués dans chaque connecteur
- Avantages : paquet léger (modèles + règles + annuaire).
- Inconvénients : logique lourde dans le pipeline de transport ; annuaire complet (données personnelles) sur chaque Exchange **et** chaque poste ; risque de divergence entre implémentations ; surface de bug dans Exchange.

### B — Compilation centrale, évaluation minimale côté connecteurs (proposée)
Le serveur central évalue toutes les conditions connues à la publication (profil AD, groupes, service, boîte, alias, exceptions, campagnes datées) et produit, **par adresse d'expédition**, une petite table de décision ne dépendant plus que de critères connus à l'envoi :
- portée destinataires (interne / externe / mixte),
- type (nouveau / réponse-transfert),
- fenêtre de dates (campagnes),

chaque entrée pointant vers une **variante pré-rendue** (HTML + texte + empreinte canonique).

- Avantages : agent sans moteur de templates ni de règles ; déterminisme garanti (une seule implémentation du moteur) ; le code d'évaluation résiduel (quelques prédicats) est partagé via une bibliothèque `netstandard2.0` commune au serveur, à l'agent et au connecteur ; tests massifs concentrés sur le serveur.
- Inconvénients : paquet plus volumineux (estimation : 5 000 adresses × 2–4 variantes × ~4 Ko ≈ 40–80 Mo non compressé, à mesurer) ; toute modification AD impose une recompilation/publication (incrémentale).
- Risques : taille et temps de chargement du paquet dans l'agent → mesurés en POC 6/POC 4 ; mitigation : déduplication des variantes identiques, compression, chargement paresseux indexé.

### C — Pré-rendu complet par message type
Trop de combinaisons, rejeté.

## Décision (proposée)

Option B.

- **Agent Exchange** : reçoit le paquet complet de l'organisation (toutes les adresses), car il doit traiter tout expéditeur.
- **Connecteur Outlook** : reçoit **uniquement** la tranche concernant l'utilisateur authentifié (ses adresses, ses boîtes partagées autorisées) — minimisation RGPD : un poste ne détient jamais l'annuaire.
- **OWA** : le serveur pousse directement la variante « nouveau » / « réponse » par boîte via l'adaptateur OWA.

## Conséquences

- Le moteur de règles et le moteur de templates sont des bibliothèques serveur pures (`Input Context → Decision`), testables sans Exchange.
- La bibliothèque partagée `SigMgr.Signature.Core` (`netstandard2.0`) contient : modèle du paquet, vérification de signature, canonicalisation/empreinte (ADR-004), évaluation des prédicats résiduels. C'est le **seul** code métier partagé avec l'agent.
- Les campagnes datées sont évaluées avec l'horloge de l'agent (UTC) ; dérive d'horloge documentée.

## Sources

Cahier des charges §6, §9, §16, §24.
