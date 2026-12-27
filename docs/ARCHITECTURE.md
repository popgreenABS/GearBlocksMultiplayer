# Architecture

## Le point de départ

GearBlocks est compilé en natif (IL2CPP) et son mode réseau n'existe pas dans la version publiée. Son code garde pourtant une organisation
client/serveur : chaque action passe par `NetworkRemoteMethods`, avec des données déjà sérialisées.

1. Le joueur demande une action : `CallFromPlayerToServer`.
2. Le « serveur » l'accepte et prévient tout le monde : `CallFromServerToAllPlayers`.

En solo, ces appels s'exécutent sur place. Le mod envoie en plus la seconde moitié aux autres machines, où elle est rejouée.

```mermaid
sequenceDiagram
    participant A as Joueur A
    participant H as Hôte
    participant B as Joueur B
    A->>A: attache deux pièces
    A->>H: action + compteurs d'identifiants
    H->>H: rejoue l'action
    H->>B: relaie l'action
    B->>B: rejoue l'action
```

## Les choix importants

### Les mêmes identifiants partout

Le jeu numérote pièces et constructions à partir d'un compteur. Chaque action voyage avec la valeur de ces compteurs chez son auteur : en la
reprenant, les autres machines attribuent les mêmes numéros. Chaque joueur part d'une plage différente, pour que deux actions simultanées ne se
gênent pas.

### L'hôte simule tout

Rejouer la physique sur deux machines donne vite deux résultats différents. Elle ne tourne donc que chez l'hôte, qui envoie les positions. Chez les
invités, ce qui bouge est cinématique et interpolé.

Deux exceptions, où la physique n'intervient pas :

- une construction **gelée** est déplacée par celui qui la modifie, pour que construire reste immédiat. L'hôte tranche si deux joueurs la veulent ;
- chaque joueur déplace son propre personnage.

Les invités envoient à l'hôte ce qui agit sur la physique : touches et axes, volants et leviers tenus à la souris, objets attrapés ou poussés. Pour
ces derniers, l'hôte exécute le code du jeu depuis un point de visée qui suit celui de l'invité.

### Réagir sans attendre l'hôte

Une commande d'invité met un aller-retour à produire un effet visible. Le véhicule qu'il conduit est donc **prédit** : son PC le simule aussi, dès
l'appui sur la touche.

L'hôte reste la référence. Ses positions datent d'un aller-retour : elles sont comparées à celle qu'avait le véhicule chez l'invité *à ce moment-là*,
grâce à un historique. L'écart est absorbé en une fraction de seconde, en déplaçant le véhicule d'un bloc pour ne pas perturber ses mécanismes.

- Écart de plus de 3 m ou de 40 degrés, ou mécanisme durablement différent : tout est remis comme chez l'hôte.
- Cinq fois en dix secondes : la prédiction s'arrête quinze secondes, et le véhicule est affiché comme les autres.

Pour ces véhicules, l'hôte envoie aussi les vitesses, deux fois plus souvent.

### Construire à plusieurs

Le jeu réserve une construction gelée à un seul joueur, et ne lit cette réservation que sur le PC de celui qui construit. Chaque machine y inscrit donc
son propre joueur. Si deux joueurs déplacent la même construction, l'hôte tranche.

Une attache fige la position des pièces. Avant chaque action, leur position exacte est donc envoyée et appliquée partout.

### Qui commande quoi

Le jeu ne connaît qu'un joueur et lui attribue toutes les commandes d'une construction qui apparaît. Le mod les attribue lui-même, sur chaque machine :

1. aux joueurs assis dans la construction ;
2. sinon, au dernier à l'avoir créée ou utilisée, ce qui permet les véhicules radiocommandés.

Chaque machine sait qui est assis où. Elle corrige au besoin l'état des sièges, pour qu'aucun ne reste pris ou ne retienne quelqu'un.

Les personnages des autres joueurs ne sont pas solides : assis dans un véhicule, ils le bloqueraient.

### Désigner un corps rigide

L'origine d'un groupe de pièces dépend de l'ordre dans lequel il a été construit, donc de la machine. Un groupe est désigné par son plus petit
numéro de pièce, et c'est la position de **cette pièce** qui voyage. Quand un joueur est assis, celle de son personnage est donnée par rapport au
siège : les deux restent solidaires malgré la latence.

### Vérifier et réparer

Toutes les 3 secondes, l'hôte envoie une empreinte de chaque construction. Un écart vu deux fois de suite n'est plus une action en chemin :
l'invité redemande alors la construction entière.

## Les fichiers

| Fichier | Rôle |
| --- | --- |
| `Plugin.cs` | Point d'entrée BepInEx, réglages |
| `Patches.cs` | Toutes les interceptions du jeu |
| `Session.cs` | Partie en cours : arrivée, départ, positions, réparation |
| `Players.cs` | Sièges, commandes, objets attrapés |
| `Prediction.cs` | Véhicule de l'invité simulé sur son PC, corrigé par l'hôte |
| `PlayerReset.cs` | Bouton « Reset le joueur » |
| `RpcBridge.cs` | Tri, envoi et rejeu des actions |
| `World.cs` | Suivi des constructions, interpolation |
| `Game.cs` | Accès au jeu : scène, variables partagées, joueur local |
| `Protocol.cs`, `Quantize.cs`, `Pose.cs` | Messages, compression des positions, calculs |
| `Transport.cs`, `SteamTransport.cs` | Connexion TCP et Steam |
| `Il2CppRaw.cs` | Lecture directe des collections du jeu |
| `Overlay.cs` | Menu, discussion, noms |
| `AutoTest.cs` | Scénarios de test, absents de la version publiée |

## Le réseau

L'hôte est au centre et relaie tout. Les messages fiables et ordonnés portent les actions, les commandes et les vérifications ; les positions sont
envoyées sans garantie, à 14 octets par corps, et seulement quand elles changent.

| Mesure, à deux joueurs | Valeur |
| --- | --- |
| Écart entre les deux écrans, à l'arrêt | 1 à 5 mm |
| Débit de l'hôte, hors prédiction | 5 à 20 Ko/s |
| Réaction d'un kart, chez l'hôte | 155 à 170 ms (inertie du kart) |
| Réaction du même kart chez un invité, ping de 66 ms | 165 à 170 ms avec prédiction, 303 ms sans |
| Scène de 33 constructions, à l'arrivée | 127 Ko |

### Sécurité

- Par Steam, l'hôte n'accepte que ses amis.
- Par IP, toute personne qui atteint le port peut tenter de se connecter, d'où le mot de passe facultatif. Il n'est pas chiffré.
- La taille des messages est limitée, et un invité ne peut déclencher que des actions de construction, des commandes et l'outil de saisie.
