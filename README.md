<p align="center">
  <img src="docs/images/banner.svg" alt="GearBlocks Multiplayer" width="100%">
</p>

<p align="center">
  <a href="https://github.com/popgreenABS/GearBlocksMultiplayer/releases"><img src="https://img.shields.io/badge/version-0.3.0%20(b%C3%AAta)-E8713A" alt="Version 0.3.0 bêta"></a>
  <img src="https://img.shields.io/badge/GearBlocks-0.8.9826-3C8DF0" alt="GearBlocks 0.8.9826">
  <img src="https://img.shields.io/badge/BepInEx-6%20IL2CPP%20x64%20(794%2B)-3C8DF0" alt="BepInEx 6 IL2CPP x64, build 794 ou plus">
  <a href="LICENSE"><img src="https://img.shields.io/badge/licence-MIT-4CAF50" alt="Licence MIT"></a>
</p>

<p align="center"><b>Français</b> · <a href="README.en.md">English</a></p>

[GearBlocks](https://store.steampowered.com/app/1305080/GearBlocks/) se joue seul. Ce mod permet d'y construire et d'y conduire
**avec ses amis** : chacun voit les autres personnages, leurs véhicules et leurs constructions, en direct.

<p align="center">
  <img src="docs/images/buggy.jpg" alt="Un ami au volant d'un buggy, vu par l'hôte" width="100%">
</p>
<p align="center">
  <img src="docs/images/kart.jpg" alt="Le personnage d'un autre joueur dans un kart" width="49%">
  <img src="docs/images/menu.jpg" alt="Le menu multijoueur et la discussion" width="49%">
</p>

> [!NOTE]
> Version bêta. Elle a été testée à deux joueurs, sur un même PC et en ligne par Steam. Au-delà de deux, c'est prévu mais pas encore essayé.

## Sommaire

- [Ce que fait le mod](#ce-que-fait-le-mod)
- [Installation](#installation)
- [Jouer](#jouer)
- [Réglages](#réglages)
- [Limites connues](#limites-connues)
- [Dépannage](#dépannage)
- [Comment ça marche](#comment-ça-marche)
- [Développement](#développement)

## Ce que fait le mod

- 🔧 **Construire à plusieurs** : créer, dupliquer, attacher, peindre, redimensionner, geler ou détruire se voit chez tout le monde.
- 🏎️ **Conduire n'importe quel véhicule**, le sien ou celui d'un autre, avec des commandes qui réagissent tout de suite, même chez un invité.
- 🌍 **Partager la même physique** : l'hôte simule tout, donc les véhicules se percutent, se poussent et se remorquent pour de vrai.
- 🧍 **Voir les autres joueurs** : leur personnage, assis au volant ou à pied, avec leur nom au-dessus.
- 🤝 **Rejoindre par Steam** : aucun port à ouvrir. L'adresse IP fonctionne aussi.
- 🚪 **Arriver en cours de partie** : la scène de l'hôte est envoyée telle quelle, et chacun peut partir et revenir.
- 🩹 **Se réparer tout seul** : les scènes sont comparées en permanence, et toute différence est corrigée.
- 💬 **Discuter** dans le jeu.

## Installation

Tous les joueurs doivent avoir **la même version du jeu et la même version du mod**.

1. **Ouvre le dossier du jeu.** Dans Steam : clic droit sur GearBlocks → *Gérer* → *Parcourir les fichiers locaux*.
2. **Installe BepInEx 6.** Sur la [page de BepInEx](https://builds.bepinex.dev/projects/bepinex_be), télécharge la build **794** ou une plus
   récente, en version **« Unity (IL2CPP) for Windows (x64) games »**. Extrais le zip dans le dossier du jeu, à côté de `GearBlocks.exe`.
3. **Installe le mod.** Télécharge `GearBlocksMultiplayer-0.3.0.zip` dans les [versions publiées](https://github.com/popgreenABS/GearBlocksMultiplayer/releases)
   et extrais-le au même endroit.
4. **Lance le jeu.** Le premier démarrage prend environ 30 secondes de plus.

Tu dois obtenir ceci :

```text
GearBlocks/
├── GearBlocks.exe
├── winhttp.dll                          ← BepInEx
├── dotnet/                              ← BepInEx
└── BepInEx/
    └── plugins/
        └── GearBlocksMultiplayer/
            └── GearBlocksMultiplayer.dll   ← le mod
```

> [!IMPORTANT]
> La version **x86** de BepInEx ne fonctionne pas : GearBlocks est un jeu 64 bits.

**Désinstaller** : supprime le dossier `BepInEx/plugins/GearBlocksMultiplayer`. Pour retirer aussi BepInEx, supprime `BepInEx`, `dotnet`,
`winhttp.dll`, `doorstop_config.ini` et `.doorstop_version`.

## Jouer

**F8** ouvre et ferme le menu multijoueur.

| Je veux… | Comment faire |
| --- | --- |
| **Héberger** | Charge ou crée une partie, puis F8 → *Ouvrir ma partie aux amis* |
| **Rejoindre un ami Steam** | F8 → *Rejoindre* à côté de son nom. Il faut être amis sur Steam |
| **Rejoindre par IP** | L'hôte coche *Accepter aussi les connexions par IP*, puis F8 → saisis son adresse |

La scène est celle de l'hôte : c'est lui qui la sauvegarde. S'il change de niveau, tout le monde le suit.

<details>
<summary><b>Rejoindre par IP depuis Internet</b></summary>

L'hôte doit rediriger le port **TCP 27886** de sa box vers son PC, et autoriser GearBlocks si le pare-feu de Windows le demande.
Sur le même réseau local, ce n'est pas nécessaire : il suffit d'utiliser l'adresse locale de l'hôte, du type `192.168.1.x`.

Mets un mot de passe si le port est ouvert sur Internet, mais jamais un que tu utilises ailleurs : il circule en clair.

</details>

## Réglages

Dans `BepInEx/config/popgreenabs.gearblocks.multiplayer.cfg`, créé au premier lancement :

| Réglage | Par défaut | Effet |
| --- | --- | --- |
| `MenuKey` | `F8` | Touche du menu |
| `SharedBuilding` | `true` | Permet de modifier une construction gelée par un autre joueur |
| `AllowIp` | `false` | Accepte les connexions par IP quand on héberge |
| `Port` | `27886` | Port TCP de ces connexions |
| `UpdatesPerSecond` | `30` | Positions envoyées par seconde |
| `DisplayDelay` | `80` | Retard d'affichage de ce que simule l'hôte, en ms. À augmenter si les mouvements des autres sont saccadés |
| `PredictOwnVehicle` | `true` | Invité : simuler aussi sur ce PC le véhicule qu'on conduit, pour qu'il réagisse tout de suite. À désactiver si le PC peine |

## Limites connues

- Ce qu'un invité voit de son propre véhicule est une prédiction, corrigée en douceur par l'hôte. Après un choc, il peut se recaler légèrement. La
  partie tourne mieux si l'hôte est celui qui a la meilleure connexion et le meilleur PC.
- Un véhicule de plus de 150 éléments mobiles n'est pas prédit : l'invité le conduit avec le délai de sa connexion.
- Le personnage d'un autre joueur n'est pas solide : on passe au travers.
- L'annulation (Ctrl+Z) est vidée quand un autre joueur modifie la scène. Le jeu est conçu ainsi.
- Les écrans et modules logiques d'une machine peuvent afficher d'autres valeurs chez un invité que chez l'hôte.
- Les scripts Lua et les scénarios ne sont pas synchronisés.
- Une mise à jour de GearBlocks peut casser le mod jusqu'à la version suivante.

## Dépannage

| Problème | Solution |
| --- | --- |
| F8 ne fait rien | BepInEx n'est pas chargé. Vérifie que c'est bien la version **x64** et que `winhttp.dll` est à côté de `GearBlocks.exe` |
| Mon ami n'apparaît pas dans la liste | Vous devez être amis sur Steam, et il doit avoir cliqué sur *Ouvrir ma partie aux amis* |
| « versions différentes » | Mettez tous à jour le jeu et le mod |
| Je suis bloqué, dans un véhicule ou ailleurs | F8 → *Reset le joueur* : tu sors de tout et tu reviens au point de départ |
| Je ne peux pas détacher une pièce | Ses attaches sont peut-être verrouillées dans le jeu : déverrouille-les d'abord |
| Le véhicule ne répond pas | Une commande répond à celui qui est assis. Sans personne à bord, au dernier joueur qui s'en est servi : éteins et rallume la commande pour la prendre |
| Une construction n'est pas à la bonne place | F8 → *Resynchroniser les constructions* |
| « Steam a coupé la connexion » | L'autre joueur a fermé le jeu ou perdu sa connexion. Il peut rejoindre à nouveau |

Pour tout le reste, [ouvre un ticket](https://github.com/popgreenABS/GearBlocksMultiplayer/issues/new/choose) et joins le fichier
`BepInEx/LogOutput.log` **de chaque joueur**. Il contient les pseudos : relis-le avant de l'envoyer.

## Comment ça marche

```mermaid
flowchart LR
    A["Invité A"] -->|"actions + commandes"| H["Hôte<br/>simule toute la physique"]
    B["Invité B"] -->|"actions + commandes"| H
    H -->|"actions + positions"| A
    H -->|"actions + positions"| B
```

GearBlocks fait passer chaque action par une même porte, sous forme d'un message prêt à envoyer. Le mod intercepte ces messages et les
rejoue chez les autres, en veillant à ce que les nouvelles pièces reçoivent partout le même numéro.

La physique n'est pas rejouée : elle tourne **chez l'hôte seulement**. Les invités lui envoient leurs touches, leurs volants et ce qu'ils
attrapent, et reçoivent les positions 30 fois par seconde. Le véhicule qu'un invité conduit est aussi simulé chez lui, pour réagir sans attendre
cet aller-retour ; l'hôte reste la référence et corrige l'écart. Les détails sont dans [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Développement

```powershell
git clone https://github.com/popgreenABS/GearBlocksMultiplayer.git
cd GearBlocksMultiplayer
dotnet build -c Release -p:GameDir="C:\chemin\vers\GearBlocks"
```

Il faut le SDK .NET 6 ou plus récent, et GearBlocks lancé au moins une fois avec BepInEx. La suite est dans [CONTRIBUTING.md](CONTRIBUTING.md),
et l'historique des versions dans [CHANGELOG.md](CHANGELOG.md).

## Licence

Code sous [licence MIT](LICENSE). Projet de fan, sans lien avec SmashHammer Games. GearBlocks et ses contenus appartiennent à leurs auteurs ;
ce dépôt n'en contient aucun fichier. Merci aux projets [BepInEx](https://github.com/BepInEx/BepInEx) et
[Il2CppInterop](https://github.com/BepInEx/Il2CppInterop), sans lesquels ce mod n'existerait pas.
