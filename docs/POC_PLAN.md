# Plan des POC et critères GO / NO-GO

> Statut : **PROPOSÉ** — les seuils chiffrés ci-dessous sont des **propositions** (voir `docs/QUESTIONS.md`, Q-N03).
> Ils ne deviennent contractuels qu'après validation explicite.

## Principes

1. On commence par le risque le plus structurant (enforcement Exchange), **avant** tout développement important de l'interface.
2. Un POC produit **des mesures**, pas une impression. Chaque POC a : objectif, protocole, métriques, seuils, décision.
3. Un POC raté n'est pas un échec du projet : il déclenche l'option suivante (A → B → C) ou un arrêt argumenté.
4. Aucun POC n'est réputé « passé » sur une version Exchange qui n'a pas été réellement testée (build exact consigné).
5. Les POC qui ne nécessitent ni Windows ni Exchange (POC 1, POC 6) sont réalisables immédiatement en CI Linux.

## Vue d'ensemble

| ID | POC | Dépend de | Exécutable sans labo Exchange ? | Risque levé |
|----|-----|-----------|---------------------------------|-------------|
| POC 0 | Laboratoire reproductible Exchange 2013 (puis 2016/2019/SE) | Q-B02, Q-B03 | Non | Capacité à tester quoi que ce soit |
| POC 1 | Génération : profil AD → modèle → HTML + texte | — | **Oui** | Moteur de templates, HTML « email-safe » |
| POC 6 | Paquet de configuration signé, activation atomique, rejet | — | **Oui** (partie agent : .NET Framework sous Windows) | Intégrité, rollback, anti-rejeu |
| POC 2 | Outlook classique : pose de signature + survie du marqueur + anti-doublon | POC 0, POC 1 | Non | Détection fiable de la signature gérée |
| POC 3 | OWA : publication de la signature par version Exchange | POC 0, POC 1 | Non | Couverture OWA réelle par version |
| POC 4A | Enforcement Exchange 2013 — Transport Agent | POC 0, POC 1, POC 6 | Non | **Faisabilité du filet de sécurité** |
| POC 4B | Enforcement — relais SMTP dédié | POC 0 | Non | Alternative si 4A échoue / comparaison |
| POC 4C | Enforcement — règle de transport native (disclaimer) | POC 0 | Non | Ligne de base sans code dans Exchange |
| POC 5 | Répétition POC 4 retenu sur 2016, 2019, SE | POC 4 GO | Non | Compatibilité multi-versions |
| POC 7 | Authentification Windows (Kerberos/Negotiate) + mapping groupes AD → rôles | POC 0 | Partiellement | SSO, SPN, délégation |
| POC 8 | Test d'acceptation métier de bout en bout (§66 du cahier) | POC 2 + POC 4 GO | Non | Le produit tient sa promesse |

## POC 1 — Génération

**Objectif.** Démontrer qu'un modèle déclaratif (blocs) + un profil AD produisent un HTML compatible clients mail (moteur Word d'Outlook inclus) et une version texte brut, de façon déterministe.

**Protocole.**
- Jeu de profils synthétiques (champs complets, champs manquants, accents, RTL éventuel, caractères spéciaux HTML `<>&"'`, valeurs très longues, numéros internationaux).
- 5 modèles de référence (simple, 2 colonnes, logo + photo, mentions légales, réseaux sociaux).
- Tests « golden files » HTML + texte.
- Linter « email-safe » maison : liste blanche de balises/attributs/propriétés CSS inline.
- Injection : valeurs AD contenant du HTML/JS → doivent ressortir échappées.

**Métriques / seuils proposés.**
| Métrique | Seuil GO |
|---|---|
| Golden tests | 100 % |
| Sortie conforme à la liste blanche | 100 % |
| Injection HTML/JS depuis un attribut AD | 0 cas non échappé |
| Ligne vide quand champ manquant | 0 |
| Déterminisme (2 rendus identiques octet à octet) | 100 % |
| Rendu de 5 000 profils × 3 variantes | < 30 s sur 2 vCPU (proposé) |

**Décision.** GO → moteur retenu pour le produit. NO-GO → revoir le modèle de blocs avant tout éditeur.

## POC 6 — Configuration signée

**Objectif.** Valider le format de paquet, la signature asymétrique, l'activation atomique et la conservation de la dernière configuration valide.

**Protocole.** Générer des paquets valides puis : octet modifié, fichier tronqué, signature absente, clé inconnue, version inférieure (rejeu), identifiant d'installation différent, paquet valide mais JSON non conforme au schéma, coupure pendant l'écriture (kill -9 simulé).

**Seuils.** 100 % des paquets invalides rejetés ; 0 état intermédiaire observable par le lecteur ; la configuration active reste la dernière valide dans 100 % des cas ; vérification de signature < 50 ms pour un paquet de 5 000 boîtes (proposé).

## POC 2 — Outlook classique

**Objectif.** Vérifier qu'une signature déposée par notre connecteur (fichiers `Signatures` + paramètres par défaut) est insérée par Outlook **et** que le marqueur de signature gérée survit à l'éditeur Word dans tous les cas, sans doublon.

**Matrice.** Versions Outlook disponibles au labo × {nouveau, réponse, transfert} × {HTML, RTF, texte} × {compte principal, boîte partagée en automapping, boîte partagée en compte additionnel, alias} × {en ligne, hors ligne/cache}.

**Variantes de marqueur testées** (cf. ADR-004) : signet nommé, `span` masqué `mso-hide:all`, commentaire HTML, attributs `id`/`class`, empreinte textuelle seule.

**Métriques / seuils proposés.**
| Métrique | Seuil GO |
|---|---|
| Survie du marqueur retenu (nouveau/réponse/transfert, HTML) | ≥ 99 % des cas de la matrice, 100 % sur « nouveau message HTML » |
| Détection (marqueur OU empreinte) | 100 % des cas HTML |
| Doublons de signature après passage par l'agent | **0** |
| Faux « signature modifiée » sur message non modifié | ≤ 1 % (le remplacement est alors invisible pour le destinataire) |

**Décision.** GO → marqueur retenu. Si le marqueur ne survit pas : bascule sur détection par empreinte textuelle seule (ADR-004, option de repli) et nouvelle mesure.

## POC 3 — OWA

**Objectif.** Pour chaque version Exchange : publier la signature OWA via le mécanisme officiellement documenté (cf. `docs/research/VERIFICATIONS.md`), vérifier son insertion (nouveau/réponse/transfert) et la survie du marqueur dans l'éditeur OWA.

**Seuils.** Publication réussie pour 100 % des boîtes de test ; comportement documenté cas par cas ; aucun doublon après passage par l'agent.

## POC 4A — Transport Agent sur Exchange 2013 (prioritaire)

**Objectif.** Démontrer qu'un agent minimal, sans aucun appel réseau, peut détecter/ajouter/remplacer la signature, en fail-open, avec une latence et une stabilité acceptables.

**Cas de test obligatoires** (repris du cahier §50, complétés) :
installation, désinstallation, désactivation d'urgence, exception injectée, timeout interne dépassé, latence, charge, HTML, texte, **TNEF/RTF**, réponse, transfert, conversation multi-niveaux, boîte partagée, Send As, Send on behalf, alias, S/MIME signé, S/MIME chiffré, IRM/RMS si disponible, NDR, accusés, invitations calendrier, réponses automatiques, serveur central arrêté, base arrêtée, AD injoignable (pour notre service de synchro), configuration invalide/corrompue/non signée, redémarrage du service Transport, message resoumis, multi-serveurs (traitement idempotent).

**Métriques / seuils proposés (à valider — Q-N03).**
| Métrique | Seuil GO proposé |
|---|---|
| Messages bloqués / perdus / en file poison du fait de l'agent | **0** (absolu) |
| Exceptions injectées (≥ 1 000) → mails délivrés | **100 %**, + événement journalisé + alerte |
| Crash du processus de transport attribuable à l'agent | **0** sur 72 h d'endurance |
| Latence ajoutée par message < 1 Mo | p50 < 10 ms, p95 < 50 ms, p99 < 200 ms |
| Latence ajoutée message 10–25 Mo avec PJ | p99 < 500 ms (le corps seul est traité, pas les PJ) |
| Débit à la charge de pointe cible | dégradation < 5 % vs sans agent |
| Mémoire du processus de transport après 72 h | dérive < 10 % vs référence sans agent |
| Doublons de signature | **0** |
| Messages S/MIME/IRM modifiés | **0** (jamais casser une protection) |
| Désinstallation | retour à l'état initial vérifié (Get-TransportAgent, pipeline, fichiers) |

**Décision (porte G1).**
- Tous les seuils « absolus » tenus et ≥ 80 % des autres → **GO Transport Agent**.
- Un seuil absolu non tenu après 2 itérations de correction → **arrêt de A**, passage à POC 4B.
- 4B échoue aussi → passage à 4C comme filet minimal **et** information explicite au commanditaire avant tout investissement supplémentaire.

## POC 4B — Relais SMTP dédié

Mêmes cas, plus : bascule HA (arrêt d'un nœud sous charge), comportement Exchange quand tous les relais sont indisponibles (file d'attente = non fail-open), impact sur la latence de bout en bout, couverture (le relais ne voit que le flux sortant routé vers lui : **pas de couverture interne**).

## POC 4C — Règle de transport native (« disclaimer »)

Ligne de base sans code dans le pipeline : mesurer le placement de la signature (bas du fil de discussion ?), la gestion des messages signés/chiffrés (action de repli), l'anti-doublon par motif, la taille maximale, la faisabilité de la génération/publication automatique de ces règles depuis le serveur central. Sert de **plan de secours** et de point de comparaison objectif.

## POC 5 — Répétition sur 2016, 2019, SE

Mêmes protocoles et seuils que le POC retenu. Une version n'est déclarée compatible qu'avec le build exact testé (cf. `COMPATIBILITY.md`).

## POC 7 — Authentification

Negotiate (Kerberos, repli NTLM désactivable) sur Windows Server, SPN HTTP, accès navigateur depuis poste joint au domaine, mapping groupes AD → rôles, refus côté serveur des actions non autorisées (tests d'API directs, pas seulement UI).

## POC 8 — Test d'acceptation métier (§66)

Depuis Outlook, OWA, mobile (si disponible), SMTP applicatif : rédiger → signature visible → suppression par l'utilisateur → envoi → restauration par Exchange → réception correcte. Chaque canal non couvert est documenté explicitement dans `COMPATIBILITY.md`.

## Portes de décision

| Porte | Moment | Question | Si NON |
|---|---|---|---|
| G0 | Fin phase 0 | Questions BLOQUANTES levées ? Labo disponible ? | On ne démarre pas les POC Exchange ; on avance POC 1/6 seulement |
| G1 | Fin POC 4 (2013) | Un mécanisme d'enforcement tient-il les seuils absolus ? | Arrêt argumenté avant développement massif |
| G2 | Fin POC 2/3 | Détection fiable de la signature gérée côté clients ? | Repli empreinte textuelle ; sinon enforcement « ajout seul » documenté |
| G3 | Fin POC 5 | Compatibilité 2016/2019/SE démontrée ? | Matrice publiée avec versions non supportées explicites |
| G4 | Avant V1 | Contrôle final §65 + test PI §69 | Release interdite |
