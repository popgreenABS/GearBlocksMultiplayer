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

### Un seul simulateur par construction

Rejouer la physique sur deux machines donne vite deux résultats différents. Chaque construction a donc un **propriétaire**, qui la simule et envoie
ses positions. Chez les autres, elle est cinématique et interpolée.

La propriété passe à celui qui s'assoit dedans, la saisit, la modifie ou l'actionne. L'hôte tranche : il refuse si quelqu'un d'autre est en train
de s'en servir.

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
| `Session.cs` | Partie en cours : arrivée, départ, propriété, positions, réparation |
| `RpcBridge.cs` | Tri, envoi et rejeu des actions |
| `World.cs` | Suivi des constructions, interpolation |
| `Game.cs` | Accès au jeu : scène, variables partagées, joueur local |
| `Protocol.cs`, `Quantize.cs`, `Pose.cs` | Messages, compression des positions, calculs |
| `Transport.cs`, `SteamTransport.cs` | Connexion TCP et Steam |
| `Il2CppRaw.cs` | Lecture directe des collections du jeu |
| `Overlay.cs` | Menu, discussion, noms |
| `AutoTest.cs` | Scénarios de test, absents de la version publiée |

## Le réseau

L'hôte est au centre et relaie tout. Les messages fiables et ordonnés portent les actions, la propriété et les vérifications ; les positions sont
envoyées sans garantie, à 14 octets par corps, et seulement quand elles changent.

| Mesure, à deux joueurs | Valeur |
| --- | --- |
| Écart entre les deux écrans, à l'arrêt | 1 à 5 mm |
| Débit de l'hôte | 5 à 20 Ko/s |
| Scène de 33 constructions, à l'arrivée | 127 Ko |

### Sécurité

- Par Steam, l'hôte n'accepte que ses amis.
- Par IP, toute personne qui atteint le port peut tenter de se connecter, d'où le mot de passe facultatif. Il n'est pas chiffré.
- La taille des messages est limitée, et un invité ne peut rejouer que des actions de construction.
