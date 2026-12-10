# Notes de portage (français)

Portage en C# / .NET 9 d'[OpenROM](https://github.com/M5Devs/OpenROM) de M5 Dev, une boîte à outils de
gestion de ROMs et d'images disque (conversion, compression, patchs, renommage). Version portée : 3.9.0 (étiquette `v3.9.0`, commit `d60206a` ; le fichier `VERSION` du dépôt d'origine y indique encore 3.7.0).
Cible : Windows uniquement.

## État du portage

| Partie d'origine | Projet C# | État |
|---|---|---|
| `core/lib` (bibliothèque Dart) | `src/OpenRom.Core` | porté |
| `gui/lib/patcher` (formats de patch) | `src/OpenRom.Core/Patching` | porté |
| `core/bin/openrom.dart` (CLI) | `src/OpenRom.Cli` (`openrom-core.exe`) | porté |
| `gui/` (interface Flutter) | `src/OpenRom.Gui` (`OpenROM.exe`, WPF) | porté |
| `core/test` | `tests/OpenRom.Core.Tests` | porté et étendu |
| — | `src/OpenRom.Lite` (`OpenROM-Lite.exe`, WPF) | ajout : conversion CHD seule |

L'interface reprend les 7 écrans d'origine (file de conversion, patcheur, outils, Dreamcast, paramètres,
à propos, éditeur de thème), les 4 thèmes fournis et les 6 langues.

## OpenROM Lite

`src/OpenRom.Lite` est une version réduite à la conversion CHD : CUE, BIN, ISO, GDI, CDI et IMG vers CHD,
et CHD vers BIN/CUE, ISO ou GDI selon son contenu. Elle garde la reconnaissance du système (y compris à
l'intérieur des CHD, lue via chdman), les trois modes de compression CD et les thèmes. Elle n'a besoin
que de `chdman.exe`. Elle réutilise les sources de `OpenRom.Gui` (fichiers liés) et partage ses réglages.

## Compiler et tester

Ouvrir `OpenRom.sln` dans Visual Studio 2022 (17.12 ou plus récent), choisir `OpenRom.Gui` comme projet
de démarrage, puis F5. En ligne de commande :

```bash
dotnet build
```

```bash
dotnet test
```

```bash
dotnet run --project src/OpenRom.Gui
```

```bash
dotnet run --project src/OpenRom.Cli -- --help
```

## Outils externes

Comme l'original, les conversions passent par des outils externes qui ne sont pas inclus dans ce dépôt.
Voir [assets/windows/README.md](../assets/windows/README.md) pour la liste et l'emplacement attendu.
Tout ce qui n'en dépend pas fonctionne sans eux : détection, CUE, fusion de BIN, M3U, en-têtes, ZIP,
1G1R, renommage par DAT, IP.BIN, GDI, création de patchs DCP (sans xdelta) et SSP.

## Différences avec l'original

- Les fonctions renvoient des objets typés au lieu de `Map<String, dynamic>` ; leurs méthodes `ToJson()`
  reprennent les clés JSON d'origine.
- La sortie des outils externes est transmise ligne par ligne pendant l'exécution (progression en direct),
  et `Converter.Stop()` arrête réellement l'outil en cours.
- `HeaderRemover.RemoveHeader` sur place : l'original vide le fichier quand source et destination sont
  identiques ; ici le résultat passe par un fichier temporaire.
- `BinMerger.MergeBins` : les index d'une piste sont décalés de la taille des fichiers précédents.
  L'original soustrait en plus l'INDEX 01 de la piste, ce qui fausse les pistes commençant par un pregap.
- `BsdiffEncoder` : même résultat, mais le tableau de suffixes est construit par doublement de préfixe
  au lieu d'un tri par comparaison directe (quadratique sur des données répétitives).
- La recherche du dossier `assets` remonte jusqu'à 6 niveaux (3 dans l'original) pour trouver
  `assets/` à la racine de la solution depuis Visual Studio.
- `AppConfig.ConfigDirectoryOverride` permet de déplacer `%APPDATA%\OpenROM` (utilisé par les tests).
- Patchs IPS : les enregistrements sont écrits à leur propre adresse (les patchs non triés s'appliquent
  correctement), l'extension de troncature est écrite quand la ROM modifiée est plus courte, et un patch
  EBP n'interprète plus ses métadonnées JSON comme une troncature.
- Patchs PPF : le constructeur écrit l'en-tête PPF 3.0 standard (`PPF30`).
- Patchs APS N64 : l'en-tête de cartouche n'est intégré que pour une vraie image N64 ; l'original l'écrit
  pour tout fichier et produit alors des patchs que son propre patcheur refuse.
- Interface : pas de processus `openrom-core` intermédiaire, elle appelle le Core directement. La question
  « CD ou DVD ? » n'est posée que pour les ISO/IMG non reconnus. Le patch DCP « même dossier » écrit dans
  un dossier voisin `<disque>_patched`, puisque le Core refuse d'écrire dans le dossier source.
  L'éditeur IP.BIN enregistre aussi le numéro de produit, la version et la date.
- La variable d'environnement `OPENROM_CONFIG_DIR` déplace le dossier de configuration (mode portable).
- Détection : 3DO, CD-i et PC-FX sont reconnues (l'original ne les détecte pas), ainsi que la Dreamcast
  dans les ISO/BIN (signature `SEGA SEGAKATANA`), et un `.cue` est
  identifié d'après sa première piste de données (pas forcément la première piste : un CD PC Engine
  commence par de l'audio) au lieu de son propre texte. PS1 et PS2 sont reconnues par le système de
  fichiers du disque (identifiant `PLAYSTATION`, puis `BOOT` ou `BOOT2` dans `SYSTEM.CNF`), et la
  signature PC Engine est cherchée dans le deuxième secteur, là où elle se trouve réellement.
- L'option « Vorbis » pour les CHD de CD est remplacée par un mode « compatibilité maximale » (codec `cdzl`
  seul). L'original envoyait à chdman un codec `cdav` qui n'existe pas, et la conversion échouait.
- Mode « Lossy FLAC » (absent de l'original) : avant la conversion en CHD, les pistes audio d'une image
  CUE/BIN passent par un portage de FSLAC (Christian Helmrich, licence BSD) : les blocs qui coûteraient
  le plus de débit au FLAC sont requantifiés sur moins de bits, avec mise en forme du bruit ; les blocs
  faciles restent intacts. Le débit est ainsi plafonné vers 400 kbit/s (`--lossy-rate` pour le régler).
  Irréversible ; les pistes de données ne sont jamais modifiées (codecs `cdlz,cdzl,cdfl`).
  Voir `LossyAudio.cs`.
- Fichiers TOC de cdrdao : reconnus par leur contenu, même sous un nom en `.iso` (ce que chdman écrit
  quand on extrait un CD vers un nom qui ne finit ni par `.cue` ni par `.gdi`), et convertibles en CHD.
  Un CHD de CD demandé en « ISO » ressort désormais en BIN/CUE au lieu de produire un tel fichier.
- TOC écrits par chdman pour un disque dont le pregap est stocké dans l'image : le pregap y est déclaré
  « ZERO … START … » alors que ses secteurs sont aussi dans le BIN. Relu tel quel, il est compté deux fois
  et la piste de données est décalée (CHD qui ne démarre nulle part). OpenROM le détecte grâce à l'adresse
  inscrite dans les secteurs et fait commencer la piste après son pregap.
- Disques « CD-i Ready » (aucune piste de données, le programme est caché au début de la piste audio 1) :
  reconnus comme CD-i en BIN, CUE, TOC et CHD. Les secteurs y sont embrouillés (ECMA-130 annexe B) et
  parfois avec les octets inversés deux à deux ; la détection les remet en clair avant de chercher la signature.
- CLI : en mode `--json`, les lignes de log horodatées ne sont plus mélangées au JSON ; `--quiet` les
  masque ; `--help` existe ; `--read-ipbin` accepte aussi un `.gdi` ; les codes de retour sont réellement
  renvoyés au système.

## Licence

GPL-3.0, comme le projet d'origine dont ce code est dérivé. Voir [LICENSE](../LICENSE).
