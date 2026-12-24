# Amarre — guide complet

[← Retour au README](../README.md)

Ce guide couvre tout le cycle : installation du serveur, déploiement des agents, mises à jour, retour arrière et dépannage.

---

## Sommaire

1. [Ce que le fork ajoute](#1-ce-que-le-fork-ajoute)
2. [Prérequis](#2-prérequis)
3. [Installer le serveur (première fois)](#3-installer-le-serveur-première-fois)
4. [Premier démarrage](#4-premier-démarrage)
5. [Publier et déployer les agents](#5-publier-et-déployer-les-agents)
6. [Installer l'agent sur un poste client](#6-installer-lagent-sur-un-poste-client)
7. [Mettre à jour le serveur](#7-mettre-à-jour-le-serveur)
8. [Mettre à jour les agents](#8-mettre-à-jour-les-agents)
9. [Retour arrière](#9-retour-arrière)
10. [Modifier le code](#10-modifier-le-code)
11. [Dépannage](#11-dépannage)
12. [Référence : configuration](#12-référence--configuration)
13. [Données collectées et conservation](#13-données-collectées-et-conservation)

---

## 1. Ce que le fork ajoute

- Interface web et agents Windows en français.
- .NET 10 LTS, dépendances de sécurité à jour (SQLitePCLRaw 3.50.3).
- Viewer : mode de qualité d'image (Auto / Performance / Qualité), schéma et miniatures des écrans en multi-écran.
- Bouton « Mettre à jour l'agent » sur chaque appareil, page **Sauvegarde** (export/restauration JSON).
- **Actions groupées** sur l'accueil : cocher des postes (ou **Tout sélectionner**) fait apparaître une barre pour les réveiller (Wake-on-LAN, postes hors ligne), mettre à jour leur agent (postes en ligne), les changer de groupe, désinstaller leur agent ou les supprimer. Les deux dernières demandent confirmation. Chaque action ne touche que les postes auxquels l'utilisateur a droit.
  - **Supprimer** efface la fiche et le jeton du poste. Un agent encore installé **ne peut plus se reconnecter** (il garde un jeton que le serveur n'a plus) : le récupérer depuis la page Déploiement, **Postes refusés** ([§11](#11-dépannage)). À réserver aux postes dont l'agent est déjà retiré.
  - **Désinstaller l'agent** l'enlève du poste, puis supprime la fiche. Un poste hors ligne ne reçoit pas l'ordre : son agent reste installé et ne peut plus se reconnecter (même cas que **Supprimer**).
- **Groupe d'appareils par défaut « Tous »** dans chaque organisation, créé avec elle (et par la migration pour les organisations existantes). Il est reconnu par un indicateur en base, pas par son nom.
  - Y entrent : les postes enregistrés sans groupe (installation de l'agent, `POST api/Devices` sans groupe ou avec un groupe inconnu) et les utilisateurs non administrateurs (création, invitation, administrateur rétrogradé). Les non-admins voient donc ces postes et reçoivent leurs alertes.
  - Depuis **Organisation**, l'admin retire un poste ou un utilisateur de « Tous » comme d'un autre groupe. Un poste qui n'est plus dans aucun groupe n'est visible que des administrateurs, alertes comprises. Une reconnexion de l'agent ne le remet pas dans « Tous ».
  - « Tous » ne peut pas être supprimé (il est marqué « par défaut » dans la liste des groupes).
  - À la mise à jour, la migration fait de même pour l'existant : un groupe déjà nommé « Tous » devient le groupe par défaut, sinon il est créé ; les postes sans groupe et les utilisateurs non admins y sont ajoutés.
- Agents Linux ARM64 (Raspberry Pi…) en plus de Windows, Linux x64 et macOS.
- **Mises à jour d'agent signées** (agents 1.28 et plus) : l'agent n'installe un paquet et son script que s'ils figurent, avec la bonne empreinte SHA-256, dans un manifeste signé par une clé qui n'est pas sur le serveur. Un serveur ou un volume `content` compromis ne peut pas pousser d'agent piégé par la mise à jour automatique ([§5.5](#55-signature-des-mises-à-jour)).
- **Durée de fonctionnement** sur chaque carte de l'accueil (« Allumé depuis », orange à 7 jours, rouge à 30), compteur et filtre « Allumé ≥ 7 j », tri par dernier démarrage. Même valeur que le gestionnaire des tâches : un arrêt avec le démarrage rapide de Windows ne la remet pas à zéro, seul un redémarrage le fait. Agents 1.27 et plus.
- **Droits des techniciens** : page **Organisation**, colonne **Droits**. **Complet** (par défaut, comme avant) ou **Assistance** : prise en main, chat et réveil seulement, sur les postes de ses groupes ; ni terminal, ni scripts, ni fichiers du poste, ni modification, mise à jour ou suppression. Le refus est appliqué par le serveur, même sur une page déjà ouverte. Pendant une prise en main, le technicien agit sur le poste comme s'il était devant. Un administrateur a toujours tous les droits.
- **Inventaire** : fabricant, modèle, numéro de série et processeur sur la page du poste (agents 1.29 et plus, Windows et Linux), recherche par modèle ou numéro de série sur l'accueil, export CSV de tous les postes visibles depuis **Sauvegarde**. Pour les logiciels installés, utiliser le script de la bibliothèque ou un outil d'inventaire dédié.
- **Vieux postes** : compteur et filtre **Silencieux ≥ 30 j** sur l'accueil. Rien n'est supprimé tout seul : cocher les postes voulus, puis **Supprimer** (un agent encore installé devient un poste refusé).
- **Durée de connexion** : 12 heures sans activité, 7 jours avec **Se souvenir de moi**. Les connexions ouvertes avant la mise à jour gardent leur ancienne durée (14 jours).
- **Alertes d'état** : cocher **Alerter si hors ligne** sur la carte ou la page d'un poste (désactivé par défaut : à réserver aux serveurs et aux postes toujours allumés). Après 15 minutes sans nouvelles, une alerte apparaît dans le panneau (cloche de l'accueil) de chaque utilisateur qui a accès au poste, puis une autre à son retour. Pour les recevoir aussi par e-mail : page **Organisation**, **Adresse e-mail des alertes d'état** (réglages SMTP à vérifier avec l'e-mail de test). Après un redémarrage du serveur, les 15 minutes repartent de zéro. Aucune mise à jour d'agent nécessaire. Les alertes sont supprimées avec la durée de conservation des données.
- **Explorateur de fichiers du poste** : onglet **Fichiers** de la page du poste (ou **Fichiers du poste** dans les actions de la carte). Parcourir les dossiers, télécharger un fichier (100 Mo au plus), envoyer des fichiers dans le dossier ouvert (un nom déjà pris devient « nom (2) »). Tout passe par l'agent, rien ne s'affiche sur le poste ; chaque téléchargement et envoi est noté dans le journal du serveur. Agents 1.27 et plus.
- **Bibliothèque de scripts** : onglet **Scripts enregistrés**, bouton **Ajouter la bibliothèque Amarre** (administrateurs). Ajoute des scripts prêts à l'emploi dans le dossier public « Bibliothèque Amarre » (durée de fonctionnement et redémarrage en attente, redémarrage dans 10 minutes avec message et annulation, nettoyage des fichiers temporaires de plus de 7 jours, réparation de Windows Update, espace disque, logiciels installés, BitLocker, administrateurs locaux, gpupdate, cache DNS, et deux scripts Linux). Un script déjà présent n'est pas écrasé : un nouveau clic n'ajoute que les manquants.
- **Copier-coller direct** pendant la prise en main :
  - **Ctrl+V** dans le viewer colle le texte copié sur ton PC dans l'application distante ;
  - **Ctrl+C** sur le poste distant envoie le texte dans ton presse-papier ;
  - texte uniquement (les fichiers passent par le transfert de fichiers) ;
  - le presse-papier local n'est jamais lu en tâche de fond ;
  - le bouton du bandeau (« taper le presse-papier ») reste disponible en secours.
- **Clavier AZERTY** : les caractères AltGr (`@ # { } [ ] | \ €`…) et le pavé numérique sont tapés en Unicode sur le poste distant (correctif viewer, v1.5 et v1.6).
- Agents publiés automatiquement pour **Windows x64 et x86, Linux x64** (prise en main, en français) et **macOS x64/arm64** (agent seul : scripts et terminal, Remotely n'a pas d'appli de prise en main sur Mac).
- **Noms hérités de Remotely** : le conteneur `remotely`, les dossiers `/srv/remotely`, la base `Remotely.db`, les variables `Remotely_…`, le service et les fichiers des agents (`Remotely_Service`, `Remotely-Win-x64.zip`…) gardent leur nom. Les renommer casserait les installations existantes et la mise à jour automatique des agents.

## 2. Prérequis

| Où | Quoi |
|---|---|
| Serveur | Linux avec Docker, un reverse proxy HTTPS (BunkerWeb, Nginx Proxy Manager, Caddy…) |
| Poste de build Windows | SDK .NET 10, Git, Node.js (pour recompiler le viewer TypeScript) |

Le serveur n'a pas besoin de .NET : la compilation se fait dans un conteneur SDK.

> **HTTPS obligatoire** : le copier-coller utilise l'API Clipboard du navigateur, qui ne fonctionne qu'en HTTPS.

## 3. Installer le serveur (première fois)

Deux méthodes pour obtenir l'image. Elles donnent le même conteneur, avec les mêmes dossiers et la même configuration :

| | A. Image GitHub (recommandé) | B. Build à la main |
|---|---|---|
| Image | `ghcr.io/jeremychn/amarre:X.Y`, compilée par GitHub Actions, publiée après essai ([§7.1](#71-méthode-a--image-depuis-github-recommandé)) | `amarre:X.Y`, compilée sur le serveur |
| Il faut | Docker | Docker + le dépôt cloné (le SDK .NET tourne dans un conteneur) |
| Quand | Cas normal | Commit pas encore tagué, test, GitHub Actions indisponible |

Faire **3.1 ou 3.2**, puis 3.3 à 3.5 dans les deux cas.

### 3.1 Méthode A : image depuis GitHub (ghcr.io)

1. **Récupérer l'image** : la version à prendre est le dernier tag `vX.Y` de la page **Releases** du dépôt (l'image porte le numéro sans le `v`, par exemple `1.29`).
   ```bash
   docker pull ghcr.io/jeremychn/amarre:X.Y
   ```

### 3.2 Méthode B : build à la main sur le serveur

```bash
git clone https://github.com/jeremychn/amarre.git ~/amarre
cd ~/amarre

rm -rf Server/bin/publish
docker run --rm -v "$PWD":/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 \
  dotnet publish Server/Server.csproj -c Release -o Server/bin/publish \
  -p:TypeScriptCompileBlocked=true

docker build -f Server/Dockerfile -t amarre:X.Y .
```

- `-p:TypeScriptCompileBlocked=true` est **obligatoire** : l'image SDK n'a pas Node. Les `.js` du viewer sont déjà compilés dans le dépôt.
- Vérifier après le publish : `ls Server/bin/publish/Remotely_Server.dll`
- Incrémenter le tag à chaque version (`1.1`, `1.2`…) et **garder les anciennes images** pour le retour arrière.

### 3.3 Préparer les dossiers de données

```bash
DATA=/srv/remotely                              # à adapter
IMG=ghcr.io/jeremychn/amarre:X.Y           # méthode B : amarre:X.Y
mkdir -p $DATA/content

# Scripts Install-* : copiés depuis l'image (valable pour les deux méthodes)
docker create --name remotely-tmp $IMG
docker cp remotely-tmp:/app/wwwroot/Content/. $DATA/content/
docker rm remotely-tmp

# L'application tourne en utilisateur non-root (UID 1654) : les dossiers de données doivent lui appartenir.
sudo chown -R 1654:1654 $DATA
```

| Dossier hôte | Dans le conteneur | Contenu |
|---|---|---|
| `$DATA` | `/app/AppData` | Base SQLite, logs, enregistrements, **clés de session** (`DataProtection-Keys`) |
| `$DATA/content` | `/app/wwwroot/Content` | Agents et installeurs servis aux postes |

Les clés de session sont rangées dans `$DATA/DataProtection-Keys` (dans le volume `AppData`) : plus de volume `keys` séparé. Sans elles, les sessions seraient invalidées à chaque recréation du conteneur.

Les agents s'ajoutent dans `content` à l'étape [§5](#5-publier-et-déployer-les-agents). Ce dossier masque celui de l'image : les scripts `Install-*` doivent y être aussi (copiés ci-dessus, et inclus dans `Content.zip`).

### 3.4 Lancer le conteneur

Exemple `docker-compose.yml` :

```yaml
services:
  remotely:
    image: ghcr.io/jeremychn/amarre:X.Y   # méthode B : amarre:X.Y
    container_name: remotely
    restart: unless-stopped
    ports:
      - "5000:5000"
    volumes:
      - /srv/remotely:/app/AppData                      # = $DATA (doit appartenir à l'UID 1654)
      - /srv/remotely/content:/app/wwwroot/Content
    environment:
      - ASPNETCORE_ENVIRONMENT=Production
      - ASPNETCORE_HTTP_PORTS=5000
      - TZ=Europe/Paris
      - Remotely_ApplicationOptions__DbProvider=SQLite
      - Remotely_ConnectionStrings__SQLite=Data Source=/app/AppData/Remotely.db
      # Passerelle du réseau Docker du conteneur : docker network inspect <réseau> (exemple : 172.28.0.1)
      - Remotely_ApplicationOptions__DockerGatewayIp=172.28.0.1
```

```bash
docker compose up -d
docker logs -f remotely
```

On peut aussi créer le conteneur depuis Portainer avec les mêmes volumes et variables :

- méthode A : registre **ghcr.io**, image `jeremychn/amarre:X.Y` ;
- méthode B : image `amarre:X.Y`, **Always pull the image** décoché (l'image n'existe que sur le serveur).

**Choisir un seul outil** (compose ou Portainer) et s'y tenir, sinon l'autre devient périmé.

### 3.5 Reverse proxy


Publier `http://<serveur>:5000` en HTTPS. Le proxy doit transmettre `X-Forwarded-Proto`, `X-Forwarded-Host`, `X-Forwarded-For` et les **WebSockets** (SignalR).

Le serveur n'accepte ces en-têtes que depuis loopback et la passerelle Docker (`DockerGatewayIp`). Si le proxy est sur une autre machine, ajouter son IP dans `KnownProxies` (page **Config. serveur**). En dernier recours : `Force Client HTTPS`.

> Avec `DockerGatewayIp`, le port 5000 ne doit être joignable que par le proxy : une requête directe peut arriver par la passerelle Docker et annoncer l'adresse de son choix. Proxy sur la même machine : écrire `127.0.0.1:5000:5000` dans `ports`. Proxy ailleurs : filtrer le port 5000 au pare-feu.

**Nginx, Nginx Proxy Manager** (onglet *Advanced* de l'hôte) : ajouter ces deux lignes avant de déposer de nouveaux agents.

```nginx
proxy_read_timeout 1h;
proxy_max_temp_file_size 0;
```

Le serveur sert 10 mises à jour d'agent à la fois (`MaxConcurrentUpdates`), les autres postes attendent. Sans la première ligne, le proxy coupe cette attente (504 au bout de 60 ou 90 s). Sans la seconde, il copie chaque paquet (150 Mo) sur son disque pour chaque poste et les sert tous en même temps : disque et réseau saturés.

## 4. Premier démarrage

1. Ouvrir le site en HTTPS et cliquer sur **S'inscrire**.
2. Ce premier compte est administrateur du serveur et de l'organisation.
3. L'inscription se ferme ensuite automatiquement (`MaxOrganizationCount` = 1).
4. Dans **Config. serveur**, régler au minimum `Require2FA`, `DataRetentionInDays`, `RemoteControlNotifyUser`, et le SMTP si besoin (voir [§12](#12-référence--configuration)).

## 5. Publier et déployer les agents

Les agents ne sont **ni dans le dépôt ni dans l'image** (exclus par `.gitignore`) : ils sont compilés par GitHub Actions et servis depuis le dossier `content` du serveur.

### 5.1 Ce que produit la release

Les agents sont compilés avec la version de test ([§7.1](#71-méthode-a--image-depuis-github-recommandé)), **seulement si leur code a changé** depuis la dernière version publiée (`Agent`, `Desktop.*`, `Shared`, `Directory.Build.props`, scripts d'installation). Sinon la release sort « (agents inchangés) », sans fichier.

Version des agents = celle de la release qui les recompile (`X.Y`, comme le serveur) : un serveur plus récent peut servir des agents d'une version précédente si leur code n'a pas changé depuis. La release contient un seul fichier, **`Content.zip`**, à l'image du dossier `content` :

| Fichier | Rôle |
|---|---|
| `Remotely-Win-x64.zip`, `Remotely-Win-x86.zip` | Agent Windows installé (service + appli Desktop) |
| `Remotely-Linux.zip`, `Remotely-Linux-arm64.zip` | Agent Linux x64 / ARM64 (Raspberry Pi…) installé |
| `Remotely-MacOS-x64.zip`, `Remotely-MacOS-arm64.zip` | Agent macOS (sans prise en main) |
| `Win-x64/`, `Win-x86/Remotely_Desktop.exe` | Client Windows portable (assistance ponctuelle) |
| `Linux-x64/Remotely_Desktop` | Client Linux portable |
| `Install-*.ps1`, `Install-*.sh` | Installeurs (le serveur y injecte son URL et l'organisation) |
| `AgentVersion.txt` | Version des agents servis, lue par le serveur pour le témoin « agent obsolète » |
| `Manifest.txt` | SHA-256 de chaque fichier ci-dessus, signé par la clé du projet : les agents le vérifient avant toute mise à jour ([§5.5](#55-signature-des-mises-à-jour)) |

Agents **sans signature Authenticode** (Windows affiche « éditeur inconnu ») ; seul le manifeste est signé. macOS non testé (un Mac arm64 peut refuser un binaire non signé).

### 5.2 Déployer sur le serveur

Script `Utilities/maj-agents.sh` : télécharge `Content.zip` et le décompresse dans `content`, après sauvegarde dans `content.bak-<date>`. Aucun redémarrage du conteneur.

Une seule fois, en root :

```bash
apt install -y unzip curl python3
```

Récupérer le script en clonant le dépôt :

```bash
git clone https://github.com/jeremychn/amarre.git ~/amarre
```

Ou sans cloner le dépôt :

```bash
curl -fsSL https://raw.githubusercontent.com/jeremychn/amarre/main/Utilities/maj-agents.sh \
  -o ~/maj-agents.sh && chmod +x ~/maj-agents.sh
```

À chaque release (depuis `~/amarre`, ou avec `~/maj-agents.sh`) :

```bash
cd ~/amarre && git pull
./Utilities/maj-agents.sh                  # tout, dernière release
GARDER_WIN64=1 ./Utilities/maj-agents.sh   # tout sauf les agents Windows x64
./Utilities/maj-agents.sh v1.29            # une release précise
DEST=/autre/content ./Utilities/maj-agents.sh   # autre dossier
```

Sans argument : la dernière release qui contient `Content.zip`. **`GARDER_WIN64=1`** évite de changer `Remotely-Win-x64.zip`, donc de déclencher la mise à jour de tous les postes Windows quand seules les autres plateformes changent. Le nouveau `Manifest.txt` ne correspond alors plus à l'ancien zip Windows : un agent Windows 1.28 ou plus qu'on force à se mettre à jour (**Mettre à jour l'agent**) refuse, et c'est voulu. Il se mettra à jour avec la prochaine release complète.

### 5.3 Build local (sans GitHub)

Sur le poste de build Windows, à la racine du dépôt (mêmes commandes que la release, ici Windows x64 seul) :

```powershell
git pull
$V = (Get-Content .\VERSION -Raw) -replace '[^0-9.]', ''
$P = ".\Agent\bin\publish\win-x64"
Remove-Item $P -Recurse -Force -ErrorAction SilentlyContinue

dotnet publish /p:Version=$V /p:FileVersion=$V --runtime win-x64 --self-contained -c Release -o $P .\Agent
dotnet publish /p:Version=$V /p:FileVersion=$V -p:PublishProfile=packaged-win-x64 -c Release .\Desktop.Win
dotnet publish /p:Version=$V /p:FileVersion=$V -p:PublishProfile=desktop-win-x64 -c Release .\Desktop.Win
Compress-Archive -Path "$P\*" -DestinationPath .\Server\wwwroot\Content\Remotely-Win-x64.zip -Force
[IO.File]::WriteAllText("$PWD\Server\wwwroot\Content\AgentVersion.txt", $V)
```

Autres plateformes : `--runtime win-x86 | linux-x64 | osx-x64 | osx-arm64` pour l'agent, profils `packaged-win-x86` / `desktop-win-x86` (`Desktop.Win`) et `packaged-linux-x64` / `desktop-linux-x64` (`Desktop.Linux`). Tout sort dans `Server\wwwroot\Content`.

Copie sur le serveur :

```powershell
scp .\Server\wwwroot\Content\Remotely-Win-x64.zip root@<serveur>:/srv/remotely/content/
scp .\Server\wwwroot\Content\Win-x64\Remotely_Desktop.exe root@<serveur>:/srv/remotely/content/Win-x64/
scp .\Server\wwwroot\Content\AgentVersion.txt root@<serveur>:/srv/remotely/content/
```

`scp` est dans `C:\Program Files\Git\usr\bin\` s'il n'est pas dans le PATH.

### 5.4 Instance aux agents signés

Une instance qui sert ses propres agents signés ne passe **pas** par `maj-agents.sh` : il remplacerait les agents signés par ceux, non signés, de la release. À chaque release qui contient `Content.zip` :

1. **Serveur d'abord** ([§7](#7-mettre-à-jour-le-serveur)).
2. **Signer**, sur le poste Windows qui a le certificat de signature de code (magasin de l'utilisateur, `Cert:\CurrentUser\My`), le SDK .NET 10 et une copie du dépôt. Une fois pour toutes, créer la clé de l'instance ([§5.5](#55-signature-des-mises-à-jour)) et la ranger dans le gestionnaire de mots de passe :

   ```powershell
   cd <dépôt>
   dotnet run Utilities/amarre-maj.cs -- cle <chemin>\amarre-maj-instance
   ```

   **Parc déjà en 1.28 ou plus** : ses agents ne connaissent pas cette nouvelle clé et refusent tout ce qu'elle signe (« signature invalide ou clé inconnue »), tant qu'ils n'ont pas `cles-maj.pub` dans leur dossier (posé par GPO, par exemple). Garder la clé qui a signé leur version actuelle.

   Puis, à chaque release, télécharger `Content.zip` depuis la page de la release et, dans son dossier :

   ```powershell
   powershell -ExecutionPolicy Bypass -File <dépôt>\Utilities\Sign-Remotely.ps1 -Content .\Content.zip -Cle <chemin>\amarre-maj-instance.pem
   ```

   Une seule commande, qui fait tout sur place dans `.\content` (décompressé à côté du zip) :
   - signe en Authenticode, avec le certificat de signature de code le plus récent et horodatage, les exe/dll de `Remotely-Win-x64.zip` qui ne le sont pas (le runtime .NET l'est déjà) et `Win-x64\Remotely_Desktop.exe` ;
   - ajoute au zip de l'agent la clé publique de l'instance (`cles-maj.pub`, lue à côté du `.pem`) : les postes acceptent ainsi le manifeste de l'instance pour les mises à jour suivantes ;
   - écrit `Manifest.txt`, signé avec la clé de l'instance (mot de passe demandé). Le zip re-signé n'a plus l'empreinte du manifeste de la release : sans ce nouveau manifeste, les agents 1.28 et plus refuseraient la mise à jour.

   Il s'arrête à la première erreur ; relancé sur le même dossier (`-Content .\content`), il ne re-signe que ce qui ne l'est pas. Le script n'est pas signé : `-ExecutionPolicy Bypass` le laisse passer sans changer la stratégie du poste.

   Restent sans Authenticode, c'est voulu : `Install-Remotely.ps1` (le serveur le modifie au téléchargement) et les agents x86, Linux et macOS.

3. **Déposer** sur le serveur. Depuis le poste :

   ```powershell
   scp -r .\content <serveur>:/tmp/content-signe
   ```

   Puis sur le serveur, en root (sauvegarde, puis remplacement) :

   ```bash
   C=/srv/remotely/content            # dossier monté sur /app/wwwroot/Content
   cp -a $C $C.bak-$(date +%Y%m%d-%H%M)
   cp -a /tmp/content-signe/. $C/ && rm -rf /tmp/content-signe
   ```

4. **Vérifier** : les postes se mettent à jour seuls dans les 6 h ([§8](#8-mettre-à-jour-les-agents)). Pour contrôler tout de suite, forcer un poste (**Mettre à jour l'agent**) : il revient sur la nouvelle version, sans alerte SmartScreen, et Propriétés → **Signatures numériques** de l'exécutable affiche le certificat.

Retour arrière : remettre `content.bak-<date>`. Les agents 1.28 et plus refusent une version plus ancienne que la leur ([§9](#9-retour-arrière)).

### 5.5 Signature des mises à jour

Depuis la 1.28, avant de lancer un installeur, l'agent télécharge `Content/Manifest.txt` et vérifie :

1. la signature (ECDSA P-256) : une des **clés publiques compilées dans l'agent** (`Shared/Helpers/UpdateManifest.cs`), ou une clé de `cles-maj.pub` dans son dossier d'installation (clé d'une instance qui re-signe, livrée par un paquet déjà vérifié) ;
2. l'empreinte SHA-256 du zip **et** du script d'installation téléchargés : le script tourne en SYSTEM ou en root, il compte autant que le zip ;
3. la version du manifeste, qui doit être **au moins celle de l'agent** : un ancien paquet signé, qui a une faille connue, ne remplace pas un agent récent.

Si un seul point échoue, l'agent ne lance rien, note « Mise à jour refusée : <motif> » dans son journal et réessaie 24 h plus tard. Manifeste absent = refus. Linux et macOS : l'agent prend le script brut (`/Content/Install-*.sh`, celui du manifeste) et y écrit lui-même l'URL du serveur et l'organisation, comme le faisait le serveur.

**Ce que ça couvre, et pas** : le volume `content` modifié, un serveur compromis qui veut installer un agent piégé (qui resterait en place), une interception réseau. Un serveur compromis *en direct* garde par contre les fonctions normales d'Amarre (scripts, terminal, prise en main) sur les postes connectés : la signature ne remplace pas la protection du serveur.

**Clés du projet** (deux clés publiques compilées dans l'agent) :

| Clé | Où est la clé privée | Rôle |
|---|---|---|
| principale | secret GitHub `AMARRE_UPDATE_KEY` (PEM) + gestionnaire de mots de passe | signe `Manifest.txt` à chaque version de test (`release.yml`) |
| secours | gestionnaire de mots de passe seulement, hors ligne | remplace la principale si elle est perdue ou volée |

Sans le secret, la release échoue au lieu de publier des agents sans manifeste. Le poser une fois, depuis le dossier qui contient la clé :

```powershell
gh secret set AMARRE_UPDATE_KEY --repo jeremychn/amarre --body (Get-Content .\amarre-maj-principale.pem -Raw)
```

Créer une clé (SDK .NET 10, depuis la racine du dépôt). Le `.pem` est **secret** : gestionnaire de mots de passe, jamais dans le dépôt ; le `.pub` est public :

```powershell
dotnet run Utilities/amarre-maj.cs -- cle amarre-maj-instance                             # chiffrée, mot de passe demandé
dotnet run Utilities/amarre-maj.cs -- cle amarre-maj-principale --sans-mot-de-passe   # pour un secret GitHub
```

**Instance qui re-signe ses agents** ([§5.4](#54-instance-aux-agents-signés)) : elle a sa propre clé (pas celle du projet, qui protège aussi les autres instances), créée une fois et chiffrée par mot de passe (`amarre-maj-instance.pem` dans le gestionnaire de mots de passe de l'instance). Si elle est perdue : déposer le `Content.zip` de la release tel quel (signé par la clé du projet, toujours acceptée), puis créer une nouvelle clé et reprendre §5.4. Les postes perdent juste l'Authenticode le temps d'une release.

**Clé perdue ou volée** :
- **principale perdue** : signer avec la secours (`signer <dossier> amarre-maj-secours.pem`, ou mettre la secours dans le secret le temps d'une release). Dans la release suivante, une nouvelle paire remplace l'ancienne dans `UpdateManifest.cs`.
- **principale volée** : pareil, au plus vite. Les agents pas encore à jour lui font confiance jusqu'à leur mise à jour.
- **les deux perdues** : plus aucune mise à jour automatique. Poser sur chaque poste le fichier vide `AutoriserMajNonSignee` dans le dossier de l'agent (GPO, `Invoke-Command`, ou à la main), puis forcer la mise à jour : elle passe une fois sans vérification et l'agent efface le fichier. Ou réinstaller l'agent (GPO, `Install-Remotely.ps1`).

**Transition** : les agents 1.27 et moins ne vérifient rien. Ils installent la 1.28 comme avant, sans contrôle ; c'est la 1.28 qui vérifie les mises à jour suivantes. Pour un poste 1.28 ou plus, la seule exception est le fichier `AutoriserMajNonSignee` : il ne peut être posé que par un administrateur du poste, ne sert qu'une fois, et l'agent le note dans son journal.

## 6. Installer l'agent sur un poste client

- **Installation permanente** : sur le site, page **/deploy**, télécharger l'installeur de la plateforme (Windows x64/x86, Linux, macOS) et le lancer en administrateur (ou `sudo` pour les `.sh`). L'appareil apparaît dans la liste.

### 6.1 Secret d'enrôlement (facultatif, recommandé)

Par défaut, un poste inconnu s'enrôle avec le seul identifiant d'organisation. Pour exiger en plus un secret partagé (un attaquant qui connaît l'identifiant d'organisation ne peut alors plus enrôler de poste) :

1. Page **Déploiement** : relever le **secret d'enrôlement de l'organisation** (bouton **Changer** pour en tirer un nouveau). Les commandes d'installation de cette page le portent déjà.
2. Déploiement par script plutôt que par copier-coller (par exemple une **GPO** qui lance `Install-Remotely.ps1`) : ajouter le secret à l'appel.
   - Windows : `powershell -ExecutionPolicy Bypass -File <chemin>\Install-Remotely.ps1 -EnrollmentSecret <secret>`
   - Linux/macOS : `sudo EnrollmentSecret=<secret> /tmp/Install-Remotely.sh`
   - Le secret **n'est jamais** dans le script téléchargé anonymement ; il n'est passé qu'à l'exécution. Il ne sert qu'à la première connexion d'un poste inconnu.
3. Une fois **tous** les déploiements recoupés pour porter le secret : **Config. serveur** → cocher **« Exiger le secret d'enrôlement pour les nouveaux postes »**. Les postes déjà enrôlés ne sont pas touchés. Tant que la case n'est pas cochée, le secret est accepté mais pas exigé (déploiement sans coupure).

Changer le secret (bouton **Changer**) oblige à recouper les déploiements : les postes déjà enrôlés continuent de fonctionner, mais un nouveau poste devra porter le nouveau secret.
- **Assistance ponctuelle** : envoyer le client portable, téléchargé depuis la page Déploiement (`Assistance.exe` sous Windows, `Assistance` sous Linux) ; l'utilisateur le lance et communique le code de session. Au téléchargement, le serveur inscrit son adresse et l'organisation **à la fin du fichier** : on peut le renommer librement. Sur un exe signé, ces données vont dans la table de signature, qui est exclue de l'empreinte signée : la signature reste valide (sauf sur un poste qui active `EnableCertPaddingCheck`, désactivé par défaut). Les clients téléchargés avant la 1.28 (`Remotely_Desktop[…].exe`) lisent toujours l'adresse dans leur nom.
- **Fichiers envoyés au poste** (bouton « Envoyer un fichier » de la carte) : rangés dans le dossier `SharedFiles` de l'agent (`C:\Program Files\Remotely\SharedFiles` sous Windows, `/usr/local/bin/Remotely/SharedFiles` sous Linux et macOS), réservé à SYSTEM et aux administrateurs (root sous Linux et macOS) : l'utilisateur du poste n'y a pas accès, un script lancé depuis la console peut les déplacer. Les installeurs vident ce dossier à chaque réinstallation ou mise à jour de l'agent. Les agents antérieurs écrivaient dans le dossier temporaire du système (`RemotelySharedFiles`).

### 6.2 Déploiement Windows par GPO

Installer l'agent sur un parc Windows en domaine avec un **script de démarrage** (Configuration ordinateur). Le script tourne en SYSTEM, sans fenêtre, avant l'ouverture de session.

**1. Le script.** Déposer `Install-Remotely.ps1` dans le dossier de la GPO (`...\Machine\Scripts\Startup`) et, à côté, un `Install-Amarre.bat` :

```bat
@echo off
set SRC=\\<domaine>\SysVol\<domaine>\Policies\{<GUID de la GPO>}\Machine\Scripts\Startup
if exist "%ProgramFiles%\Remotely\Remotely_Agent.exe" (
  sc query Remotely_Service >nul 2>&1 && exit /b 0
)
powershell.exe -ExecutionPolicy Bypass -NoProfile -File "%SRC%\Install-Remotely.ps1" -Quiet -ServerUrl "https://<serveur>" -OrganizationId "<identifiant d'organisation>" -EnrollmentSecret "<secret>"
```

- **`-ServerUrl` et `-OrganizationId` sont obligatoires** si le `.ps1` n'a pas été téléchargé depuis le serveur (copie prise dans le dépôt ou dans le volume `content`) : sans eux, le script s'arrête et note `Required parameters are missing` dans son journal. Le script téléchargé par le lien **Installeur PowerShell Windows** les porte déjà, mais les passer quand même évite la panne si quelqu'un remet une copie brute. `-ServerUrl` : avec `https://`, sans `/` final. L'identifiant d'organisation et le secret sont sur la page **Déploiement**.
- **Le test en tête du `.bat`** évite une réinstallation à chaque démarrage : un script de démarrage tourne à chaque boot. Les mises à jour passent ensuite par l'agent lui-même ([§8](#8-mettre-à-jour-les-agents)) ; pour réinstaller un poste, supprimer le service (`sc delete Remotely_Service`) et redémarrer.
- Il n'y a pas de paramètre `-install` : un paramètre inconnu fait échouer PowerShell avant le démarrage du script.

**2. La GPO.** Configuration ordinateur → Stratégies → Paramètres Windows → Scripts → **Démarrage** → onglet **Scripts** → ajouter `Install-Amarre.bat`. Lier la GPO à l'OU des postes.

**3. Smart App Control (Windows 11).** Sur un Windows 11 installé à neuf, le **Contrôle intelligent des applications** peut être actif et bloquer `Remotely_Agent.exe` (« nous n'avons pas pu vérifier son éditeur ») : les agents de la release ne sont pas signés Authenticode, et une signature par une autorité **interne** (AD CS) ne suffit pas, Smart App Control ne reconnaît que les autorités publiques et la réputation Microsoft. Il n'existe pas d'exception par application. Deux solutions :

- le désactiver par GPO (le réglage courant sur un parc géré) : Configuration ordinateur → Préférences → Paramètres Windows → **Registre**, action **Mettre à jour**, `HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\CI\Policy`, valeur `VerifiedAndReputablePolicyState` (REG_DWORD) = `0`. Pris en compte au redémarrage ; `(Get-MpComputerStatus).SmartAppControlState` doit alors afficher `Off`. Une fois désactivé, il ne se réactive pas seul ;
- signer les agents avec un certificat de signature de code d'une **autorité publique** ([§5.4](#54-instance-aux-agents-signés)).

Ces blocages n'apparaissent pas dans l'historique de protection de Defender : les chercher dans le journal `Microsoft-Windows-CodeIntegrity/Operational` (événements 3033, 3077).

**4. Client d'assistance sur le bureau.** Plutôt que copier l'exe sur chaque poste, le déposer sur un partage et poser un **raccourci** par GPO : remplacer le fichier sur le partage suffit à mettre tout le parc à jour.

- Télécharger le client depuis la page **Déploiement** de son serveur (il porte l'adresse du serveur et l'organisation, voir plus haut) ; un `Remotely_Desktop.exe` pris dans le zip des agents ne les a pas.
- Partage : lecture pour les utilisateurs, écriture réservée aux administrateurs.
- Configuration ordinateur → Préférences → Paramètres Windows → **Raccourcis** : action **Mettre à jour**, emplacement **Bureau de tous les utilisateurs**, cible `\\<serveur-de-fichiers>\<partage>\Assistance.exe`.
- Cible par **nom court** (`\\serveur\...`) : un chemin par adresse IP ou par nom complet (avec des points) est classé en zone Internet, et chaque lancement affiche « Voulez-vous exécuter ce fichier ? ». Sinon, ajouter le serveur à la zone Intranet par GPO (Composants Windows → Internet Explorer → Panneau de configuration Internet → Page Sécurité → **Liste des attributions de sites aux zones**, valeur `1`). Avec une IP, l'authentification passe aussi en NTLM au lieu de Kerberos.
- Remplacer l'exe en dehors des heures d'usage : un client ouvert verrouille le fichier.

**Vérifier sur un poste** : `C:\Windows\Temp\Remotely_Install.txt` (journal du script, `%TEMP%` de SYSTEM) doit finir par `Install completed.`, et le service **Remotely_Service** doit être démarré.

## 7. Mettre à jour le serveur

Mêmes deux méthodes qu'à l'installation ([§3](#3-installer-le-serveur-première-fois)).

> **Migration vers le conteneur non-root (une seule fois, en venant d'une version antérieure à la 1.27).** Depuis la 1.27, l'application tourne en utilisateur **non-root** (UID 1654). Un volume de données existant appartient à root : le conteneur ne pourra pas y écrire (« attempt to write a readonly database ») tant qu'on ne l'a pas donné à l'application. Avant de relancer :
>
> 1. `docker compose down` (ou arrêter le conteneur).
> 2. Conserver les clés de session existantes (sinon tout le monde est déconnecté une fois) : `sudo mkdir -p /srv/remotely/DataProtection-Keys && sudo cp -a /srv/remotely/keys/. /srv/remotely/DataProtection-Keys/ 2>/dev/null || true` (si un volume `keys` existait).
> 3. `sudo chown -R 1654:1654 /srv/remotely`
> 4. Retirer du `docker-compose.yml` la ligne de volume `.../keys:/root/.aspnet/DataProtection-Keys` (les clés sont désormais dans le volume `AppData`).
> 5. `docker compose up -d` puis vérifier les journaux.
>
> Sans l'étape 2, les clés sont régénérées : les utilisateurs se reconnectent une fois, sans autre conséquence.

### 7.1 Méthode A : image depuis GitHub (recommandé)

**Publier** se fait en deux boutons de l'onglet **Actions**, avec un essai entre les deux. On publie exactement ce qui a été testé, sans recompiler.

1. Changer le fichier `VERSION` (`X.Y` ou `X.Y.Z`) et pousser sur `main`. Rien ne se publie tout seul.
2. **Version de test** → **Run workflow** (~20 min) :
   - lance les contrôles de `build.yml` (zéro warning, zéro paquet vulnérable, tests, démarrage du serveur, image analysée par Grype) : rien ne sort s'ils échouent ;
   - pousse l'image `ghcr.io/jeremychn/amarre:X.Y-test`, sans toucher à `latest` ;
   - crée la pré-version `test-X.Y`, avec `Content-test.zip` si les agents ont changé.
3. Essayer sur une **instance de test** : serveur, base et dossier `content` séparés, postes sans agent de production. Agents : `DEST=<content de test> ./Utilities/maj-agents.sh test-X.Y`. Essai raté : corriger sur `main` et relancer **Version de test**, qui remplace la précédente. Un agent qui a déjà pris l'essai compare l'empreinte du paquet et prend le nouveau.
4. **Publier** → **Run workflow**, saisir `X.Y` : l'image testée reçoit les noms `X.Y` et `latest`, `Content-test.zip` devient `Content.zip` dans la release `vX.Y`, la pré-version est supprimée. Refusé si `VERSION` a changé depuis ou si `vX.Y` existe déjà.

`Content-test.zip` est signé avec la vraie clé et téléchargeable par tous : si l'essai révèle une faille, supprimer la pré-version et passer au numéro suivant.

**Déployer** sur le serveur (image publique : aucune connexion au registre) :

```bash
docker pull ghcr.io/jeremychn/amarre:X.Y
```

Puis basculer le conteneur :

- **Portainer** : Containers → `remotely` → **Duplicate/Edit** → registre **ghcr.io**, image `jeremychn/amarre:X.Y` → **Deploy the container** → remplacer.
- **Compose** : changer le tag dans `docker-compose.yml`, puis `docker compose up -d`.

Si la release contient `Content.zip`, déployer aussi les agents avec `maj-agents.sh` ([§5.2](#52-déployer-sur-le-serveur)), ou en les signant d'abord sur une instance aux agents signés ([§5.4](#54-instance-aux-agents-signés)).

`latest` est possible dans le compose, mais il faut `docker compose pull` (ou « Always pull » dans Portainer) pour la récupérer, et le retour arrière demande de remettre un numéro de version. Préférer une version fixe en production.

### 7.2 Méthode B : build à la main sur le serveur

Pour un commit pas encore tagué, ou sans GitHub Actions :

```bash
cd ~/amarre
git pull origin main
git log --oneline -1                                   # vérifier le commit
rm -rf Server/bin/publish
docker run --rm -v "$PWD":/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 \
  dotnet publish Server/Server.csproj -c Release -o Server/bin/publish \
  -p:TypeScriptCompileBlocked=true
docker build -f Server/Dockerfile -t amarre:X.Y .
```

Puis basculer le conteneur :

- **Portainer** : Containers → `remotely` → **Duplicate/Edit** → image `amarre:X.Y`, décocher **Always pull the image** (image locale) → **Deploy the container** → remplacer.
- **Compose** : changer le tag dans `docker-compose.yml`, puis `docker compose up -d`.

### 7.3 Après la bascule (les deux méthodes)

- **Ctrl+F5** dans le navigateur pour recharger le JS du viewer.
- `docker ps --filter name=remotely` doit afficher la nouvelle image et `(healthy)`.

## 8. Mettre à jour les agents

1. Publier et déployer les agents ([§5.2](#52-déployer-sur-le-serveur), ou [§5.4](#54-instance-aux-agents-signés) pour une instance aux agents signés).
2. Les postes se mettent à jour **seuls** : au démarrage du service, à chaque reconnexion et toutes les 6 h, l'agent compare l'ETag de son zip (`Remotely-Win-x64.zip`, `Remotely-Linux.zip`…) et se réinstalle s'il a changé. C'est le changement du zip qui déclenche la mise à jour, pas le numéro de version.
   Témoin orange « agent obsolète » sur la carte : la version de l'agent diffère de celle des agents servis (`AgentVersion.txt` du dossier `content`). Sans ce fichier, aucun poste n'est signalé.
3. Pour forcer sur un poste : menu de la carte de l'appareil → **Mettre à jour l'agent** (plusieurs postes : les cocher sur l'accueil → **Mettre à jour l'agent** dans la barre d'actions groupées), ou redémarrer le service Remotely. Sur Windows, dans un PowerShell administrateur :
   ```powershell
   Restart-Service Remotely_Service
   ```
   À distance depuis un poste admin : `Invoke-Command -ComputerName <poste> { Restart-Service Remotely_Service }`. Linux : `sudo systemctl restart remotely-agent`. macOS : `sudo launchctl kickstart -k system/com.translucency.remotely-agent`.

Ordre : serveur d'abord, agents ensuite (le serveur accepte les agents plus anciens que lui, à partir de la 1.19 : un poste déjà enrôlé avec un agent antérieur est refusé, voir Dépannage). Depuis v1.19, cet ordre est impératif : un agent 1.19 ou plus refuse un serveur antérieur. Si une modification touche à la fois l'agent et le viewer, déployer les deux : un ancien agent avec un nouveau viewer peut mal se comporter (ex. Ctrl+V qui colle l'ancien contenu).

## 9. Retour arrière

- **Serveur** : rebasculer le conteneur sur l'image précédente (Duplicate/Edit ou tag dans le compose). Données, clés et agents sont sur l'hôte : rien d'autre à faire. Avec la méthode A, toutes les versions restent sur ghcr.io : `docker pull ghcr.io/jeremychn/amarre:<ancienne version>` si elle n'est plus sur le serveur.
- **Base de données** : les migrations ne sont pas annulées par une image plus ancienne. Après la migration du groupe par défaut, une image précédente ignore la colonne `IsDefault` : « Tous » reste un groupe ordinaire avec ses postes et ses membres (il redevient supprimable). De même, une image antérieure à la 1.29 ignore le niveau **Assistance** : ces techniciens retrouvent tous les droits tant qu'elle tourne. Sauvegarder `Remotely.db`, conteneur arrêté, avant une version qui annonce des migrations dans [HISTORIQUE.md](../HISTORIQUE.md).
- **Agents** : remettre la sauvegarde `content.bak-<date>` créée par `maj-agents.sh` (ou `./Utilities/maj-agents.sh <ancien tag>`) ; les postes se réinstallent avec, sauf les agents 1.28 et plus, qui refusent une version plus ancienne que la leur ([§5.5](#55-signature-des-mises-à-jour)). Pour eux, corriger et publier une version plus récente, ou poser `AutoriserMajNonSignee` sur les postes concernés.

## 10. Modifier le code

- **Viewer** (`Server/wwwroot/src/*.ts`) : les `.js` sont versionnés. Après modification :
  ```bash
  npx -y -p typescript@5.6.2 tsc -p Server/wwwroot/src/tsconfig.json
  ```
  puis commiter `.ts`, `.js` et `.js.map`. Mise en prod : [§7](#7-mettre-à-jour-le-serveur).
- **Agent / Desktop** (`Agent`, `Desktop.*`, `Shared`) : monter `VERSION`, la version de test recompile les agents ; les déployer une fois publiés ([§5](#5-publier-et-déployer-les-agents)).
- **Serveur** (`Server`, `Shared`) : [§7](#7-mettre-à-jour-le-serveur).
- **Pull request et push sur `main`** : la CI (`.github/workflows/build.yml`) refuse le moindre warning, paquet vulnérable ou faille corrigeable de sévérité moyenne ou plus dans l'image (Grype), lance les tests, démarre le serveur (migration SQLite) et teste inscription + connexion (`Utilities/test-login.sh`). Fusionner seulement au vert.

## 11. Dépannage

| Symptôme | Piste |
|---|---|
| `dotnet publish` : « node could not be run » | Ajouter `-p:TypeScriptCompileBlocked=true` |
| Installation de l'agent en 404 | Le zip ou le script `Install-*` n'est pas dans `$DATA/content` |
| `maj-agents.sh` : « Release introuvable » | Tag mal saisi (`v1.15`, pas `1.15`) |
| `maj-agents.sh` : « Aucune release avec Content.zip » | Donner le tag d'une release plus ancienne qui le contient (`maj-agents.sh v1.28`) |
| `@`, `#`, `{` ou pavé numérique sans effet ou faux sur le poste distant | Serveur antérieur à v1.6, ou ancien JS en cache (Ctrl+F5) |
| Poste qui ne revient plus, journal serveur « Jeton d'agent absent ou faux » | Le jeton du poste et celui du serveur diffèrent (agent réinstallé, base restaurée, agent antérieur à la 1.19). **À distance** : page Déploiement, **Postes refusés**, bouton **Réenregistrer** (voir [ci-dessous](#récupérer-un-poste-refusé-sans-y-aller)). Ne pas supprimer l'appareil avant |
| Poste qui ne revient plus, journal de l'agent « Le serveur ne connaît pas le jeton de ce poste » (journal serveur « inconnu du serveur mais déjà enrôlé », ou « secret d'enrôlement absent ou faux » si le secret est exigé) | Sa fiche a été supprimée alors que l'agent tournait encore. **À distance** : page Déploiement, **Postes refusés**, bouton **Réenregistrer** (voir [ci-dessous](#récupérer-un-poste-refusé-sans-y-aller)). Sans suppression récente : le poste parle peut-être à un autre serveur que le vôtre |
| Tout le monde déconnecté après redémarrage | Dossier `DataProtection-Keys` absent du volume de données, ou non accessible à l'UID 1654 ([§3.3](#33-préparer-les-dossiers-de-données)) |
| Prise en main sans surveillance coupée par un redémarrage du serveur, journal serveur « unattended session unknown to the server » | Normal : le serveur n'accepte qu'une session qu'il a créée (clé d'accès rangée à la création), et il les oublie en redémarrant. Relancer la prise en main depuis la console (ou `GET api/RemoteControl`) |
| Mauvaise URL ou http dans les installeurs | En-têtes `X-Forwarded-*`, `KnownProxies`, `DockerGatewayIp`, ou `Force Client HTTPS` |
| Ctrl+V ne fait rien | Site pas en HTTPS, ou ancien JS en cache (Ctrl+F5) |
| Ctrl+V colle l'ancien contenu | Agent pas à jour |
| Log agent « Clipboard is null » | Agent antérieur au correctif presse-papier : le mettre à jour |
| Poste en ligne qui reste sur l'ancien agent, journal « Version is current » | Téléchargement raté une fois (502, 504, serveur redémarré) : l'agent 1.29 ou antérieur a déjà noté le nouveau paquet comme installé. **Config. serveur**, ↻ à côté de « Agents obsolètes », ou **Mettre à jour l'agent** sur le poste. Proxy : voir [§3.5](#35-reverse-proxy) |
| Ctrl+C distant n'arrive pas (Firefox) | Cliquer ou appuyer sur une touche dans le viewer : le texte est écrit à la prochaine action |
| `SQLite Error 13: database or disk is full`, disque plein par vagues alors que `du` ne trouve rien | Serveur antérieur à v1.13 : fichiers temporaires de SQLite supprimés mais encore ouverts (`ls -l /proc/$(docker inspect -f '{{.State.Pid}}' remotely)/fd \| grep deleted`). `docker restart remotely` libère l'espace ; passer en v1.13 corrige |
| Un poste se connecte/déconnecte en boucle | Agent 1.28 ou antérieur, après un refus puis une coupure (par exemple juste après **Réenregistrer**) : il garde plusieurs connexions en parallèle. Redémarrer son service ([§8](#8-mettre-à-jour-les-agents)) ; corrigé dans l'agent 1.29. Sinon, DeviceID en double : régénérer le DeviceID du poste |
| Conteneur de test : connexion impossible, aucun appareil | `Remotely_ConnectionStrings__SQLite` absente : le serveur a créé une base vide dans l'image au lieu d'utiliser `/app/AppData/Remotely.db` |
| Pages de compte : « Trop de tentatives : réessayez dans une minute » (HTTP 429) | Plus de 20 envois de formulaire par minute depuis la même IP (depuis v1.26). Si tout le monde est bloqué en même temps : le reverse proxy n'est pas reconnu (`KnownProxies`), toutes les requêtes semblent venir de lui |
| Viewer : « Trop d'essais : réessayez dans quelques minutes » | 10 ID de session ou clés faux en un quart d'heure pour ce compte (depuis v1.26) : attendre |
| Mot de passe oublié : plus d'e-mail après quelques demandes | Au plus 3 e-mails de réinitialisation par compte et par quart d'heure (depuis v1.26) |
| Chat qui ne s'ouvre pas, journal du client « A pipe name must be specified » | Agent et client de bureau de versions différentes (copie à la main d'un seul des deux) : réinstaller l'agent, ils sont livrés ensemble |
| Prise en main sans surveillance : « Envoi de fichiers indisponible » dans la fenêtre de transfert | Voulu depuis v1.26 : le client tourne en SYSTEM, il n'ouvre plus de sélecteur de fichiers à l'utilisateur. Le technicien récupère les fichiers par l'onglet **Fichiers** de la page du poste (agents 1.27 et plus), ou passe par une prise en main assistée (client lancé par l'utilisateur, envoi possible) |
| Fichiers `Server/wwwroot/lib/*.js` modifiés après un build | Régénérés par libman au build : `git checkout -- Server/wwwroot/lib` |

### Récupérer un poste refusé sans y aller

Depuis la v1.29, un agent qui tourne mais que le serveur refuse apparaît dans la page **Déploiement**, sous **Postes refusés** (administrateurs de l'organisation). **Réenregistrer** le fait revenir comme un poste neuf, sans réinstallation, agents 1.19 et plus :

1. Vérifier que le poste est bien le vôtre : son nom et son adresse sont ceux qu'il annonce.
2. Cliquer sur **Réenregistrer**. L'accord vaut 15 minutes, même si le secret d'enrôlement est exigé, et prend fin dès que le poste a prouvé son nouveau jeton. S'il est coupé avant, l'accord repart pour 15 minutes : un agent 1.28 peut s'y reprendre à plusieurs fois.
3. Le poste revient sous un **nouvel identifiant**, dans le groupe par défaut : remettre alias, étiquettes et groupe, puis supprimer les anciennes fiches du même nom, seulement celles **hors ligne** (chaque nouvel essai peut en laisser une).

S'il réapparaît avec la raison « Secret d'enrôlement absent ou faux », cliquer une seconde fois : cela arrive aux postes sans identifiant matériel (certaines machines virtuelles, certains Linux).

Sur le poste, si la page ne suffit pas (PowerShell administrateur, une minute au téléphone) ; le secret se copie depuis la page Déploiement :

```powershell
$f = "$env:ProgramFiles\Remotely\ConnectionInfo.json"
Stop-Service Remotely_Service
$c = Get-Content $f -Raw | ConvertFrom-Json
$c.DeviceID = [guid]::NewGuid().ToString()
$c.ServerVerificationToken = $null
$c | Add-Member EnrollmentSecret (Read-Host "Secret d'enrôlement") -Force
[IO.File]::WriteAllText($f, ($c | ConvertTo-Json))
Start-Service Remotely_Service
```

**Logs**

- Postes Windows : `%ProgramData%\Remotely\Logs\Remotely_Agent` et `Remotely_Desktop`
- Serveur : `$DATA/logs` et `docker logs remotely`
- Audit : `$DATA/audit`, un CSV par mois, conservé un an. Prises en main, commandes (sans leur texte), scripts, fichiers, suppressions et réenregistrements : qui, quand, sur quel poste. Page **Journaux serveur**, **Télécharger le journal d'audit** (administrateurs du serveur) ; **Supprimer les journaux** n'y touche pas
- Tracer toutes les requêtes HTTP (proxy, SignalR) : `UseHttpLogging` dans **Config. serveur**, puis redémarrer le conteneur.

## 12. Référence : configuration

Base de données, chaînes de connexion et port : variables d'environnement du conteneur. Le reste se règle dans **Config. serveur** :

| Paramètre | Effet |
|---|---|
| `Require2FA` | 2FA obligatoire |
| `RequireEnrollmentSecret` | Un poste inconnu doit présenter le secret d'enrôlement de son organisation (page Déploiement) pour s'enrôler. Désactivé par défaut ; à activer après avoir recoupé installeurs et déploiements (voir [§6.1](#61-secret-denrôlement-facultatif-recommandé)). Les postes déjà enrôlés ne sont pas concernés |
| `DataRetentionInDays` | Conservation des logs et données, 90 jours par défaut (-1 = données sans limite, déconseillé ; les journaux du serveur sont alors gardés 7 jours). Détail : [§13](#13-données-collectées-et-conservation) |
| `EnforceAttendedAccess` | L'utilisateur doit accepter chaque prise en main de l'écran. Terminal, scripts et fichiers ne demandent rien. Exception : sur un Windows Server, la console est acceptée d'office |
| `RemoteControlNotifyUser` | Notification au début d'une session sans surveillance |
| `RemoteControlRequiresAuthentication` | Le viewer exige d'être connecté |
| `EnableRemoteControlRecording` | Enregistre les sessions dans `/app/AppData/recordings` |
| `BannedDevices` | ID, noms ou IP à bannir (connexion refusée, ordre de désinstallation ; un agent à jour ne l'exécute que si le serveur a prouvé connaître le jeton du poste) |
| `KnownProxies` | IP des reverse proxies autorisés à envoyer les `X-Forwarded-*` |
| `ForceClientHttps` | Force https dans les installeurs et clients |
| `RedirectToHttps` | Redirige les requêtes HTTP vers HTTPS. Actif par défaut. Redémarrer le conteneur après un changement |
| `UseHsts` | Envoie l'en-tête HSTS : le navigateur refuse ensuite le HTTP pour ce nom pendant 30 jours. Désactivé par défaut ; à activer une fois le HTTPS stable, ou à laisser au reverse proxy s'il l'envoie déjà. Redémarrer le conteneur après un changement |
| `MaxConcurrentUpdates` | Téléchargements de mise à jour d'agent servis en même temps, 10 par défaut (0 ou moins = 10) ; les autres postes attendent leur tour. Redémarrer le conteneur après un changement |
| `TrustedCorsOrigins` | Sites web autorisés à appeler l'API depuis un navigateur, avec la session de l'utilisateur (ex. `https://intranet.example`). Vide par défaut : n'y mettre que des sites de confiance. Redémarrer le conteneur après un changement |
| `MaxOrganizationCount` | 1 par défaut ; -1 pour plusieurs organisations |
| `UseHttpLogging` | Journalise toutes les requêtes HTTP |
| `Smtp*` | Envoi des e-mails (inscription, mot de passe, alertes d'état) |
| `PublicUrl` | Adresse publique du serveur (ex. `https://amarre.example`), base des liens des e-mails et adresse inscrite dans le client portable téléchargé depuis **/deploy**. À renseigner. Vide : l'adresse du serveur (`ServerUrl`) si elle est renseignée, sinon l'en-tête `Host` de la requête, qu'un client peut choisir. Sert aussi aux invitations (depuis v1.26). Sans effet sur les agents |

**API** : documentation Swagger (`/swagger`) servie seulement en développement (`ASPNETCORE_ENVIRONMENT=Development`), jamais en production. Authentification par en-tête `X-Api-Key: <ID>:<secret>` (jeton créé dans Compte → Accès API).

**Console de scripts** : `/` change de shell, Haut/Bas pour l'historique, Ctrl+Q vide la sortie.

## 13. Données collectées et conservation

Tout reste sur le serveur : base, journaux et enregistrements sont dans `$DATA`. Certaines données sont personnelles (nom de l'utilisateur connecté, adresse IP, nom et numéro de série du poste) : en entreprise, prévenir les utilisateurs et inscrire l'outil au registre des traitements (RGPD).

| Donnée | Contenu | Conservation |
|---|---|---|
| Fiche du poste | Nom, utilisateur connecté, IP publique, adresses MAC, système, processeur, mémoire, disques, version de l'agent, dernière connexion, dernier démarrage (agents 1.27 et plus), fabricant, modèle et numéro de série (agents 1.29 et plus) ; alias, étiquettes et notes saisis dans la console | Jusqu'à la suppression de la fiche |
| Comptes | Adresse e-mail, mot de passe haché, groupes et droits | Jusqu'à la suppression du compte |
| Scripts et commandes | Texte exécuté, sortie, poste, auteur et date | `DataRetentionInDays` |
| Fichiers transférés par la console | Fichier entier, rangé en base | `DataRetentionInDays` |
| Alertes | Poste, message et date | `DataRetentionInDays` |
| Enregistrements de prise en main | Vidéo de l'écran, seulement si `EnableRemoteControlRecording` est actif (désactivé par défaut) | `DataRetentionInDays` |
| Journaux du serveur | Connexions et erreurs, avec noms de postes et adresses IP | `DataRetentionInDays` |
| Journal d'audit | Qui a fait quoi, quand, sur quel poste ([§11](#11-dépannage)) | Un an |

`DataRetentionInDays` vaut 90 jours par défaut ([§12](#12-référence--configuration)). Les fiches ne sont jamais purgées toutes seules : le filtre **Silencieux ≥ 30 j** de l'accueil aide à repérer celles à supprimer, après avoir désinstallé l'agent. La base n'est pas chiffrée par Amarre : chiffrer le disque de l'hôte si besoin, et protéger de la même façon les sauvegardes et les exports CSV ou JSON.
