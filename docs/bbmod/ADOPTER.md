# Adopter le standard bbmod

Ce guide convertit un mod qui livre des fichiers entiers (dossier ordinaire dans `mods/` de bbport ou dans
`<jeu>-mods`) en un **paquet** fusionné avec les autres. Le contrat lui-même est dans [STANDARD.md](STANDARD.md) ; les
identifiants attribués sont dans [REGISTRE.md](REGISTRE.md).

## 1. Pourquoi

bbport et shadPS4 ne savent que **remplacer** un fichier. Deux mods qui livrent `event/common.emevd.dcx`, un même
`talkesdbnd` ou un même `menu.msgbnd` : le dernier chargé gagne, l'autre disparaît sans erreur. C'est le cas
aujourd'hui de `AutoRefillFromStorage` (gameparam), de la réparation d'armes (`m24_01` emevd et talk, `menu.msgbnd`
×22) et de la vente du surplus (gameparam, `common.emevd`, talk des lanternes et de la Poupée).

## 2. Ce que le mod livre désormais

Un dossier `<id>/` avec `bbmod.json` et les fichiers que celui-ci cite. Chaque fichier entier se convertit ainsi :

| Ce que le mod livrait | Ce qu'il livre | Kind |
|---|---|---|
| `param/gameparam/gameparam.parambnd.dcx` | la liste des champs changés, ligne par ligne | `param` |
| `event/<carte>.emevd.dcx` | un EMEVD décompressé avec **seulement** ses événements, et un événement 0 avec ses lignes `2000:0` | `emevd` |
| `script/talk/<carte>.talkesdbnd.dcx` | un ESD d'**une machine** greffé sur des porteurs du catalogue | `esd` |
| `msg/<langue>/menu.msgbnd.dcx` ×22 | les textes nouveaux, par langue, `engus` obligatoire | `fmg` |
| tout autre fichier | le fichier, exclusif sur son chemin | `file` |

Règles qui reviennent le plus :

- **Réserver** ses identifiants dans `REGISTRE.md` avant de les utiliser : drapeaux, événements, textes. Les
  déclarer dans `reserves`. Événements et textes hors réservation : refusés.
- **Ne rien remplacer** : ni événement, ni texte, ni état ESD du jeu. On ajoute, on accroche.
- **Param** : opérations `set`, `max` ou `min` sur des champs entiers. Préférer `max`/`min` dès que le sens s'y
  prête : deux mods qui relèvent une même limite se cumulent au lieu d'entrer en conflit.
- **Greffe ESD**, obligations que le fusionneur ne peut pas vérifier :
  - conditions d'accroche **fausses au repos et pendant un dialogue** avec le porteur : chaque passage relance son
    menu ;
  - un travail impossible à finir se **verrouille** (drapeau) au lieu de se relancer à chaque image.

## 3. Installer, désinstaller, vérifier

L'implémentation de référence est `src/Bloodborne.Modding` de `bloodborne-formats`, que le mod prend déjà en
sous-module (`lib/bloodborne-formats`). Référencer
`lib/bloodborne-formats/src/Bloodborne.Modding/Bloodborne.Modding.csproj` ; une correction se fait dans
`bloodborne-formats`, jamais dans une copie.

```csharp
var game = GameInstall.Open(gameDir);
ModTarget target = onBbport
    ? new BbportTarget(bbportDir, modsDir, game)  // modsDir = mods_dir du launcher, à défaut <bbport>/mods
    : new Shadps4Target(game);

target.Install(packageDir);          // installe ou remplace ce paquet, puis refusionne tout
target.Remove("repair-tool");        // désinstalle, refusionne les autres ; le dernier retire zz-bbmod
MergeStatus status = target.Status(); // base changée, fusion désactivée, mod chargé après zz-bbmod…
```

- Toute erreur est une `BbmodException` dont `Problems` liste **tous** les problèmes trouvés. Rien n'est écrit tant
  que la fusion n'a pas entièrement réussi.
- `Install(…, force: true)` n'a de sens que sous shadPS4 : prendre comme base un fichier de `<jeu>-mods` que bbmod
  n'a pas écrit. Une copie en est gardée et remise en place à la désinstallation.

## 4. Migrer une installation existante

L'ancien dossier ordinaire du mod **doit disparaître** avant l'installation du paquet. Sinon il reste une base : sa
version entière du fichier passe sous la fusion, et la greffe ou les événements s'appliquent **deux fois**.

1. L'outil du mod repère son ancien dossier (par son nom) et propose de le retirer.
2. Puis `Install(packageDir)`.
3. L'utilisateur garde `zz-bbmod` en dernier dans « Mods & patches ». `Status()` le signale sinon.

## 5. Pour la réparation d'armes

| Livrable actuel | Paquet `repair-tool` |
|---|---|
| `event/m24_01_00_00.emevd.dcx`, `event/m21_00_00_00.emevd.dcx` | un fragment `emevd` par carte : événements 12419990-12419991 et 2109991, et leurs `2000:0` en événement 0 |
| `script/talk/m24_01_00_00.talkesdbnd.dcx` | si le changement est un **ajout** au comportement d'une lanterne : greffe `esd` sur `m24_01_00_00/t241000.esd` (ou `lamp`) |
| `msg/*/menu.msgbnd.dcx` | `fmg` sur le bundle `menu`, FMG 30, textes 10019900-10019999 |
| drapeaux 72100990-72100992 | `reserves.eventFlags` : `72100990-72100999` |

- Si le changement du script de dialogue **modifie un menu existant** (entrée ajoutée au menu de la lanterne), il
  n'est pas une greffe au sens de la version 1.
  - Il passe alors en `file` : exclusif sur ce bundle, donc incompatible avec toute greffe sur les lanternes de
    `m24_01`.
  - Ou il se reformule en greffe.
  - Le remonter dans ce dépôt : une modification « entrée de menu » est le premier candidat de la version 2.
- Mettre `standard: 1` et un `id` stable : `repair-tool`, déjà au registre.
