# Niveaux de droits — plan d'implémentation

**Objectif :** donner à un technicien l'assistance (prise en main, chat, réveil) sans les actions qui touchent plusieurs postes ou les modifient.
**Approche :** un droit par utilisateur, **Complet** (par défaut, comme avant) ou **Assistance**. Un administrateur a toujours tout. Toutes les actions d'un technicien passent par `CircuitConnection` et quelques pages ; l'API par cookie est déjà réservée aux administrateurs. Le droit est relu en base à chaque action.
**Technos :** colonne `RemotelyUser.AssistanceOnly`, règle d'autorisation `FullAccessRequired`.

## Droits
| Action | Complet | Assistance |
|---|---|---|
| Voir ses postes et leurs alertes, prise en main, chat, réveil | oui | oui |
| Terminal, scripts et planifications | oui | non |
| Fichiers du poste, envoi de fichiers, journaux de l'agent | oui | non |
| Modifier la fiche, le groupe, les tags ; restaurer une sauvegarde | oui | non |
| Mettre à jour, désinstaller l'agent, supprimer un poste | oui | non |

## Points de vigilance
- Page restée ouverte pendant une baisse de droits : refus au clic suivant.
- Masquer un bouton ne suffit pas : le refus est côté serveur, l'affichage suit.
- Limite connue : pendant une prise en main, le technicien agit sur le poste comme s'il était devant.

## Tâches
1. Colonne, migration, `HasFullAccess`, `SetAssistanceOnly` limité à l'organisation. Preuve : `DataServiceTests`.
2. Refus dans `CircuitConnection` et les pages. Preuve : `CircuitConnectionTests`, une vérification par action.
3. Colonne « Droits » sur la page Organisation, menus et boutons masqués, guide.