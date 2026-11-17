# Audit du cadrage — phase 0

- **Date** : 2026-11-03
- **Périmètre audité** : le cahier des charges « Prompt maître » (72 sections).
- **Non audité** : la *Note de cadrage V3 — architecture consolidée on-premise*, **non fournie** (Q-B01). Cet audit devra être complété ligne à ligne dès réception.
- Faits et sources : `docs/research/VERIFICATIONS.md`.

> **Note du 2026-11-17** : ce document reflète la phase 0 Exchange-centrée du 2026-11-03. Le commanditaire a depuis réorienté le produit vers une plateforme multi-messageries (ADR-010). Les identifiants de questions cités ci-dessous renvoient à `docs/QUESTIONS.md` (certaines sont désormais closes). Voir la section 4 pour ce qui reste valable.

## 1. Inventaire des décisions déjà prises par le commanditaire

| # | Décision | Source | Avis |
|---|---|---|---|
| D1 | Cible prioritaire : AD + Exchange Server on-premise + Outlook classique + OWA | §2 | Cohérent |
| D2 | Compatibilité Exchange 2013, 2016, 2019, SE obligatoire, distincte du support Microsoft | §3 | Cohérent, mais coût labo élevé (2 forêts minimum, §3 du présent audit) |
| D3 | Exchange Online / Google hors V1, architecture modulaire | §4 | Cohérent |
| D4 | Architecture hybride : connecteur client (confort) + mécanisme Exchange (filet) | §5 | Cohérent |
| D5 | Aucun SPOF sur le mail, fail-open, aucun appel réseau/SQL/LDAP pendant le traitement | §6 | Cohérent ; **exclut de fait l'option relais SMTP sans HA** (cf. A-03) |
| D6 | Configurations versionnées, signées (asymétrique), rollbackables | §7 | Cohérent |
| D7 | Enforcement Exchange dans la V1 cible, désactivable | §8 | Cohérent |
| D8 | Choix A/B après POC uniquement | §8, §51 | Cohérent ; on ajoute une option C (A-04) |
| D9 | Marqueur robuste (pas un simple commentaire) | §10 | Cohérent ; HMAC remis en cause (A-05) |
| D10 | S/MIME/chiffré : ne jamais casser la protection | §11 | Cohérent |
| D11 | New Outlook non supposé compatible | §12 | **Confirmé** : non supporté on-premise |
| D12 | Adaptateurs OWA par version | §13 | Partiellement remis en cause (A-08) |
| D13 | PostgreSQL par défaut, SQL Server à évaluer | §20 | Question ouverte (Q-I05) |
| D14 | Pas de Docker par principe | §31 | Cohérent ; service Windows natif proposé |
| D15 | Set-OutlookSignatures non intégré tant que la licence produit n'est pas décidée | §38 | Cohérent (CR-001) |
| D16 | POC enforcement sur Exchange 2013 en premier | §50, §71 | Remis en question (A-10, Q-I09) |
| D17 | Fail-open par défaut, fail-closed seulement sur décision client | §68 | Cohérent |

## 2. Incohérences, hypothèses fausses ou risquées

### A-01 — « Garantir » vs « fail-open » (contradiction de principe)
Le §2 demande de *garantir* qu'un utilisateur ne puisse pas envoyer de message externe sans signature ; le §6/§68 impose le fail-open. Les deux sont incompatibles au sens strict : par construction, un message part sans signature quand l'agent échoue, et certains messages ne peuvent jamais être modifiés (S/MIME, IRM, messages ne transitant pas par Exchange).
**Correction proposée** : formuler la promesse comme une **garantie mesurée** : « tout message externe traité par Exchange porte la signature, sauf exceptions énumérées et comptabilisées (fail-open, chiffré/signé, exclusions) ; le taux d'exception est supervisé et alerté ». Le seuil d'alerte devient un indicateur contractuel possible.

### A-02 — Support Microsoft : la situation est plus dégradée que ne le suggère le cahier
Au 2026-11-03 : Exchange 2013 hors support depuis 2023 ; 2016/2019 hors support depuis 14/10/2025 **et** fin de l'ESU payant en octobre 2026 (plus aucun correctif) ; Exchange 2013 tourne au mieux sur Windows Server 2012 R2, lui-même hors support. Office 2016/2019 et LTSC 2021 sont aussi hors support.
**Conséquence** : 3 générations sur 4 de notre cible ne reçoivent plus de correctifs de sécurité. Notre produit installe du code **dans** ces serveurs. Il faut (1) l'écrire noir sur blanc dans la documentation et le contrat, (2) ne pas en faire un argument commercial implicite de maintien en production, (3) prioriser la qualité sur SE.

### A-03 — Relais SMTP et fail-open
Un connecteur d'envoi Exchange vers un smart host ne bascule pas vers le DNS ou un autre connecteur quand le relais est indisponible : les messages restent en file. L'option B n'est donc **pas fail-open** sans infrastructure HA dédiée ; elle ne couvre pas non plus l'interne. Elle doit rester un plan B, pas une option équivalente.

### A-04 — Option manquante : règles de transport natives
Le cahier ne compare que A (agent) et B (relais). Exchange fournit nativement des règles « disclaimer » (HTML, jetons d'annuaire, repli pour messages chiffrés). Limites : insertion en bas du fil, pas de remplacement d'une signature modifiée, 5 000 caractères. C'est une **ligne de base gratuite et sans code dans Exchange** qui doit figurer dans la comparaison (POC 4C) et constitue le plan de secours si A et B échouent.

### A-05 — HMAC dans le marqueur : fausse sécurité
Un HMAC suppose un secret ; s'il est sur les postes (connecteur Outlook), il est extractible par l'utilisateur. La validité doit être établie par l'agent en comparant le bloc à la signature **attendue** pour l'expéditeur, connue localement (ADR-004). Le marqueur sert à délimiter, pas à authentifier.

### A-06 — « Agent extrêmement petit » vs exigences fonctionnelles
Détecter la zone de réponse, gérer HTML/texte/TNEF, S/MIME, boîtes partagées, alias, obsolescence… n'est pas « petit ». **Correction** : l'agent reste petit en *responsabilités* grâce à la configuration compilée (ADR-005 : aucun moteur de templates ni de règles dans Exchange) ; la complexité résiduelle (détection de zone, canonicalisation) est isolée dans un cœur testé massivement hors Exchange.

### A-07 — Un même binaire d'agent pour toutes les versions
Aucune documentation Microsoft ne l'autorise. **Décision** : un build par génération (15.0 / 15.1 / 15.2). SE et 2019 CU15 partagent la lignée 15.2 et le même code : un binaire commun est *plausible* mais doit être **prouvé** par test.

### A-08 — Quatre adaptateurs OWA
Le mécanisme documenté (`Set-MailboxMessageConfiguration`) est le même de 2013 à SE ; seule différence relevée : `AutoAddSignatureOnReply` absent en 2013. Quatre classes seraient de la duplication. **Correction** : un adaptateur unique piloté par une **table de capacités par version** (architecture « équivalente » autorisée par le §13), plus un point d'extension pour la future API d'administration annoncée par Microsoft (dépréciation à venir de Remote PowerShell dans SE).

### A-09 — Signatures OWA multiples / par expéditeur
OWA on-premise ne gère qu'**une** signature HTML par boîte. Pas de variante nouveau/réponse en 2013, pas de variante interne/externe, pas de signature par alias. Ce n'est pas masquable : l'agent Exchange compense à l'envoi.

### A-10 — Ordre des POC : Exchange 2013 d'abord
Arguments pour commencer par 2013 (consigne du cahier) : la plus contrainte (.NET plus ancien, pas d'`AutoAddSignatureOnReply`) ; si cela fonctionne là, la suite est probable. Arguments contre : version la plus éloignée de l'avenir des clients (incompatible avec SE), OS de labo hors support, médias d'installation potentiellement difficiles à obtenir légalement, et l'API d'agent est la même dans toute la lignée 15.x. **Proposition** : conserver 2013 en premier si le commanditaire a des clients 2013 réels ; sinon commencer par 2019 CU15/SE. → Q-I09.

### A-11 — Images « hébergées localement mais accessibles publiquement »
Exige une exposition Internet (DMZ/reverse proxy) d'un serveur on-premise et crée un traitement de données personnelles de **destinataires** (IP, horodatage) si les accès sont journalisés. **Correction** : pas de journalisation par défaut sur la route images, pas d'URL individualisée par destinataire ; mode embarqué disponible ; choix par le client (Q-I08).

### A-12 — Authentification « aucun mot de passe applicatif propre »
Compatible avec Kerberos/Negotiate, mais il faut un **compte de secours** (bris de glace) si AD ou Kerberos sont indisponibles, sinon perte totale d'administration. Proposition : compte local de secours désactivé par défaut, activable uniquement depuis la console du serveur, audité.

### A-13 — Exigence « aucune dépendance DNS externe »
Satisfaite pour l'agent. Attention : la vérification de révocation (CRL/OCSP) des certificats Authenticode/TLS peut déclencher des appels Internet ; à neutraliser/documenter pour les environnements sans Internet.

### A-14 — Edge Transport
Le §11 liste Edge « si présent ». Installer l'agent sur Edge n'est pas nécessaire (le flux est déjà traité sur les Mailbox) et augmenterait la surface. L'agent doit en revanche être **idempotent** si un message repasse par un second Transport. (H-010)

### A-15 — Structure de dépôt du §42
Mélange conventions JavaScript et .NET, multiplie les services déployables (`directory-sync`, `config-publisher`) et place les adaptateurs OWA avec le code d'agent. Structure alternative argumentée dans `ARCHITECTURE.md` §6.

### A-16 — .NET 8
.NET 8 LTS (et .NET 9) atteignent leur fin de support le **10/11/2026**, soit dans une semaine. Tout choix .NET 8 éventuellement présent dans la note de cadrage est caduc. Cible : **.NET 10 LTS** (support jusqu'au 14/11/2028), montée vers .NET 12 LTS à planifier avant cette date.

### A-17 — New Outlook et trajectoire Microsoft
New Outlook ne supporte pas l'on-premise ; Outlook classique est garanti « au moins jusqu'en 2029 ». Pour un produit dont la V1 sortira au mieux en 2027, l'horizon client est d'environ 2 à 3 ans sur Outlook classique. À intégrer dans la stratégie produit (veille trimestrielle, cf. TODO).

### A-18 — Set-OutlookSignatures : plus contraignant que prévu
Le cahier identifie correctement l'EUPL-1.2. Mais le script **dépend d'une DLL propriétaire** non modifiable et non redistribuable hors de sa propre distribution. Même un produit sous EUPL ne pourrait pas l'intégrer librement. **Recommandation ferme** : clean-room (CR-001), pas d'intégration ni de fork.

### A-19 — Outillage MSI et licences
Le cahier demande MSI/GPO. La seule chaîne MSI complète et mature identifiée (WiX) est sous MS-RL avec, depuis v6, une EULA de « frais de maintenance » (non bloquante juridiquement, bloquante au build en v7 sans acceptation). C'est une décision à prendre (Q-I11), pas un obstacle.

## 3. Risques majeurs (registre initial)

| ID | Risque | Probabilité | Impact | Mitigation | Porte |
|---|---|---|---|---|---|
| R-01 | L'agent dégrade la stabilité du transport Exchange | Moyenne | Critique | Cœur minimal, fail-open, endurance, désactivation en une commande | G1 |
| R-02 | Pas de labo Exchange disponible (infra, licences, médias 2013) | **Élevée** | Bloquant | Q-B02/Q-B03 | G0 |
| R-03 | Le marqueur ne survit pas à l'éditeur Word/OWA → doublons | Moyenne | Élevé | Empreinte textuelle en repli (ADR-004) | G2 |
| R-04 | Messages RTF/TNEF non modifiables proprement | Moyenne | Moyen | Mesure POC 4A ; à défaut, comportement documenté (signature ajoutée seulement en MIME sortant ou exception mesurée) | G1 |
| R-05 | Placement sous la dernière réponse peu fiable (heuristiques) | Élevée | Moyen | Heuristiques par client testées sur corpus ; repli en fin de zone | G1 |
| R-06 | Binaire d'agent non portable entre générations | Élevée | Moyen | 1 build par génération dès le départ | G3 |
| R-07 | Comportements Outlook non documentés (registre de signature par défaut) changent avec une mise à jour | Moyenne | Moyen | Tests de non-régression par canal de mise à jour Office | G2 |
| R-08 | Outillage MSI : MS-RL + frais de maintenance OSMF (WiX v6+) | Certaine | Faible | Accepter et payer l'OSMF, ou WiX v5 (hors support communautaire) ; aucun fichier WiX modifié distribué (ADR-007) | — |
| R-09 | Note de cadrage contenant des exigences non prises en compte | Moyenne | Moyen | Q-B01 | G0 |
| R-10 | Clé privée de publication perdue ou volée chez un client | Faible | Élevé | Clé non exportable + séquestre + rotation documentée | — |
| R-11 | Dépréciation future de Remote PowerShell dans Exchange SE | Moyenne | Moyen | Adaptateur OWA abstrait, veille sur la future API d'administration | — |
| R-12 | Base installée Exchange 2013/2016/2019 sans correctifs : incidents de sécurité imputés à tort à notre produit | Moyenne | Moyen | Documentation, prérequis clairs, journal d'installation | — |
| R-13 | Horizon limité d'Outlook classique (≥ 2029) | Certaine | Moyen | Architecture permettant un connecteur complément web le jour où Microsoft supporte l'on-premise | — |

## 4. Réorientation du 2026-11-17 — ce qui change dans cet audit

| Constat | Après réorientation |
|---|---|
| A-01 « garantir » vs fail-open | **Toujours valable**, et plus visible : la passerelle est sur le chemin du mail ; fail-open interne + HA + contournement d'urgence |
| A-02 support Microsoft dégradé | Moins structurant : Exchange on-premise n'est plus qu'une plateforme parmi d'autres, couverte via smart host |
| A-03 relais SMTP non fail-open | **Devient le risque principal assumé** : c'est désormais l'architecture retenue, rendue acceptable par la HA, la mise en file des plateformes (retard, pas de perte) et le contournement d'urgence |
| A-04 règles natives | Restent un repli par plateforme (disclaimer Exchange, pied de page Gmail) |
| A-05 pas de HMAC client | **Valable** ; un secret est en revanche utile **côté passerelle** pour l'en-tête anti-boucle (T-27) |
| A-06 → A-09, A-14 | Sans objet (spécifiques à l'agent Exchange / OWA on-premise) ou repris dans les connecteurs |
| A-11 images publiques | Valable |
| A-12 compte de secours | Valable (s'ajoute l'authentification OIDC) |
| A-16 .NET 10 | Valable |
| A-17 New Outlook | Couvert pour Microsoft 365 via complément ; toujours non supporté par Microsoft pour Exchange on-premise |
| A-18 Set-OutlookSignatures | Valable (clean-room pour l'agent Outlook classique) |
| A-19 WiX | Ne concerne plus que l'agent Outlook classique |

Nouveaux risques (registre) :

| ID | Risque | Probabilité | Impact | Mitigation |
|---|---|---|---|---|
| R-14 | Passerelle indisponible ⇒ courrier sortant retardé | Moyenne | Élevé | ≥ 2 instances, supervision, contournement d'urgence |
| R-15 | Rupture DKIM/DMARC chez les destinataires | Moyenne | Élevé | Retour vers la plateforme avant signature DKIM ; tests par plateforme |
| R-16 | Contournement de la passerelle par en-tête anti-boucle forgé | Moyenne | Moyen | En-tête authentifié / condition sur connecteur (T-27) |
| R-17 | Quotas d'API (Gmail, Graph) limitant la réécriture périodique | Moyenne | Moyen | Réécriture différentielle, files avec reprise, mesure en POC C1/C2 |
| R-18 | Exposition Internet de la passerelle refusée par certaines DSI | Moyenne | Élevé | Déploiement dans le cloud du client ; documentation sécurité ; décision Q-I12 |
| R-19 | Le marqueur ne survit pas aux éditeurs Gmail / complément Outlook ⇒ remplacements inutiles ou doublons | Moyenne | Élevé | Empreinte attendue en repli (ADR-004), POC C1/C2 |
| R-20 | Plateformes « autres » sans API de signature ⇒ imposition seule | Élevée | Faible | Documenté plateforme par plateforme |
| R-21 | Défauts découverts seulement en phase pilote (pas de labo) | Élevée | Moyen | Pilote limité à un groupe, fail-open, retour arrière en une action (ADR-015) |
| R-22 | Redémarrage / mise à jour du module de passerelle ⇒ quelques secondes de messages non signés (fail-open) | Certaine | Faible à moyen | Rechargement à chaud de la politique **et des clés DKIM** (fait : aucune opération courante n'exige de redémarrage) ; relance automatique en 2 s dans le conteneur (fait) ; bascule HA pour les mises à jour ; supervision du taux de fail-open |
| R-23 | Module arrêté ⇒ le jeton de soumission n'est plus contrôlé (fail-open) | Faible | Moyen | Filtres Postfix (réseaux, domaines expéditeurs) toujours actifs, rien n'est signé en DKIM, sonde de santé `unhealthy` ; piste : contrôle d'autorisation par service de politique Postfix « fermé » (T-33) |
| R-24 | Une plateforme ne sait pas ajouter un en-tête au courrier routé vers la passerelle | Moyenne (Google) | Élevé | Microsoft 365 et Exchange : action « définir un en-tête » des règles de transport ; Google : à confirmer (Q-I19) ; à défaut, mode sans jeton réservé aux adresses non partagées |

