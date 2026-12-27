# Historique des versions

Format inspiré de [Keep a Changelog](https://keepachangelog.com/fr/1.1.0/). Les versions suivent le [versionnage sémantique](https://semver.org/lang/fr/).

## [0.3.0] - 2026-12-27

Tous les joueurs doivent installer cette version : elle ne se connecte pas aux précédentes.

### Ajouté

- Le véhicule conduit par un invité est aussi simulé sur son PC. Avec un ping de 66 ms, il réagit en 170 ms environ au lieu de 300, comme chez
  l'hôte. Le réglage `PredictOwnVehicle` permet de désactiver cette prédiction.
- Un invité peut déplacer une pièce sans attendre la réponse de l'hôte.

### Corrigé

- **Personne ne pouvait plus attacher de pièces ni relier des éléments.** Le jeu réserve chaque construction gelée à un joueur, et le mod effaçait
  cette réservation.
- Une pièce attachée juste après avoir été déplacée est placée exactement au même endroit chez tout le monde. La vérification des scènes contrôle
  aussi la forme des constructions.

## [0.2.0] - 2026-12-27

Tous les joueurs doivent installer cette version : elle ne se connecte pas à la 0.1.0.

### Ajouté

- Bouton « Reset le joueur » dans le menu F8 : sort du siège, relâche ce qui est tenu, débloque les déplacements et ramène au point de départ.
- Les invités peuvent attraper et pousser à la main ce que simule l'hôte.

### Modifié

- **L'hôte simule toute la physique.** Les invités lui envoient leurs commandes au lieu de simuler ce qu'ils utilisent. Les véhicules de joueurs
  différents se percutent donc normalement.
- Positions envoyées 30 fois par seconde au lieu de 20, et affichées avec 80 ms de retard au lieu de 120. Les réglages s'appellent maintenant
  `UpdatesPerSecond` et `DisplayDelay`.
- Le menu F8 se ferme tout seul en arrivant dans une partie et après un reset.

### Corrigé

- Un invité ne pouvait conduire aucun véhicule, même le sien, sans éteindre et rallumer ses commandes ; l'hôte ne pouvait pas conduire celui d'un
  invité. Le jeu attribuait toutes les commandes au premier joueur. Elles répondent maintenant à celui qui est assis.
- Un personnage dans ou contre un véhicule bloquait celui-ci chez l'hôte.
- Un siège pouvait rester occupé alors que personne n'y était, ou retenir son occupant.
- Les commandes d'un véhicule restaient enfoncées quand son conducteur changeait.

## [0.1.0] - 2026-12-27

Première version publique, en bêta, pour GearBlocks 0.8.9826.

### Ajouté

- Parties entre amis Steam, sans port à ouvrir, et connexion directe par adresse IP avec mot de passe facultatif.
- Actions de construction rejouées chez tous les joueurs.
- Véhicules simulés par leur conducteur et affichés chez les autres avec interpolation.
- Personnages des autres joueurs, avec leur nom.
- Arrivée en cours de partie, retour après un départ et changement de niveau par l'hôte.
- Vérification régulière des scènes et réparation automatique.
- Menu (F8) et discussion.

[0.3.0]: https://github.com/popgreenABS/GearBlocksMultiplayer/releases/tag/v0.3.0
[0.2.0]: https://github.com/popgreenABS/GearBlocksMultiplayer/releases/tag/v0.2.0
[0.1.0]: https://github.com/popgreenABS/GearBlocksMultiplayer/releases/tag/v0.1.0
