# Registre clean-room

Objectif : prouver que les composants inspirés d'outils existants ont été développés **indépendamment**, à partir de spécifications fonctionnelles, sans copie de code, de structure interne ou d'assets.

## Règles

1. **Phase A — Spécification** : seuls le comportement observable, la documentation publique, les entrées/sorties, l'UX, les cas limites et les protocoles/API publics sont décrits dans `docs/cleanroom/CLEANROOM_SPEC_<sujet>.md`. Aucun extrait de code, aucun nom interne non public.
2. **Phase B — Implémentation** : réalisée à partir de la spécification **uniquement**. Toute consultation du code source de la référence pendant la phase B est interdite pour le composant concerné.
3. Pour un logiciel propriétaire (catégorie D) : jamais de décompilation, de récupération de JavaScript, de contournement de protection.
4. Pour un logiciel open source dont la licence n'est pas retenue (catégorie B/C) : la lecture de la **documentation** est autorisée pour la phase A ; la lecture du **code** est à éviter et, si elle a eu lieu, est déclarée ici et la personne concernée ne participe pas à la phase B du composant.
5. Chaque entrée est datée et indique qui a fait quoi.

## Entrées

| ID | Référence étudiée | Catégorie | Ce qui a été consulté | Spécification produite | Implémentation | Statut |
|---|---|---|---|---|---|---|
| CR-001 | Set-OutlookSignatures v4.32.0 — EUPL-1.2 + DLL propriétaire obligatoire (cf. `THIRD_PARTY_COMPONENTS.md`) | B + D | Fichiers de licence du dépôt, liste des dépendances et lignes de chargement de la DLL (vérification juridique, 2026-11-03). **Aucune logique fonctionnelle consultée.** | `docs/cleanroom/CLEANROOM_SPEC_agent-outlook-classique.md` (2026-11-18, sources publiques citées) | Agent Outlook classique `SigMgr.Agent` (2026-11-18) | Phase A faite ; phase B en cours ; faits 🟡 à confirmer sur poste réel |
| CR-002 | Produits commerciaux de signatures pour Exchange on-premise (agents de transport du marché) | D (propriétaire) | Documentation commerciale et technique **publique** uniquement ; comportement observable | Intégrée à `docs/POC_PLAN.md` et ADR-004 sous forme d'exigences (ex. « signature sous la dernière réponse ») | Agent (P3.1) | Aucune consultation au-delà du public |

## Déclarations de consultation de code

| Date | Référence | Ce qui a été lu | Par | Exclusion phase B |
|---|---|---|---|---|
| 2026-11-03 | Set-OutlookSignatures v4.32.0 | `license.txt`, `deps/LICENSE.txt`, `deps/Set-OutlookSignatures.Common/LICENSE.txt` et le passage du script qui charge la DLL (vérification de la dépendance, pas de logique fonctionnelle) | Agent de recherche documentaire (IA) | Non nécessaire : aucune logique fonctionnelle consultée ; à réévaluer si la spécification CR-001 est rédigée par le même agent |
| 2026-11-18 | — (réévaluation CR-001) | Aucune nouvelle lecture de code. La lecture du 03/11 se limitait aux fichiers de licence et à la ligne de chargement de la DLL : aucune logique de signature (fichiers, registre, comptes). La spécification `docs/cleanroom/CLEANROOM_SPEC_agent-outlook-classique.md` cite ses sources, toutes publiques et non issues du code de la référence. | Agent de développement (IA) | Non nécessaire (réévaluée) |
| 2026-11-24 | — (CR-001, signature par compte et boîtes partagées) | Aucune lecture de code. Propriétés Outlook utilisées, toutes documentées publiquement : `MailItem.SentOnBehalfOfName`, `MailItem.Sender` / `AddressEntry.GetExchangeUser().PrimarySmtpAddress`, propriété MAPI `0x5D02001F` ; valeurs « New Signature » / « Reply-Forward Signature » du profil de compte (déjà utilisées depuis le 2026-11-24 pour la désinstallation). | Agent de développement (IA) | Non nécessaire |
