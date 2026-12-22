# Alertes d'état — plan d'implémentation

**Objectif :** prévenir quand un poste ou un serveur choisi ne donne plus signe de vie, puis quand il revient.
**Approche :** une case « Alerter si hors ligne » par poste (désactivée par défaut : un poste de bureau s'éteint chaque soir). Un service du serveur regarde chaque minute les postes cochés ; au bout de 15 minutes hors ligne, il crée une alerte dans le panneau existant (cloche de l'accueil) et envoie un e-mail si l'organisation a renseigné une adresse. Rien ne change côté agent.
**Technos :** `BackgroundService`, EF Core (migrations SQLite et PostgreSQL), `IEmailSenderEx`.

## Contraintes globales
- Build sans avertissement, agents déjà déployés compatibles sans mise à jour.
- Aucune nouvelle dépendance.

## Points de vigilance
- Redémarrage du serveur : tous les postes repassent hors ligne. Le délai court à partir du démarrage, pas du dernier contact.
- Un poste absent longtemps ne donne qu'une alerte, pas une par minute.
- Envoi de mail en panne : l'alerte du panneau existe quand même.
- Le nom du poste vient de l'agent : encodé dans l'e-mail.
- Une alerte n'est visible que des utilisateurs qui ont accès au poste.

## Tâches
1. **Données** : `Device.AlertWhenOffline`, `Device.OfflineAlertedAt`, `Organization.AlertEmail`, migration `Add_OfflineAlerts`. Preuve : le modèle correspond aux migrations, le serveur démarre sur une base existante.
2. **Service** `OfflineAlertService.CheckDevices()`. Preuve : `OfflineAlertServiceTests` (délai, une seule alerte, retour, case décochée, redémarrage, mail en échec, encodage).
3. **Réglages** : case sur la carte et la page du poste, adresse sur la page Organisation, option gardée par la sauvegarde JSON.
4. **Panneau** : relu chaque minute, textes en français ; alertes supprimées avec la durée de conservation des données.
5. **Doc** : guide et historique.

## Laissé de côté
Seuils par poste, disque plein, agent ancien, SMS et webhook : à ajouter si le besoin se confirme.