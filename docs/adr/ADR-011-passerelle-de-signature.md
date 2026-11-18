# ADR-011 — Passerelle de signature : Postfix + module « milter » maison

- **Statut** : **Accepté** (2026-11-17) — POC G1 concluant sur les critères absolus testables localement ; endurance, HA et messages réels restent à valider (voir `docs/research/POC_G1_RESULTATS.md`)
- **Date** : 2026-11-17
- **Liens** : ADR-010, ADR-004, ADR-005, ADR-006 ; `docs/research/research-gateway.raw.md` ; `THREAT_MODEL.md` T-25 → T-32

## Contexte

La passerelle reçoit le courrier sortant routé par la plateforme (Microsoft 365, Google Workspace, Exchange, MTA), vérifie/ajoute/restaure la signature, puis renvoie le message. Elle est **sur le chemin du mail** : une erreur de notre code ne doit jamais bloquer un message. Le cahier interdit de réimplémenter inutilement des composants standardisés complexes : on ne réécrit pas un MTA (files, nouvelles tentatives, TLS, limites).

## Faits vérifiés (source : miroir source Postfix v3.11.7, à revérifier sur postfix.org)

- Postfix supporte les **milters** (protocole Sendmail 8.14) : un milter peut **remplacer le corps** du message (en une fois, en fin de message) et ajouter/modifier des en-têtes.
- `milter_default_action` accepte `accept` : « Proceed as if the mail filter was not present ». Les erreurs de communication et **les dépassements de délai** déclenchent cette action. ⇒ **fail-open natif**.
- **Piège** : la valeur par défaut est `tempfail` jusqu'à Postfix 3.10 et **`shutdown` à partir de 3.11** ; la documentation MILTER_README n'est pas à jour. ⇒ `accept` doit être **configuré explicitement**, et vérifié par le diagnostic d'installation.
- Délais par défaut : connexion 30 s, commande 30 s, contenu 300 s ; réglables, et surchargeables par milter.
- Un filtre « après file » (`content_filter`) **n'est pas fail-open** : si le filtre est indisponible, le courrier est différé. Écarté.
- Licence Postfix : double licence **EPL-2.0 / IPL-1.0** au choix du destinataire. Redistribuer des binaires non modifiés impose : mise à disposition des sources + mention indiquant comment les obtenir, conservation des notices, et (EPL §4) engagement de défense/indemnisation des contributeurs par un distributeur commercial. Un programme séparé communiquant par la socket milter n'est pas une œuvre dérivée (lecture argumentée, **à valider juridiquement**).
- Bibliothèques milter : `libmilter` (licence Sendmail : redistributions « freeware / open source » — gênant pour un produit propriétaire), `pymilter` (GPL), bibliothèque .NET existante sous **EUPL-1.2** (copyleft) ; aucune bibliothèque .NET permissive et maintenue. Go : `emersion/go-milter` (BSD-2-Clause). Pas de spécification officielle du protocole ; spécification non officielle publique (Vierling, « The Sendmail Milter Protocol, version 2 » + extensions v6) ; Postfix lui-même est une implémentation indépendante.
- MimeKit (MIT, 5.0.0) : pas de garantie officielle d'aller-retour octet pour octet ; fin de ligne par défaut LF sous Linux (forcer CRLF).

## Options

| Option | Fail-open | Robustesse MTA | Licences | Partage du code de signature avec les connecteurs | Avis |
|---|---|---|---|---|---|
| **A. Postfix + milter écrit en C#** (protocole implémenté par nous, ~quelques centaines de lignes, testé massivement) | Natif (`accept`) | Postfix | Postfix EPL/IPL (programme séparé) ; notre code propriétaire | **Oui** (`SigMgr.Signature.Core`) | **Proposé** |
| B. Postfix + milter en Go (`emersion/go-milter`, BSD-2) | Natif | Postfix | Permissives | **Non** : logique d'insertion/empreinte à dupliquer en Go ⇒ risque de divergence avec les connecteurs | Repli si A échoue |
| C. Serveur SMTP maison en .NET (SmtpServer MIT) + file maison | À construire | **À construire** (files, reprises, TLS) | MIT | Oui | Rejeté : réimplémente un MTA |
| D. Haraka (Node.js, MIT) + plugin | Plugin à rendre fail-open | Bonne | MIT | Non (JavaScript) | Rejeté : second langage serveur, duplication |
| E. Postfix + `content_filter` après file | **Non** (différé si filtre KO) | Postfix | — | Oui | Rejeté |

## Décision (proposée)

**Option A.** Une instance de passerelle = un conteneur contenant Postfix (non modifié, paquet de distribution) + le service `SigMgr.Gateway` (C#, .NET 10) exposant un milter sur socket locale.

Règles de conception du module :
1. **Ne rien modifier en cas de doute** : toute exception, tout dépassement du budget temps interne (ex. 2 s, inférieur aux délais Postfix), tout message non reconnu ⇒ réponse « continuer sans modification ». Les délais Postfix + `default_action=accept` couvrent le cas où le module lui-même ne répond plus.
2. **Construire le corps complet avant d'envoyer la moindre requête de remplacement** (le remplacement de corps ne peut pas être mélangé à d'autres requêtes ; comportement en cas d'interruption à mi-envoi à tester).
3. **Ne toucher qu'aux parties texte/HTML concernées** ; vérifier après re-sérialisation que toutes les autres parties (pièces jointes, images, signatures) sont **identiques octet pour octet** à l'original ; sinon, ne pas modifier. CRLF forcé.
4. **Messages exclus** sans analyse approfondie : `multipart/signed`, `application/pkcs7-mime`, PGP/MIME, `multipart/report`, `text/calendar`, réponses automatiques (en-têtes `Auto-Submitted`), taille au-delà du seuil.
5. **Anti-boucle** : en-tête de traitement contenant une valeur authentifiée (HMAC avec un secret propre aux instances de passerelle, jamais distribué aux postes) ; tout en-tête de ce type arrivant de l'extérieur est supprimé.
6. **Aucun appel réseau** pendant le traitement : la configuration vient du paquet signé local (ADR-006).
7. Journal minimal sans contenu (identifiant, règle, version, décision, durée, erreur).

Configuration Postfix livrée et vérifiée par le diagnostic :
- `milter_default_action = accept` (et surcharge par milter) ;
- `smtpd_milters` pointant vers le module ; délais réduits et documentés ;
- **pas de relais ouvert** : acceptation limitée aux émetteurs autorisés (plages des plateformes du client, TLS, éventuellement certificat client) ;
- relais sortant vers la plateforme (retour, pour signature DKIM par la plateforme) ou remise directe avec signature DKIM par le module (MimeKit `DkimSigner`, MIT) selon le mode choisi (Q-I14).

## Conséquences

- Le protocole milter est implémenté par nous à partir de la spécification publique non officielle et de l'observation du comportement de Postfix (interopérabilité) ; tests contre Postfix réel en CI (conteneur).
- Distribution de Postfix dans nos images : fournir l'offre de sources et les notices EPL/IPL ; inscrire Postfix au registre (catégorie B « programme séparé non modifié ») ; validation juridique avant release.
- HA : ≥ 2 instances derrière les mécanismes de la plateforme (plusieurs smart hosts / plusieurs enregistrements DNS) ; supervision de la file Postfix et du taux de fail-open.

## Conditions de révision

POC G1 : si l'implémentation du protocole en C# s'avère fragile (tests de conformité, interruptions), basculer sur l'option B en isolant la logique de signature dans un format partagé (paquet compilé contenant déjà le HTML à insérer et les empreintes) pour limiter la duplication.

## Mise en œuvre et résultats (2026-11-17)

- Implémentation : `src/gateway/SigMgr.Gateway.Core` (politique, application de la signature, protocole milter en C#) et `src/gateway/SigMgr.Gateway` (hôte : `run`, `import`). Dépendance : **MimeKit.Core 5.0.0** (MIT, sans dépendance pour .NET 10).
- Interopérabilité vérifiée avec **Postfix 3.8.6 réel** (`tools/gateway-e2e.sh`, exécuté en CI) : 11/11 vérifications, dont passerelle arrêtée et passerelle bloquée → messages délivrés inchangés.
- Traitement mesuré dans la passerelle : p50 0,97 ms, p95 1,51 ms, p99 3,12 ms (machine unique, indicatif).
- Constat : un **redémarrage du module** laisse passer des messages non signés pendant quelques secondes (fail-open voulu). Risque R-22, mesures : rechargement à chaud de la politique (fait), activation par socket ou bascule HA pour les mises à jour (à faire).
- Le tampon `X-SigMgr-Processed` est apposé même en cas d'échec du traitement, pour éviter les boucles de routage (Microsoft 365).

## Compléments (2026-11-17, soir) — DKIM, jeton de soumission, paquet

- **DKIM** : la signature est **implémentée directement d'après la RFC 6376** (rsa-sha256, relaxed/relaxed) sur le RSA natif de .NET, et non avec `DkimSigner` de MimeKit : mesure 0,65 ms contre 9,8 ms par signature (BouncyCastle), et BouncyCastle sort des dépendances livrées. Contrôle par **deux vérificateurs indépendants** (MimeKit en tests unitaires, dkimpy après passage dans Postfix). En-tête inséré **en tête** (`SMFIR_INSHEADER`, RFC 6376 §5.6), replié à 78 colonnes, `From` sur-signé. Si la signature est impossible pour un domaine qui l'attend : message **intact** (sa signature amont reste valide). Clés par domaine et par instance, rotation par clé « en attente » puis activation, rechargement à chaud.
- **Jeton de soumission** (T-33) : les plages IP de Microsoft 365 et de Google étant partagées, la passerelle exige par défaut un en-tête secret ajouté par la règle de la plateforme ; refus `550 5.7.1` sinon (`SMFIR_REPLYCODE`, vérifié avec Postfix 3.8.6 : `milter-reject`). C'est le **seul** cas où la passerelle refuse un message : l'autorisation de relais n'est pas soumise au fail-open, le traitement de signature l'est.
- **Paquet** : exécutable Linux autonome (fichier unique, runtime .NET inclus) + `deploy/gateway` (Dockerfile, configuration Postfix fermée par défaut et validée, compte de service, relance automatique du module, sonde de santé, secrets Docker pour la HA, unité systemd pour un Postfix existant). L'image est **construite chez le client** : l'éditeur ne redistribue ni Ubuntu ni Postfix (Q-I20, **décision du commanditaire le 2026-11-18**), ce qui lève la conséquence « offre de sources » ci-dessus tant qu'aucune image prête n'est distribuée.
- Le contrôle d'origine repose sur trois filtres cumulatifs : réseaux autorisés (Postfix), domaines expéditeurs (Postfix), jeton (module). Pendant un arrêt du module, seuls les deux premiers s'appliquent (R-23).
