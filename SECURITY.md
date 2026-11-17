# Politique de sécurité

## Signaler une vulnérabilité

Tant que le produit n'est pas publié, les vulnérabilités sont signalées en privé au mainteneur du dépôt (fonction « Report a vulnerability » / *private vulnerability reporting* de GitHub, à activer sur le dépôt). Ne pas ouvrir de ticket public.

## Principes de conception (résumé)

- **Le produit ne doit jamais bloquer la messagerie** : fail-open, aucune dépendance réseau dans le traitement d'un mail.
- **Aucun secret en clair** dans Git, le code, les journaux ou un fichier de configuration ordinaire. Stockage : HSM/KMS du client, TPM, DPAPI ou magasin de certificats Windows selon le mode de déploiement (ADR-006).
- **Configurations signées** (ECDSA P-256) ; passerelles et connecteurs ne détiennent que des clés publiques.
- **Aucune confiance accordée au poste** pour le blocage : la passerelle vérifie la signature contre ce qu'elle attend (ADR-004).
- **Passerelle fermée par défaut** : pas de relais ouvert, émetteurs autorisés uniquement, fail-open sur erreur interne (ADR-011).
- **Autorisation côté serveur** pour chaque action ; l'interface ne fait que refléter les droits.
- **Minimisation des données** : pas de corps de mail, pièces jointes ni liste de destinataires dans les journaux.
- **Pas de cryptographie maison** : primitives de la plateforme .NET uniquement.

Le détail est dans `THREAT_MODEL.md` et dans les ADR.

## Versions supportées

Aucune version publiée à ce jour.
