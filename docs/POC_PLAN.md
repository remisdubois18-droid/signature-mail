# Plan des POC et critères GO / NO-GO

> **Révisé le 2026-11-17** après réorientation multi-plateforme (ADR-010). Le plan Exchange-centré du 2026-11-03 est conservé dans l'historique Git.
> Les seuils chiffrés sont des **propositions** (Q-N03) : contractuels seulement après validation explicite.

## Principes

1. Le risque le plus structurant passe en premier : **la passerelle sur le chemin du mail** (fail-open, robustesse MIME, HA, anti-boucle, DKIM).
2. Un POC produit des mesures, pas une impression ; chacun a protocole, métriques, seuils, décision.
3. Aucune plateforme n'est déclarée compatible sans test réel sur un environnement identifié (`COMPATIBILITY.md`).
4. Ce qui peut être fait sans environnement de test externe est fait tout de suite : POC 1, POC 6, POC G1 (passerelle en local).

## Vue d'ensemble

| ID | POC | Dépend de | Faisable sans tenant/labo externe ? | Risque levé |
|---|---|---|---|---|
| POC 1 | Génération : profil → modèle → HTML + texte | — | **Oui** | Rendu email-safe, déterminisme |
| POC 6 | Paquet signé, activation atomique, rejet | — | **Oui** | Intégrité, rollback, anti-rejeu |
| POC G1 | Passerelle locale : MTA + module signature, fail-open, MIME | POC 1, POC 6 | **Oui** (MTA de test en conteneur) | **Faisabilité et robustesse du blocage** |
| POC G2 | Passerelle + Microsoft 365 (connecteurs sortant/entrant, anti-boucle, DKIM) | POC G1, tenant M365 de test | Non | Intégration M365 |
| POC G3 | Passerelle + Google Workspace (routage sortant, retour, DKIM) | POC G1, domaine Workspace de test | Non | Intégration Google |
| POC G4 | Passerelle + Exchange on-premise (connecteur d'envoi via smart host) | POC G1, labo Exchange | Non | Intégration Exchange |
| POC G5 | Passerelle + MTA générique (Postfix/Zimbra en relayhost) | POC G1 | **Oui** (Postfix) / Zimbra : labo | Intégration SMTP générique |
| POC C1 | Remplissage Google : API Gmail (compte de service), réécriture périodique | tenant Google | Non | Visibilité + « verrou » Gmail |
| POC C2 | Remplissage Microsoft 365 : complément Outlook événementiel + paramètres de boîte | tenant M365 | Non | Visibilité OWA / New Outlook / mobile |
| POC C3 | Remplissage Outlook classique : agent poste (fichiers de signature) | poste Windows + compte M365/Exchange | Non | Visibilité Outlook classique |
| POC C4 | Remplissage Exchange on-premise : signature OWA | labo Exchange | Non | Visibilité OWA on-premise |
| POC E2E | Test d'acceptation métier par plateforme | G2–G5 + C1–C4 | Non | Le produit tient sa promesse |

## POC 1 — Génération
Inchangé (cf. historique) : modèle par blocs + profil normalisé → HTML conservateur + texte brut ; golden files ; liste blanche ; échappement des attributs d'annuaire ; déterminisme ; 5 000 profils × 3 variantes < 30 s (proposé).

## POC 6 — Paquet signé
Inchangé : paquets corrompus / tronqués / non signés / clé inconnue / version inférieure / autre installation → 100 % rejetés ; aucun état intermédiaire visible ; dernière version valide conservée.

## POC G1 — Passerelle locale (prioritaire)

**Objectif.** Démontrer qu'un MTA éprouvé associé à notre module de signature peut vérifier/ajouter/restaurer la signature sans jamais bloquer ni corrompre un message.

**Protocole.**
- Environnement : conteneurs (MTA d'entrée → passerelle → MTA de sortie de test), générateur de charge SMTP.
- Corpus : messages réels anonymisés produits par Outlook (Windows/Mac), OWA, New Outlook, Gmail web, Gmail mobile, Apple Mail, Thunderbird, iOS/Android natifs ; nouveaux / réponses / transferts ; HTML / texte / multipart ; pièces jointes, images inline, accents/UTF-8, encodages divers (quoted-printable, base64, 8bit), messages malformés.
- Cas spéciaux : S/MIME signé et chiffré, PGP/MIME, invitations calendrier, accusés, NDR, réponses automatiques, très gros messages.
- Pannes : exception injectée, dépassement de temps, module arrêté, paquet invalide, disque plein, arrêt d'une instance sous charge.

**Métriques / seuils proposés.**
| Métrique | Seuil GO |
|---|---|
| Messages perdus ou rejetés à cause de notre module | **0** (absolu) |
| Module en erreur / arrêté → message transmis inchangé | **100 %** + événement + alerte (absolu) |
| Parties MIME non concernées modifiées (PJ, images) | **0** octet modifié (absolu) |
| Messages S/MIME / PGP / chiffrés modifiés | **0** (absolu) |
| Doublons de signature | **0** (absolu) |
| Classification correcte (absente/valide/obsolète/modifiée/autre expéditeur) sur le corpus | ≥ 99 % |
| Signature placée sous la dernière réponse (réponses/transferts du corpus) | ≥ 95 % (repli en fin de zone sinon) |
| Latence ajoutée, message < 1 Mo | p50 < 20 ms, p95 < 100 ms, p99 < 300 ms |
| Débit par instance (2 vCPU) | ≥ 50 messages/s (proposé) |
| Arrêt d'une instance sur 2 sous charge | 0 perte, reprise automatique |
| Endurance 72 h | pas de dérive mémoire > 10 %, aucun crash |

**Décision.** Seuils absolus tenus → GO architecture passerelle. Sinon, correction (2 itérations max) puis arrêt argumenté.

## POC G2 / G3 / G4 / G5 — Intégration par plateforme

Pour chaque plateforme :
- routage documenté vers la passerelle et retour (ou remise directe) ;
- **anti-boucle** robuste (un message déjà traité ne repasse pas ; un utilisateur ne peut pas contourner la passerelle en forgeant un en-tête) ;
- **DKIM valide** à la réception chez un destinataire externe (Gmail, Outlook.com, un MTA de test) ;
- SPF/DMARC alignés ;
- comportement si **toutes** les instances sont arrêtées : durée de mise en file et de nouvelles tentatives, absence de perte mesurée ;
- procédure de **contournement d'urgence** chronométrée (objectif < 5 min) ;
- cas « envoyer en tant que » / « de la part de », alias, boîtes partagées, groupes de distribution.

Seuils : 0 perte ; DKIM valide 100 % ; anti-boucle 100 % ; contournement documenté et testé.

## POC C1 / C2 / C3 / C4 — Remplissage dans les logiciels

Pour chaque connecteur :
- signature visible à la rédaction (nouveau, réponse, transfert) sur chaque client couvert ;
- réécriture périodique : modification manuelle par l'utilisateur → restaurée au cycle suivant (fréquence à mesurer, quotas d'API respectés) ;
- **cohérence avec la passerelle** : une signature remplie par le connecteur est classée « valide » par la passerelle (pas de remplacement inutile, **0 doublon**) — dépend de la survie du marqueur (ADR-004) dans chaque éditeur ;
- montée en charge : 5 000 utilisateurs mis à jour en moins de N minutes (à mesurer, limité par les quotas d'API).

## POC E2E — Test d'acceptation métier

Pour chaque plateforme et chaque client disponible :
```
Rédaction → signature visible → l'utilisateur la supprime ou la modifie → envoi
→ la passerelle détecte → restaure → le destinataire reçoit la bonne signature (DKIM valide)
```
Plus : passerelle arrêtée (toutes instances) → retard mesuré, aucune perte ; serveur central arrêté → passerelle et connecteurs continuent sur la dernière configuration.

## Portes de décision

| Porte | Moment | Question | Si NON |
|---|---|---|---|
| G0 | Maintenant | Tenants/labo de test et domaine public disponibles ? | On avance POC 1, 6, G1, G5 (locaux) seulement |
| G1 | Fin POC G1 | Le blocage à l'envoi est-il sûr (seuils absolus) ? | Arrêt argumenté avant développement massif |
| G2 | Fin POC G2–G5 | Intégration validée par plateforme ? | Plateforme non supportée en V1, documentée |
| G3 | Fin POC C1–C4 | Remplissage cohérent avec la passerelle (0 doublon) ? | Repli : empreinte seule (ADR-004) ; sinon plateforme en « imposition seule » |
| G4 | Avant V1 | Contrôle final + test PI | Release interdite |
