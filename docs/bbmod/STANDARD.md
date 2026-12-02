# Standard bbmod — version 1

Format d'échange qui permet à plusieurs mods Bloodborne (PS4 1.09, bbport et shadPS4) de modifier les **mêmes fichiers
du jeu** sans s'écraser : `gameparam`, `common.emevd`, les scripts de dialogue (ESD), les textes (FMG).

Sans ce standard, bbport et shadPS4 ne savent que **remplacer** un fichier : sur un même chemin, le dernier mod chargé
gagne et annule l'autre sans prévenir. Avec lui, chaque mod livre ses **modifications** sous forme déclarative, et un
**fusionneur** unique les applique toutes sur le fichier que le jeu chargerait sans elles.

Le standard est le **contrat sur disque** décrit ici, pas une bibliothèque. L'implémentation de référence est
`src/Bloodborne.Modding` (C#) du dépôt `bloodborne-formats`, que chaque outil de mod embarque en sous-module. Deux outils de versions différentes doivent donc
s'accorder par ce document et par les numéros de version qu'il impose (§ 7).

## 1. Vocabulaire

| Terme | Sens |
|---|---|
| **Paquet** | Ce qu'un mod livre au standard : un dossier `<id>/` avec `bbmod.json` et les fichiers qu'il cite. |
| **Fusion** | Le dossier unique que le fusionneur écrit : les fichiers du jeu fusionnés, les paquets installés, le relevé de fusion. |
| **Base** d'un fichier | La copie que le jeu chargerait **sans la fusion** : dump (mise à jour comprise), couches générées par bbport, `<jeu>-mods`, mods ordinaires chargés avant la fusion. |
| **Porteur** | Personnage du jeu dont le script de dialogue (ESD) tourne en continu et accueille des greffes : lanternes, Poupée. |
| **Greffe** | Fragment d'ESD inséré dans le script d'un porteur, accroché à un état de sa machine racine. |

## 2. Emplacements

### bbport
- **Fusion** : `<dossier des mods>/zz-bbmod/`. Le dossier des mods vaut `mods_dir` du launcher, à défaut `<bbport>/mods`.
  - `dvdroot_ps4/…` : les fichiers fusionnés, seuls lus par bbport.
  - `bbmod/mods/<id>/` : les paquets installés.
  - `bbmod/merge.json` : le relevé de fusion (§ 6).
  - `LISEZMOI.txt`.
- bbport ignore tout ce qui est hors de `dvdroot_ps4` (`scripts/mods.py`, `content_root`). Les paquets n'apparaissent
  donc pas comme des mods dans « Mods & patches » : un seul interrupteur, `zz-bbmod`, active ou coupe tous les mods
  du standard.
- **Ordre** : la fusion doit être chargée **après** tout mod ordinaire qui fournit un fichier qu'elle écrit. bbport
  suit `mods.json` (`order`, `disabled`) puis l'ordre alphabétique des nouveaux dossiers. Le fusionneur **lit**
  `mods.json`, sans jamais l'écrire, et refuse la fusion si un mod chargé après `zz-bbmod` fournit un fichier fusionné.

### shadPS4
- Une seule superposition : `<jeu>-mods/`. Fichiers fusionnés dans `<jeu>-mods/dvdroot_ps4/…`, paquets et relevé dans
  `<jeu>-mods/bbmod/…`. Le jeu ne lit jamais `/app0/bbmod`.
- Un fichier de `<jeu>-mods/dvdroot_ps4` que le fusionneur n'a pas écrit (absent du relevé) n'est jamais remplacé sans
  accord explicite (`--force`). Avec cet accord, il sert de base et une copie est gardée dans `bbmod/base/`. Elle est
  restaurée quand plus aucun paquet ne touche ce fichier.

## 3. Le paquet : `bbmod.json`

```jsonc
{
  "standard": 1,                   // version du standard que le paquet exige (§ 7)
  "id": "storage-overflow",        // ^[a-z0-9][a-z0-9-]{1,39}$, stable, unique
  "name": "Storage overflow",
  "version": "1.2.0",
  "order": 0,                      // facultatif : ordre d'application (croissant, puis id)
  "reserves": {                    // identifiants que ce mod possède (§ 5)
    "eventFlags": ["72100960-72100979"],
    "events": ["9980"],
    "texts": []
  },
  "patches": [ /* § 4 */ ]
}
```

- Les chemins cités par un paquet sont **relatifs à son dossier**. `..` et les chemins absolus sont refusés.
- Les chemins du jeu (`file`, `path`) s'écrivent sous `dvdroot_ps4`, avec des `/` : `event/common.emevd.dcx`.

## 4. Les modifications

Toutes sont appliquées sur la base, dans l'ordre des paquets. Ce qui suit dit quand deux paquets sont **en conflit** :
un conflit arrête la fusion, rien n'est écrit, et le message nomme les deux paquets.

### 4.1 `param` : champs de lignes existantes

```jsonc
{ "kind": "param", "param": "EquipParamGoods",
  "rows": { "1230": { "maxRepositoryNum": { "max": 198 }, "isAutoReplenish": { "set": 1 } } } }
```

- `param` : nom du fichier dans `gameparam.parambnd` (sans `.param`). Le champ est nommé comme dans le PARAMDEF du jeu.
- Version 1 : champs **entiers** seulement (`s8` à `u32`, champs de bits compris). Les flottants et les chaînes ne
  sont pas couverts.
- Opérations :
  - `set` : impose la valeur ;
  - `max` : au moins cette valeur ;
  - `min` : au plus cette valeur.
- Valeur hors de la plage du type du champ : refusée.
- Fusion d'un même champ par plusieurs paquets :
  - toutes les opérations doivent être les mêmes ;
  - `set` exige des valeurs identiques ;
  - `max` prend le maximum, base comprise : la valeur n'est jamais abaissée ;
  - `min` prend le minimum, base comprise.
  - Mélanger les opérations est un conflit.
- Ajouter une ligne n'est pas couvert par la version 1.

### 4.2 `emevd` : événements ajoutés

```jsonc
{ "kind": "emevd", "file": "event/common.emevd.dcx", "fragment": "events/common.emevd" }
```

- `fragment` : un fichier EMEVD **décompressé** (un `.dcx` est accepté aussi), au format du jeu, écrit par un outil
  qui le relit à l'octet près.
- Son **événement 0**, s'il existe, est la liste des instructions à **ajouter à la fin** de l'événement 0 de la base.
  Les fichiers de zone (`m21.emevd`, …) n'en ont pas : un fragment pour eux n'ajoute que des événements.
  Ce sont typiquement des `2000:0` qui lancent les événements du paquet. La fusion est refusée si l'événement 0 de la
  base contient une instruction de fin (`1000:2/4/6/8`, `1003:2/4/6/8/10/13/16`, `1005:2`) : les lignes ajoutées
  pourraient ne pas s'exécuter. L'événement 0 du fragment n'a pas de paramètres.
- Ses autres événements sont **ajoutés**. Leurs identifiants doivent être réservés par le paquet (`events`) et absents
  de la base. Remplacer ou modifier un événement existant n'est pas permis.
- Seuls les événements du fragment comptent : ses fichiers liés et sa table de chaînes sont ignorés, la base garde
  les siens. Un fragment peut donc partir d'une copie de n'importe quel EMEVD du jeu.
- Ordre : fragments ajoutés dans l'ordre des paquets.

### 4.3 `esd` : greffes sur les porteurs

```jsonc
{ "kind": "esd", "carriers": ["lamp", "doll"], "fragment": "talk/seller.esd" }
```

- `carriers` : noms du **catalogue des porteurs** (§ 4.3.1). Un nom de groupe vaut tous ses scripts.
- `fragment` : un fichier ESD décompressé, au format du jeu. Sa **machine de greffe** est la machine 0, ou la seule
  machine du fichier :
  - **état 0** (accroche) : ses conditions sont **insérées en tête** de l'état d'accroche du porteur, dans leur ordre.
    L'état n'a aucune commande d'entrée, de sortie ou de maintien ; ses conditions peuvent porter des commandes de
    passage (le pont prouvé en jeu y efface son drapeau de requête) ;
  - **état 1** (retour) : vide. Toute transition vers lui revient à l'état d'accroche du porteur ;
  - **états 2 et suivants** : la greffe. Ils sont recopiés dans la machine racine du porteur et renumérotés après le
    plus grand identifiant existant, dans l'ordre croissant.
- Les **autres machines** du fragment sont des **machines auxiliaires**, que la greffe (ou une autre auxiliaire) appelle
  par une commande de banque 6 dont l'identifiant est celui de la machine, avec ses arguments. Elles sont recopiées
  dans le script du porteur sous de **nouveaux identifiants**, juste sous la plus basse machine appelée du script
  (le jeu les numérote en descendant depuis `0x7FFFFFFF`), dans l'ordre du fragment ; les appels sont renumérotés.
  Dans une auxiliaire, l'argument `k` de l'appel se lit `k B8` (`EsdExpression.Argument`).
  - **état 0** : départ ;
  - une condition **sans cible** est un retour : elle porte la commande de retour `7:-1` ;
  - l'appelant attend la fin par la forme du jeu : une condition sans cible `B9 BA !=`
    (`EsdExpression.CallFinished`) dont les sous-conditions mènent à la suite.
- Vérifications statiques (refus sinon) :
  - identifiants d'état positifs et uniques ;
  - une condition qui porte des sous-conditions n'a pas de cible, comme dans le jeu ; toute autre condition est une
    transition, dont la cible est un état du fragment autre que 0 : pas de sortie de machine ;
  - chaque état de la greffe est atteint depuis l'état 0 et atteint l'état 1 : le porteur ne reste jamais bloqué ;
  - la greffe ne porte aucune commande de retour (banque 7) : elle revient par l'état 1 ;
  - un appel de machine (banque 6) ne vise qu'une auxiliaire du fragment, et aucune auxiliaire ne s'appelle
    elle-même, directement ou non ;
  - dans une auxiliaire, chaque transition reste dans la machine, chaque condition sans cible revient, chaque état
    est atteint depuis l'état 0 et mène à un retour.
- Plusieurs paquets sur un même porteur : leurs conditions d'accroche sont insérées dans l'ordre des paquets, avant
  celles du jeu. **[non vérifié en jeu]** : plusieurs greffes sur une même accroche.
- **Obligations de l'auteur d'une greffe**, que le fusionneur ne peut pas vérifier :
  - ses conditions d'accroche sont **fausses au repos** : chaque passage par la greffe relance l'appel de l'état
    d'accroche, donc le menu de la lanterne ou de la Poupée ;
  - elles sont fausses tant que le joueur dialogue avec le porteur ;
  - une greffe qui ne peut pas finir son travail se verrouille (drapeau) au lieu de se relancer à chaque image.

#### 4.3.1 Catalogue des porteurs (version 1)

Relevé hors ligne sur le dump 1.09 et la couche `rebirth` de bbport. Le fusionneur vérifie la forme de chaque racine
sur la base avant de greffer, et refuse si elle a changé.

| Nom | Scripts | Machine racine | Accroche | Forme vérifiée de la racine |
|---|---|---|---|---|
| `lamp-main` | 44 scripts de lanterne : `t<carte><n>.esd`, n = 000-003, dans les 15 cartes principales hors Rêve | 0 | état 1 | état 0 → 1 sans condition ; état 1 = un seul appel (banque 6), aucune condition |
| `lamp-chalice` | `t290110`-`t290118` dans `m29_00_00_00.talkesdbnd` | 1 | état 1 | identique |
| `lamp` | `lamp-main` + `lamp-chalice` | | | |
| `doll` | `t210304`-`t210306` dans `m21_00_00_00.talkesdbnd` | 1 | état 1 | état 0 → 1 ; état 1 = un appel, puis la condition `IsClientPlayer() == 1` |

- Un porteur de lanterne n'est actif que si sa lanterne est **allumée** : l'événement commun 7000 le désactive avant.
- La portée de son script quand le joueur s'éloigne du porteur est **en cours de vérification**.
- La liste exacte des scripts, avec les entités de leurs porteurs, est dans `CarrierCatalog`.

### 4.4 `fmg` : textes ajoutés

```jsonc
{ "kind": "fmg", "bundle": "menu", "fmg": 30,
  "texts": { "72100960": { "engus": "Sold", "frafr": "Vendu" } } }
```

- `bundle` : `menu` ou `item` (`msg/<langue>/<bundle>.msgbnd.dcx`). `fmg` : identifiant du FMG dans le paquet.
- Toutes les langues du jeu sont écrites. Une langue absente prend le texte `engus`, qui est obligatoire.
- Identifiants réservés par le paquet (`texts`) et absents de la base. Remplacer un texte existant n'est pas permis.
- Le FMG est réécrit trié par identifiant, un groupe par suite d'identifiants consécutifs. Les identifiants sans
  texte du jeu n'y figurent plus : le jeu les lit de la même façon (texte absent).

### 4.5 `file` : fichier entier

```jsonc
{ "kind": "file", "path": "chr/c9999.chrbnd.dcx", "source": "files/c9999.chrbnd.dcx" }
```

- Remplace la base entière. Un autre paquet qui touche le même chemin, de quelque manière que ce soit, est en conflit.
- Réservé aux fichiers qu'aucun format ci-dessus ne sait fusionner.

## 5. Identifiants réservés

- Chaque paquet déclare ce qu'il possède : drapeaux d'événement (`eventFlags`), événements EMEVD (`events`), textes
  (`texts`). Entier ou plage `a-b`.
- Deux paquets installés dont les réservations se recouvrent : refus.
- Le fusionneur vérifie que les événements et les textes ajoutés sont dans les réservations. Pour les drapeaux, il ne
  peut lire que la déclaration.
- Les plages attribuées aux mods connus, et la façon d'en demander une, sont dans `REGISTRE.md`.

## 6. Fusion, relevé et état

1. Charger les paquets installés et les valider : schéma, version du standard, `id` uniques, réservations disjointes.
2. Pour chaque fichier du jeu touché, déterminer la **base**, sans la fusion.
   - bbport, du bas vers le haut :
     1. dump : la mise à jour avant le jeu de base ;
     2. couches générées (`out/quit_text`, `out/rebirth`, `out/bbsc_items`, `out/hud_layout`, `out/fov`) ;
     3. `<jeu>-mods` ;
     4. mods activés de `mods.json` chargés avant `zz-bbmod`.
   - shadPS4 : le jeu, puis le fichier étranger adopté avec `--force`.
3. Appliquer les modifications (§ 4), ordre des paquets : `order` croissant, puis `id`.
4. Écrire, seulement si toute la fusion a réussi.
   - **bbport** : bbport charge tout dossier des mods qui a une racine de contenu, même si son nom commence par un
     point. Un dossier n'en a donc une que sous le nom `zz-bbmod`. Étapes :
     1. préparer `.zz-bbmod.merging/`, données sous `dvdroot_ps4.pending` (pas un mod pour bbport) ;
     2. renommer les données de l'ancienne fusion en `dvdroot_ps4.retired`, puis le dossier en `.zz-bbmod.old` ;
     3. renommer `.zz-bbmod.merging` en `zz-bbmod`, puis ses données en `dvdroot_ps4` ;
     4. supprimer `.zz-bbmod.old`.

     À tout instant, bbport charge l'ancienne fusion, la nouvelle, ou aucune.
   - **shadPS4** : la superposition est partagée et ne peut pas être remplacée d'un bloc. Étapes :
     1. adopter les originaux ;
     2. libérer les fichiers qui ne sont plus fusionnés ;
     3. écrire les paquets (`mods.new` puis renommage) ;
     4. écrire le relevé ;
     5. écrire les fichiers, chacun de façon atomique.

     Aucun fichier fusionné n'est jamais hors du relevé.
   - **Reprise** : une opération interrompue laisse ces noms transitoires, ou des sorties qui ne correspondent pas au
     relevé. `status` le signale. L'opération suivante (installation, désinstallation, `refresh`) commence par la
     terminer ou l'annuler.
5. Écrire `bbmod/merge.json` :
   - versions du standard et du fusionneur ;
   - paquets (id, version, empreinte SHA-256 de leur contenu) ;
   - chaque base (fournisseur, chemin, SHA-256), calculée **avant** l'écriture ;
   - chaque fichier écrit (SHA-256).

**État** (`status`) : recalculer les bases et comparer au relevé. Une base changée signifie que la fusion est périmée,
par exemple après une mise à jour de bbport qui régénère `rebirth`, ou après la réinstallation d'un mod ordinaire. Il
faut alors refusionner. bbport ne lance pas le fusionneur au démarrage du jeu : tout outil du standard propose `status`
et refusionne à chaque installation ou désinstallation.

**Désinstaller** un paquet : retirer son dossier, puis refusionner. Sans paquet restant, la fusion est supprimée
entièrement, et seulement si son relevé est présent.

## 7. Versions

- `standard` d'un paquet : la version de ce document qu'il exige. Un fusionneur refuse un paquet d'une version
  supérieure à la sienne : « mettez à jour l'outil ».
- `merge.json` porte la version du standard du fusionneur qui l'a écrit. Un fusionneur plus ancien refuse de
  réécrire une fusion produite par un plus récent. Il ne sait pas relire tous ses paquets.
- Version 1 : ce document. Toute extension (ajout de lignes de param, nouveau type de modification, nouveau porteur)
  passe en version 2. Un fusionneur de version 2 accepte les paquets de version 1.

## 8. Ce que le standard ne fait pas

- Fusionner deux mods **ordinaires** entre eux : ils restent des bases, le dernier chargé gagnant.
- Le co-op seamless (`BB_MODS_GAME_LAST`) fait passer `<jeu>-mods` au-dessus des mods. La base reste calculée dans
  l'ordre normal : à vérifier avant d'utiliser les deux ensemble.
- Les cartes (MSB) : aucune modification de carte n'est standardisée en version 1.
