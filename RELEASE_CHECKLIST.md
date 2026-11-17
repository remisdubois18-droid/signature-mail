# Checklist de release

Une release n'est publiée que si **toutes** les cases applicables sont cochées. Une case non applicable est justifiée par écrit.

## 1. Version et contenu
- [ ] Numéro SemVer attribué ; versions serveur / agent / connecteur / schéma de config / schéma DB consignées
- [ ] `CHANGELOG.md` à jour
- [ ] `COMPATIBILITY.md` à jour avec les **builds exacts testés** (aucune compatibilité non testée)
- [ ] Notes de migration DB + procédure de mise à jour + procédure de retour arrière (`UPGRADE.md`)

## 2. Fonctionnel (cahier §65)
- [ ] Modèles, règles utilisateur/groupe/tous, annuaires, connecteurs de remplissage, passerelle, boîtes partagées, alias, rollback
- [ ] Test d'acceptation §66 rejoué sur chaque canal ; canaux non couverts documentés
- [ ] Test de continuité §67 rejoué
- [ ] Test de panne du filet §68 rejoué (mail envoyé + erreur + alerte)

## 3. Plateformes
- [ ] Microsoft 365 · [ ] Google Workspace · [ ] Exchange on-premise · [ ] autres plateformes déclarées — routage, anti-boucle, DKIM/DMARC et connecteurs rejoués sur chaque environnement déclaré
- [ ] Passerelle : `milter_default_action = accept` vérifié, HA (arrêt d'une instance), contournement d'urgence chronométré, absence de relais ouvert
- [ ] Passerelle : `tools/gateway-e2e.sh` et `tools/gateway-container.sh` verts sur le commit de release ; image de base épinglée revue (mises à jour de sécurité Ubuntu) ; empreinte de l'archive publiée
- [ ] Passerelle : jeton de soumission exigé par défaut ; DKIM vérifié par un récepteur réel (DMARC « pass ») sur chaque plateforme déclarée ; procédure de rotation DKIM rejouée

## 4. Sécurité
- [ ] Authentification, RBAC (matrice rôle × endpoint), secrets (aucun en clair : scan OK), XSS, CSRF, en-têtes
- [ ] Paquets de config signés ; rejet des paquets invalides testé
- [ ] Binaires et installateurs signés (Authenticode) ; checksums SHA-256 publiés
- [ ] SCA sans vulnérabilité critique/haute non traitée (exceptions justifiées et datées)
- [ ] `THREAT_MODEL.md` révisé
- [ ] Journal d'audit vérifié

## 5. Exploitation
- [ ] Installation à blanc réalisée par une personne n'ayant pas participé au développement, avec la seule documentation
- [ ] Mise à jour N-1 → N et retour arrière testés
- [ ] Sauvegarde **et restauration** testées réellement
- [ ] Supervision et alertes vérifiées ; mode dégradé vérifié

## 6. Propriété intellectuelle (cahier §69) — bloquant
- [ ] Tous les composants ont une licence identifiée (fichier LICENSE vérifié pour la version livrée)
- [ ] Aucune dépendance sans licence ; aucune catégorie B/C/D intégrée sans décision écrite
- [ ] Obligations respectées (notices, attributions, textes de licence inclus dans le bundle)
- [ ] Aucun code propriétaire tiers copié ; registre clean-room à jour
- [ ] SBOM (CycloneDX) générée pour cette release et jointe
- [ ] `THIRD_PARTY_COMPONENTS.md` et registre structuré à jour
- [ ] Sources à fournir disponibles lorsque requis

## 7. Artefacts
- [ ] Bundle hors ligne : application, dépendances, installateurs, scripts, documentation, checksums, licences, SBOM
- [ ] Provenance du build enregistrée (commit, environnement, outils et versions)
