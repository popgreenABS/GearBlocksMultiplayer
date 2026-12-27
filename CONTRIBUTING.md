# Contribuer

Les tickets et les *pull requests* sont les bienvenus, en français ou en anglais.

## Signaler un problème

Utilise le [formulaire](https://github.com/popgreenABS/GearBlocksMultiplayer/issues/new/choose) et joins le `BepInEx/LogOutput.log` de chaque joueur.

## Préparer son poste

1. Installer le SDK .NET 6 ou plus récent.
2. Installer BepInEx 6 (IL2CPP, x64, build 794 ou plus) dans GearBlocks et lancer le jeu une fois : cela crée `BepInEx/interop`, dont le projet a besoin.
3. Si le jeu n'est pas dans le dossier Steam par défaut, indiquer où il se trouve, au choix :
   - dans un fichier `GameDir.props` à la racine (ignoré par Git) :

     ```xml
     <Project>
       <PropertyGroup>
         <GameDir>D:\SteamLibrary\steamapps\common\GearBlocks</GameDir>
       </PropertyGroup>
     </Project>
     ```

   - dans la variable d'environnement `GEARBLOCKS_DIR` ;
   - à chaque commande, avec `-p:GameDir="..."`.

## Compiler, tester, publier

| Commande | Effet |
| --- | --- |
| `dotnet build -c Release` | Compile le mod dans `bin/Release` |
| `tools\test.ps1 a` | Joue un scénario avec deux instances du jeu et compare ce que voient l'hôte et l'invité |
| `tools\package.ps1` | Crée l'archive destinée aux joueurs dans `dist` |

Les scénarios sont décrits en tête de [tools/test.ps1](tools/test.ps1). Avant une *pull request*, lance au moins `a`, `c`, `f` et `h`. La variable `GBMP_LAG` ajoute un délai de connexion, en millisecondes et dans chaque sens.

## Règles

- **Ne jamais ajouter de fichier du jeu**, ni ceux que BepInEx en tire (`BepInEx/interop`), ni de code décompilé.
- Tout changement de format d'un message réseau doit augmenter `Protocol.Version`, sinon deux versions incompatibles se connecteraient entre elles.
- Le numéro de version se change à deux endroits : `GearBlocksMultiplayer.csproj` et `src/Plugin.cs`. `tools\package.ps1` vérifie qu'ils concordent.
- Les messages de commit suivent [Conventional Commits](https://www.conventionalcommits.org/fr/) : `feat:`, `fix:`, `docs:`...
