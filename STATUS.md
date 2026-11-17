# STATUS

**Dernière mise à jour : 2026-11-17 — session 2 : réorientation multi-plateforme**

## Ce qui a changé
Le commanditaire a recadré le produit : **remplir automatiquement et bloquer** la signature pour un utilisateur, un groupe ou tous, **sans dépendre d'Exchange**, sur **toutes les plateformes**. Arbitrages (ADR-010, accepté) :
- passerelle **installée chez le client** ;
- plateformes V1 : **Microsoft 365, Google Workspace, Exchange on-premise, autres SMTP** ;
- blocage : **réécriture dans les logiciels + imposition à l'envoi** ;
- signature **visible à la rédaction dès la V1**.

## Terminé
- ADR-010 (réorientation, accepté), ADR-011 (passerelle Postfix + milter C#, proposé), ADR-012 (routage et connecteurs par plateforme, proposé), ADR-013 (annuaires et ciblage utilisateur/groupe/tous, proposé).
- ADR-001 remplacé ; ADR-002, 003, 006, 007, 008 révisés.
- Vérifications sourcées : Postfix/milter, licences passerelle, routage et API de signature par plateforme (`docs/research/VERIFICATIONS.md` §12–13 + notes brutes).
- Architecture, plan de POC (passerelle en premier), roadmap, compatibilité, hypothèses, modèle de menaces (T-25 → T-32), audit (R-14 → R-20), registre des licences, questions.

## Ce qui fonctionne
Rien d'exécutable à ce jour (choix délibéré : lever d'abord le risque de la passerelle).

## Faits structurants découverts
1. **Aucun verrou natif universel** dans les logiciels : le vrai blocage est à l'envoi (passerelle) ; dans les logiciels, « bloquer » = réécriture périodique.
2. **Microsoft 365** documente exactement ce modèle (« email add-on service »). Passerelle injoignable ⇒ nouvelles tentatives 24 h puis NDR ⇒ HA obligatoire.
3. **Microsoft recommande le complément Outlook événementiel** pour les signatures et n'a **aucune API Graph** prévue ; `-SignatureHtml` ne marche pas avec les signatures itinérantes.
4. **Google déconseille** de renvoyer vers son relais un mail issu de Gmail ⇒ pour Google, **remise directe + DKIM par la passerelle**.
5. **Postfix ≥ 3.11 coupe la connexion par défaut** si le milter échoue : `milter_default_action = accept` doit être forcé (fail-open), et le diagnostic d'installation doit le vérifier.
6. Aucune bibliothèque milter .NET permissive et maintenue ⇒ implémentation C# du protocole (repli : Go, BSD-2).

## Bloqueurs
- **Q-B02** environnements de test (tenant M365, domaine Google Workspace, plus tard Exchange/Zimbra).
- **Q-B04** domaine public + hôte exposé (port 25, TLS) pour la passerelle de test.
- Sites de documentation officiels non joignables depuis l'environnement (Q-N07) : vérifications via dépôts sources et miroirs.

## Risques principaux
R-14 (passerelle indisponible ⇒ retard), R-15 (DKIM/DMARC), R-16 (contournement anti-boucle), R-18 (exposition Internet refusée), R-19 (marqueur détruit par les éditeurs ⇒ doublons). Détail : `docs/AUDIT_CADRAGE.md` §4.

## Mise à jour (fin de session 2) — recentrage proposé
Le commanditaire n'a **pas de laboratoire**. Proposition (ADR-014, à confirmer) : **V1 = mode poste**, signature forcée directement dans Outlook (complément web, complément COM, agent poste), **sans passerelle** ; la passerelle passe en V2. Un tenant d'essai Microsoft 365 gratuit (1 mois) et un PC Windows suffisent : guide pas à pas `lab/GUIDE_LABO_M365.md`.

## Mise à jour — contrainte « aucune action technique du commanditaire » (ADR-015, accepté)
- Le commanditaire pilote uniquement : pas de labo, pas de tests de son côté.
- L'environnement de développement permet d'installer .NET 10 et Postfix et dispose de Docker : socle et passerelle **testables ici, automatiquement**.
- La validation réelle (Outlook, Microsoft 365, Gmail, Exchange) se fera lors d'une **phase pilote** menée par un tiers (informatique d'un client pilote ou testeur mandaté).

**Prochaine étape (en vigueur)** : sur feu vert, démarrer le socle commun — solution .NET 10, CI, moteur de rendu, règles utilisateur/groupe/tous, paquets signés, puis console et import CSV — puis la passerelle locale.

## Prochaine étape (avant le recentrage, conservée pour l'historique)
Sans attendre les environnements externes :
1. **P1.1** socle du dépôt (solution .NET 10, CI, scan de secrets, SBOM) ;
2. **P1.2 / P1.3** POC 1 (rendu HTML/texte) et POC 6 (paquet signé) ;
3. **P1.4** POC G1 : passerelle locale en conteneurs (Postfix + milter C#), corpus MIME, fail-open, mesures.
Puis, dès Q-B02/Q-B04 levées : POC G2 (Microsoft 365) et G3 (Google Workspace), C1/C2 (remplissage).
