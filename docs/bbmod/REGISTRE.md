# Registre des identifiants — standard bbmod

Chaque mod du standard **réserve** dans son `bbmod.json` les identifiants qu'il utilise (`STANDARD.md` § 5). Le
fusionneur refuse deux paquets dont les réservations se recouvrent. Ce registre attribue les plages **avant** d'écrire
un mod, pour que le refus n'arrive jamais chez le joueur.

Pour obtenir une plage : prendre le bloc libre suivant, l'inscrire ici dans le même commit que le mod qui l'utilise.
Un bloc attribué n'est jamais réattribué, même si son mod l'abandonne.

## Drapeaux d'événement (`eventFlags`)

Bloc connu libre dans le jeu 1.09 : `72100900-72100999`. Aucun script du jeu ne le lit (relevé sur les EMEVD et
ESD). D'après l'outil de réparation, ces drapeaux sont persistants dans la sauvegarde. Attribution par dizaines.

Hors de ce bloc : la couche `rebirth` de bbport utilise `72100090-72100093`. N'y touchez pas.

| Plage | Mod (`id`) | Usage |
|---|---|---|
| 72100900-72100939 | `storage-overflow-test` | aide au test : valeurs d'événement (compte de fioles, galets) |
| 72100960-72100979 | `storage-overflow` | vente automatique : diagnostic, verrous du vendeur |
| 72100980-72100989 | `auto-refill` | historique (ancien événement 9990), à ne pas réutiliser |
| 72100990-72100999 | `repair-tool` | pont échos ↔ événement de l'outil de réparation |
| 72100940-72100959 | — | libre |

## Événements EMEVD (`events`)

| Fichier | Plage | Mod (`id`) |
|---|---|---|
| `event/common.emevd.dcx` | 9980-9986 | `storage-overflow` |
| `event/common.emevd.dcx` | 9987-9989 | `storage-overflow-test` (pris sur la dizaine de `storage-overflow`) |
| `event/common.emevd.dcx` | 9990-9999 | `auto-refill` (historique), à ne pas réutiliser |
| `event/m21_00_00_00.emevd.dcx` | 2109990-2109999 | `repair-tool` |
| `event/m24_01_00_00.emevd.dcx` | 12419990-12419999 | `repair-tool` |

Les identifiants des événements de carte suivent deux formes dans le jeu (`2109991` pour m21_00, `12419990` pour
m24_01) : prendre une dizaine en `…99x` du fichier visé. Vérifier qu'elle est libre dans le fichier visé : le fusionneur refusera sinon.

## Textes FMG (`texts`)

| FMG | Plage | Mod (`id`) |
|---|---|---|
| `menu` 30 | 10019900-10019999 | `repair-tool` (messages de diagnostic) |
| `menu` 30 | 10019800-10019849 | `storage-overflow` |
| `menu` 30 | 10019850-10019899 | `storage-overflow-test` |
