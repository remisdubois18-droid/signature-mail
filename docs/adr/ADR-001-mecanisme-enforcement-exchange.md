# ADR-001 — Mécanisme d'enforcement côté Exchange

- **Statut** : **Remplacé par ADR-010** (2026-11-17) — le blocage ne repose plus sur Exchange. Conservé pour l'historique ; l'analyse reste utile si un agent Exchange devient un connecteur optionnel.
- **Date** : 2026-11-03
- **Liens** : cahier §8, §9, §11, §50, §51 ; `docs/POC_PLAN.md` ; `docs/research/VERIFICATIONS.md` §1, §2, §5 ; ADR-004

## Contexte

Le filet Exchange garantit qu'un message sortant porte la signature institutionnelle même si l'utilisateur l'a supprimée. Il ne doit jamais bloquer la messagerie (fail-open), ne faire aucun appel réseau pendant le traitement, et fonctionner sur Exchange 2013, 2016, 2019 et SE.

Faits vérifiés structurants (sources : VERIFICATIONS.md) :
- Les agents de transport tiers sont pleinement supportés par le service **Transport** des serveurs Mailbox et par l'Edge ; le Front End Transport n'accepte que `SmtpReceiveAgent` ; les services Mailbox Transport Submission/Delivery ne supportent pas le SDK.
- Microsoft avertit qu'Exchange « n'impose aucune restriction au comportement d'un agent » et qu'un agent instable peut affecter la stabilité d'Exchange.
- Les seuls documents développeur ciblent Exchange 2013 / .NET Framework 4.5. **Aucune déclaration Microsoft** sur la compatibilité d'un agent compilé pour une version avec une autre.
- Exchange SE RTM est « équivalent en code » à Exchange 2019 CU15.
- Le paramètre de file poison (`PoisonThreshold`) vaut 2 par défaut : un message qui fait planter le processus de transport deux fois part en file poison (= mail bloqué).
- Un connecteur d'envoi via smart host **ne bascule pas** vers le DNS ni vers un autre connecteur si tous ses smart hosts sont indisponibles : les messages restent en file et sont retentés, puis rejetés après expiration.
- Les règles de transport natives « disclaimer » existent de 2010 à SE, acceptent HTML + attributs d'annuaire (23 jetons), 5 000 caractères maximum, et s'insèrent **en fin de corps complet** (donc sous l'historique cité dans une réponse) ; Microsoft liste explicitement « insérer la signature directement sous la dernière réponse » comme une limite.

## Options

### A — Agent de transport (RoutingAgent sur le service Transport des serveurs Mailbox)

| Critère | Évaluation |
|---|---|
| Couverture | Tous les messages passant par le Transport : Outlook, OWA, ActiveSync, SMTP authentifié, applications, internes et externes |
| Qualité | Placement sous la dernière réponse possible (heuristique), remplacement en place, anti-doublon (ADR-004) |
| Sécurité | Code tiers dans un processus critique ; aucun secret embarqué (clé publique seulement) |
| Stabilité | **Risque principal** : une exception non gérée ou une fuite peut affecter le transport ; mitigations : cœur minimal, try/catch global, budget temps, endurance 72 h |
| Performance | Traitement en mémoire du seul corps ; à mesurer (p50/p95/p99) |
| HA | Native : l'agent est sur chaque serveur Mailbox, suit la HA d'Exchange |
| Installation / rollback | `Install/Enable/Disable/Uninstall-TransportAgent` + redémarrage du service Transport ; désactivation immédiate possible |
| Compatibilité | Une assembly d'adaptation par génération (15.0 / 15.1 / 15.2), à qualifier ; SE à tester sur la base 2019 CU15 |
| Maintenance | Requalification à chaque CU/SU Exchange |

### B — Relais SMTP dédié (smart host sortant)

| Critère | Évaluation |
|---|---|
| Couverture | **Uniquement le flux routé vers le relais** (sortant externe) ; pas d'enforcement interne |
| Qualité | Équivalente à A sur le MIME sortant (Exchange a déjà converti le TNEF pour l'externe, à vérifier) |
| Sécurité | Composant hors Exchange, mais nouvelle passerelle SMTP exposée sur le chemin du mail ; peut casser DKIM si un signataire est placé avant |
| Stabilité | N'affecte pas le processus Exchange |
| **Fail-open** | **Non par construction** : relais indisponible ⇒ messages en file chez Exchange (pas de bascule automatique documentée). Exige ≥ 2 nœuds + répartition, et une procédure manuelle de contournement |
| Performance | Un saut SMTP supplémentaire |
| HA | À construire et à exploiter (cluster, supervision) |
| Compatibilité | Indépendante de la version Exchange (avantage majeur) |
| Maintenance | Pile SMTP complète à maintenir et sécuriser (TLS, limites, files) |

### C — Règles de transport natives (disclaimers) générées par le serveur central

| Critère | Évaluation |
|---|---|
| Couverture | Tous les messages traités par les règles (interne/externe selon conditions) |
| Qualité | Insertion en fin de corps complet (sous l'historique cité) ; anti-doublon par exception sur texte unique ; 5 000 caractères max ; pas de pré-rendu par utilisateur (jetons d'annuaire évalués par Exchange) |
| Sécurité | **Aucun code tiers** dans Exchange |
| Stabilité | Fonction Microsoft supportée |
| Messages signés/chiffrés | Repli `Wrap` (par défaut), `Ignore` ou `Reject` — `Ignore` pour respecter H-008 |
| Dépendances | Évaluation des jetons via l'annuaire par Exchange lui-même (pas par notre produit) |
| Compatibilité | 2010 → SE |
| Limites | Pas de détection « signature modifiée » ni de remplacement ; règles conditionnelles moins expressives que notre moteur ; publication via PowerShell Exchange (déprécation annoncée de la Remote PowerShell dans de futurs CU SE, cf. R-11) |

## Analyse

- **A** est la seule option qui satisfait à la fois couverture complète, qualité (placement, remplacement, anti-doublon) et fail-open intrinsèque. Son risque est concentré sur la stabilité : c'est exactement ce que POC 4A doit mesurer.
- **B** viole le principe de fail-open (relais indisponible ⇒ mails en file) sauf infrastructure HA dédiée, et ne couvre pas l'interne. Elle n'est pertinente que si A échoue sur la stabilité.
- **C** est une **excellente ligne de base** et un plan de secours crédible, sans code dans Exchange, mais elle ne peut pas répondre à l'exigence « signature modifiée → restaurée » ni au placement sous la réponse.

## Décision (proposée, provisoire)

1. Prototyper **A** en premier (Exchange 2013 CU23 comme demandé, cf. Q-I09).
2. Mesurer **C** en parallèle sur le même labo (coût faible) comme référence et repli.
3. Ne prototyper **B** que si A échoue sur un critère absolu, ou si le commanditaire exige une isolation complète d'Exchange.
4. Décision finale à la porte G1 sur les seuils de `docs/POC_PLAN.md`.

## Conséquences

- Le cœur de l'agent ne référence pas les DLL Exchange : il est testable en CI ; seules de fines assemblies d'adaptation référencent `Microsoft.Exchange.Data.Transport.dll` de chaque génération (non redistribuable, H-014).
- Option de mode « fail-closed » : non implémentée par défaut ; si demandée plus tard, elle sera une décision explicite du client, documentée (cahier §68).
- Le produit doit pouvoir **désactiver l'agent en une commande** et le documenter (procédure d'urgence dans `OPERATIONS.md`).

## Sources

Voir `docs/research/VERIFICATIONS.md` §1, §2, §5 et `docs/research/research-exchange.raw.md`.
