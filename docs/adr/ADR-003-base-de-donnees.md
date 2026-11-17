# ADR-003 — Base de données

- **Statut** : Proposé — **révisé le 2026-11-17** : PostgreSQL retenu par défaut
- **Date** : 2026-11-03
- **Liens** : cahier §20, §29 ; ADR-002

## Contexte

La base n'est **pas** sur le chemin du mail (cahier §6) : sa disponibilité conditionne l'administration, pas l'envoi. Volume faible : 5 000 utilisateurs, quelques centaines de versions de modèles, un journal d'audit de quelques millions de lignes au plus sur plusieurs années.

Le critère dominant n'est donc ni la performance ni la HA, mais **l'exploitabilité chez une DSI Windows on-premise** : installation, sauvegarde, supervision, compétences internes, coût de licence.

## Options

### A — PostgreSQL uniquement (piste de la note de cadrage)
- Avantages : gratuit (licence PostgreSQL, permissive) ; excellent support EF Core (Npgsql) ; même moteur si un hébergement Linux est proposé plus tard.
- Inconvénients : souvent **inconnu des équipes Windows** qui exploitent Exchange ; installateur Windows fourni par un tiers (EDB) à qualifier pour la redistribution ; sauvegarde à outiller nous-mêmes (`pg_dump`) faute d'intégration aux outils de sauvegarde habituels des DSI.

### B — SQL Server uniquement
- Avantages : souvent déjà présent et sauvegardé chez les DSI Microsoft ; SQL Server Express gratuit (limite de taille par base largement suffisante) ; authentification Windows intégrée (pas de mot de passe de base).
- Inconvénients : licence payante au-delà d'Express ; dépendance supplémentaire à l'écosystème Microsoft ; écart avec la note de cadrage.

### C — Les deux dès la V1
- Avantages : s'adapte à chaque client.
- Inconvénients : **double jeu de migrations, double matrice de tests**, double procédure de sauvegarde/restauration à tester réellement ; contraire à l'objectif de ne pas retarder la V1.

### D — SQLite embarqué
- Avantages : zéro installation, sauvegarde = copie de fichier.
- Inconvénients : un seul nœud serveur, écritures concurrentes limitées ; ferme la porte à une HA active/passive propre. Écarté pour le produit, conservé pour les tests.

## Décision (proposée)

**Un seul moteur qualifié en V1.** Par défaut **PostgreSQL** (conforme à la note), avec une couche d'accès EF Core sans SQL spécifique hors migrations, afin qu'un second fournisseur (SQL Server) puisse être ajouté en V1.x sans refonte.

Si le panel de clients cibles (Q-I05) est majoritairement équipé de SQL Server et sans compétence PostgreSQL, **inverser** : SQL Server (Express accepté) en V1, PostgreSQL ensuite.

## Conséquences

- Migrations versionnées (EF Core migrations ou outil équivalent dont la licence aura été vérifiée), exécutées uniquement par l'installateur/la mise à jour, jamais à la main.
- Le mot de passe de base (si PostgreSQL) est stocké protégé par DPAPI machine ; avec SQL Server, authentification Windows du compte de service (gMSA si possible).
- `BACKUP_RESTORE.md` doit couvrir la base **et** la clé privée de publication **et** les assets.

## Révision 2026-11-17 (ADR-010)

Avec un serveur central multiplateforme livré d'abord en conteneur Linux, **PostgreSQL** devient le choix naturel (licence permissive, image officielle, aucun coût). La question SQL Server (Q-I05, close le 2026-11-17) devient secondaire : support éventuel après V1 si des clients Windows l'exigent. La couche EF Core reste sans SQL spécifique hors migrations.
