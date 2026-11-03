# Politique de sécurité

## Signaler une vulnérabilité

Tant que le produit n'est pas publié, les vulnérabilités sont signalées en privé au mainteneur du dépôt (fonction « Report a vulnerability » / *private vulnerability reporting* de GitHub, à activer sur le dépôt). Ne pas ouvrir de ticket public.

## Principes de conception (résumé)

- **Le produit ne doit jamais bloquer la messagerie** : fail-open, aucune dépendance réseau dans le traitement d'un mail.
- **Aucun secret en clair** dans Git, le code, les journaux ou un fichier de configuration ordinaire. Stockage : DPAPI (portée machine) ou magasin de certificats Windows avec clés non exportables.
- **Configurations signées** (ECDSA P-256) ; les composants Exchange et postes ne détiennent que des clés publiques.
- **Aucune confiance accordée au client** pour l'enforcement : l'agent Exchange vérifie la signature contre ce qu'il attend (ADR-004).
- **Autorisation côté serveur** pour chaque action ; l'interface ne fait que refléter les droits.
- **Minimisation des données** : pas de corps de mail, pièces jointes ni liste de destinataires dans les journaux.
- **Pas de cryptographie maison** : primitives de la plateforme .NET uniquement.

Le détail est dans `THREAT_MODEL.md` et dans les ADR.

## Versions supportées

Aucune version publiée à ce jour.
