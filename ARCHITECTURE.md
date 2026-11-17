# Architecture

- **Statut** : cible **révisée le 2026-11-17** après réorientation multi-plateforme (ADR-010). Les choix marqués « POC » ne seront figés qu'après leur POC.
- Décisions détaillées : `docs/adr/`.

## 1. Principe directeur

> Le serveur central **prépare et publie** ; la **passerelle impose** la signature à l'envoi ; les **connecteurs remplissent** la signature dans les logiciels.
> Tout est installé chez le client. Aucune dépendance à une messagerie particulière.

## 2. Vue d'ensemble

```
  Annuaires : AD/LDAP · Entra ID · Google Directory · CSV
                         │ lecture seule
                         ▼
┌────────────────────────────────────────────────────────────────┐
│ SERVEUR CENTRAL (auto-hébergé : conteneur Linux ou service Win) │
│ Console web ─ API ─ Auth (OIDC / Kerberos) ─ RBAC ─ Audit       │
│ Annuaire normalisé ─ Modèles ─ Règles (utilisateur/groupe/tous) │
│ Compilateur ─ Signature des paquets ─ Supervision ─ PostgreSQL  │
└───────┬──────────────────────────┬─────────────────────────────┘
        │ paquet complet signé      │ tranches / appels API de remplissage
        ▼ (pull)                    ▼
┌──────────────────────────┐   ┌─────────────────────────────────────────┐
│ PASSERELLE DE SIGNATURE   │   │ CONNECTEURS DE REMPLISSAGE (ADR-012)     │
│ ≥ 2 instances (HA)        │   │ • Google Workspace : API Gmail           │
│ MTA éprouvé + module      │   │ • Microsoft 365 : complément Outlook +   │
│ signature (fail-open)     │   │   paramètres de boîte                    │
│ aucun appel réseau vers   │   │ • Exchange on-premise : OWA (cmdlet)     │
│ le central pendant l'envoi│   │ • Outlook classique : agent poste        │
└──────────▲───────┬────────┘   │ • autres : selon API disponible          │
           │       │            └─────────────────────────────────────────┘
  routage  │       │ retour vers la plateforme (qui signe DKIM)
  sortant  │       ▼ ou remise directe
┌──────────┴──────────────────────────────────────────┐
│ PLATEFORME DE MESSAGERIE DU CLIENT                   │
│ Microsoft 365 · Google Workspace · Exchange · SMTP   │
└──────────────────────────────────────────────────────┘
```

## 3. Composants

| Composant | Rôle | Sur le chemin du mail ? |
|---|---|---|
| Serveur central | Annuaires, modèles, règles, compilation, publication signée, console, audit, supervision | **Non** |
| Passerelle de signature | Reçoit le courrier sortant routé par la plateforme, vérifie / ajoute / restaure la signature, renvoie le message | **Oui**, avec fail-open interne et HA (ADR-011) |
| Connecteurs de remplissage | Écrivent et réécrivent périodiquement la signature dans les logiciels | Non |
| Base de données | État du produit (PostgreSQL) | Non |

## 4. Flux d'un message sortant

1. L'utilisateur rédige ; la signature est **visible** (remplie par le connecteur de sa plateforme).
2. Il envoie. Une règle de routage de la plateforme (connecteur Microsoft 365, routage Gmail, connecteur d'envoi Exchange, relayhost SMTP) dirige le message vers la passerelle, **sauf** s'il en revient déjà (anti-boucle).
3. La passerelle identifie l'expéditeur (adresse `From`, politique pour « envoyer en tant que » / « de la part de »), consulte la table compilée locale, et classe la signature présente : absente / valide / obsolète / modifiée / autre expéditeur (ADR-004).
4. Elle ajoute ou restaure la signature attendue si la règle est « imposée », sinon transmet sans modification.
5. Elle renvoie le message à la plateforme (qui applique DKIM et remet) ou le remet directement selon la configuration.
6. Toute erreur interne ⇒ message transmis inchangé + événement critique (fail-open).

## 5. Flux de publication

1. La communication modifie un modèle ou une règle (brouillon) → aperçu avec un utilisateur réel.
2. Publication : version immuable, compilation par adresse d'envoi (ADR-005), rendu des variantes HTML/texte, empreintes (ADR-004).
3. Paquet signé (ADR-006) **tiré** par chaque instance de passerelle ; connecteurs déclenchés pour réécrire les signatures dans les logiciels concernés.
4. La console affiche, par instance et par connecteur, la version active et les écarts.

## 6. Structure du dépôt (proposée)

```
signature-mail/
├── src/
│   ├── shared/SigMgr.Signature.Core/     netstandard2.0 : paquet, vérification, empreinte, insertion
│   ├── server/                           serveur central (.NET 10)
│   │   ├── SigMgr.Server/  SigMgr.Domain/  SigMgr.Rendering/  SigMgr.Rules/
│   │   ├── SigMgr.Directory/             connecteurs d'annuaire (LDAP, Graph, Google, CSV)
│   │   └── SigMgr.Infrastructure/
│   ├── gateway/                          passerelle (module signature + configuration MTA)
│   ├── connectors/
│   │   ├── SigMgr.Connector.Google/      API Gmail
│   │   ├── SigMgr.Connector.M365/        complément Outlook + paramètres de boîte
│   │   ├── SigMgr.Connector.ExchangeOnPrem/
│   │   └── SigMgr.Connector.OutlookDesktop/   agent poste Windows
│   └── web/admin-console/                SPA TypeScript
├── deploy/                               images conteneurs, compose, paquets Windows, guides
├── tests/   lab/   tools/   docs/
```

## 7. Choix techniques (résumé)

| Sujet | Proposition | ADR | Statut |
|---|---|---|---|
| Réorientation multi-plateforme | Passerelle + connecteurs + central auto-hébergés | ADR-010 | **Accepté** |
| Passerelle de signature | MTA éprouvé + module de signature en fail-open | ADR-011 | POC |
| Connecteurs de remplissage | Un par plateforme, réécriture périodique | ADR-012 | POC |
| Annuaires et ciblage | AD/LDAP, Entra ID, Google, CSV ; utilisateur/groupe/tous | ADR-013 | Proposé |
| Marqueur et vérification | Délimitation + empreinte attendue, sans secret client | ADR-004 | POC |
| Configuration compilée | Moteur de règles au centre seulement | ADR-005 | Proposé |
| Paquets signés | ECDSA P-256, versions monotones | ADR-006 | POC |
| Pile technique | .NET 10 (serveur, connecteurs), SPA TypeScript | ADR-002 | Proposé (révisé) |
| Base de données | PostgreSQL | ADR-003 | Proposé (révisé) |
| Hébergement & packaging | Conteneurs Linux **et** installation Windows | ADR-007 | Proposé (révisé) |
| Licence du produit | Propriétaire recommandée | ADR-009 | Ouvert |
| Agent de transport Exchange | Abandonné comme mécanisme de blocage | ADR-001 | Remplacé |
