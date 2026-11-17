# POC G1 — Passerelle locale : résultats

- **Date** : 2026-11-17
- **Environnement** : conteneur Linux (Ubuntu 24.04), **Postfix 3.8.6** réel, passerelle `SigMgr.Gateway` (.NET 10), faux serveur destinataire SMTP. Tout sur une seule machine.
- **Reproductible** : `tools/gateway-e2e.sh` (exécuté aussi en CI à chaque modification : job « Passerelle — test de bout en bout avec Postfix »).
- **Chaîne testée** : console → publication signée → import du paquet dans la passerelle (vérification de signature) → Postfix (milter) → passerelle → Postfix (relais) → destinataire.

## Résultats fonctionnels (Postfix réel)

| Vérification | Résultat |
|---|---|
| Nouveau message HTML signé (marqueurs présents) | OK |
| Tampon de traitement authentifié présent | OK |
| Versions texte et HTML signées | OK |
| Signature modifiée par l'utilisateur restaurée (une seule signature) | OK |
| Pièce jointe de 50 Ko identique octet pour octet | OK |
| S/MIME signé : corps transmis sans aucune modification | OK |
| Expéditeur non géré : message inchangé | OK |
| Faux tampon ajouté par l'expéditeur : ignoré, signature imposée | OK |
| **Passerelle arrêtée** : message délivré, inchangé (`milter_default_action = accept`) | OK |
| **Passerelle bloquée** (connexion acceptée, aucune réponse) : message délivré inchangé après le délai milter (3 s configurées, 3,0 s observées) | OK |
| Charge : 300 messages, 6 connexions parallèles, **300 signés** | OK |

Tests automatisés complémentaires (sans Postfix) : 39 tests de la passerelle, dont un corpus synthétique (réponses Outlook et Gmail, texte brut cité, multipart/related avec image en ligne, base64, quoted-printable, us-ascii 7 bits, invitations, rapports de remise, S/MIME, PGP, entrées malformées) et un client milter simulé (exception, dépassement de budget, très gros corps, trames invalides, abandon, plusieurs messages par connexion).

## Mesures (indicatives : une seule machine, conteneur partagé)

| Mesure | Valeur | Seuil proposé (POC_PLAN) |
|---|---|---|
| Temps de traitement dans la passerelle, p50 | 0,97 ms | < 20 ms |
| p95 | 1,51 ms | < 100 ms |
| p99 | 3,12 ms | < 300 ms |
| Maximum | 6,65 ms | — |
| Débit de bout en bout (Postfix + passerelle + destinataire Python) | 112 messages/s | ≥ 50 messages/s par instance |

Les messages font ~3,5 Ko de HTML. Le débit est limité par le banc (destinataire Python, une seule machine), pas par la passerelle.

## Écarts au plan et points restant ouverts

| Point du POC G1 | État |
|---|---|
| Corpus de messages **réels** (Outlook, Gmail, mobiles) | **Non fait** : corpus synthétique seulement (Q-I13 / phase pilote) |
| Endurance 72 h, dérive mémoire | Non fait |
| ≥ 1 000 exceptions injectées | Fait sous forme de tests unitaires (exception, blocage) ; pas en volume |
| Haute disponibilité (2 instances, arrêt sous charge) | Non fait |
| Interruption de la passerelle au milieu d'un remplacement de corps | Non testé explicitement (couvert par le délai milter + action par défaut) |

## Constat important : redémarrage du module = fenêtre sans signature

Lors du premier essai, des messages envoyés pendant le redémarrage du module ont été délivrés **sans signature** : Postfix a obtenu « Connection refused » et a appliqué `accept`, comme prévu. C'est le comportement voulu (aucun message bloqué), mais cela veut dire qu'**un redémarrage ou une mise à jour du module laisse passer des messages non signés** pendant quelques secondes.

Mesures prévues (risque **R-22**) :
- rechargement de la politique **à chaud**, sans redémarrage : déjà en place ;
- pour les mises à jour, socket gardé ouvert par le gestionnaire de services (activation par socket systemd), ou bascule d'instance en HA ;
- taux de « fail-open » supervisé et alerté.

## Conclusion

Pour les critères **absolus** testables localement, la décision est **GO** :
- 0 message perdu ;
- fail-open dans tous les cas de panne testés ;
- pièces jointes intactes ;
- S/MIME jamais modifié ;
- 0 doublon.

ADR-011 passe donc à « Accepté » pour la suite des travaux. Les points ouverts ci-dessus restent à faire avant toute mise en production. Ils seront traités en endurance et en HA, puis complétés par la phase pilote pour les messages réels.
