# Outils externes (Windows)

Déposer ici les exécutables utilisés par les conversions. Ils ne sont pas fournis avec le dépôt :
chacun a sa propre licence et doit être récupéré auprès de son projet d'origine.

| Clé | Fichier attendu | Utilisé pour |
|---|---|---|
| `chdman` | `chdman.exe` | CHD (création, extraction, vérification) |
| `maxcso` | `maxcso.exe` | CSO / ZSO |
| `ecm` | `ecm.exe` | ECM (compression) |
| `unecm` | `unecm.exe` | ECM (décompression) |
| `extract-xiso` | `extract-xiso.exe` | XISO (Xbox) |
| `nodtool` | `nodtool.exe` | RVZ / WIA / WBFS / GCZ |
| `xdelta3` | `xdelta3.exe` | patchs DCP avec xdelta |
| `nkit` | `nkit\nkit.exe` ou `nkit.exe` | NKit, WUD / WUX / WUA |
| `saturn-patcher` | `saturn-patcher.exe` | patchs Saturn |
| `xgdtool` | `XGDTool.exe` | CCI / ZAR (Xbox 360) |

Un outil absent d'ici est cherché dans le `PATH`. Un chemin personnalisé peut aussi être défini par clé
dans `%APPDATA%\OpenROM\config.json`, par exemple `{ "chdman": "D:\\Outils\\chdman.exe" }`.

Vérifier le chemin retenu pour un outil :

```bash
openrom-core --tool-path chdman
```
