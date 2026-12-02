# Bloodborne.Formats

Bibliothèque .NET de lecture/écriture des formats de Bloodborne (PS4 1.09), partagée en sous-module git par les
mods Bloodborne. Voir `README.md`.

- Ne jamais versionner de fichier du jeu ni d'extrait binaire du jeu (pas de fixture tirée du dump) : les tests qui
  ont besoin du jeu le lisent via `BB_GAME_DIR` ou `local.settings.json` et sont ignorés sans lui.
- Un format n'est accepté que s'il se relit et se réécrit à l'octet près sur les fichiers du jeu (test dédié).
- Après modification : `dotnet build BloodborneFormats.slnx` (warnings = erreurs) et `dotnet test BloodborneFormats.slnx`.
- `src/Bloodborne.Modding` est l'implémentation de référence du standard bbmod (`docs/bbmod/STANDARD.md`), un
  contrat sur disque partagé par tous les mods : une évolution incompatible passe par une nouvelle version du standard
  (§ 7), et toute attribution d'identifiants par `docs/bbmod/REGISTRE.md`.

## commit

Carte `chemin → scope` (Conventional Commits en français). Les tests prennent le scope du code testé.

| Chemin | Scope |
|---|---|
| `src/Bloodborne.Formats/**`, `tests/Bloodborne.Formats.Tests/**` | `formats` |
| `src/Bloodborne.Modding/**`, `tests/Bloodborne.Modding.Tests/**` | `modding` |
| `README.md`, `CLAUDE.md`, `docs/**` | `docs` |
| `.github/workflows/**`, `.github/dependabot.yml` | `ci` (sans scope) |
| `*.slnx`, `Directory.*.props`, `global.json`, `.gitignore`, `.gitattributes`, `local.settings.example.json`, `LICENSE` | `build` / `chore` (sans scope) |
