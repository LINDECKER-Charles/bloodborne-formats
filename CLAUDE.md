# Bloodborne.Formats

Bibliothèque .NET de lecture/écriture des formats de Bloodborne (PS4 1.09), partagée en sous-module git par les
mods Bloodborne. Voir `README.md`.

- Ne jamais versionner de fichier du jeu ni d'extrait binaire du jeu (pas de fixture tirée du dump) : les tests qui
  ont besoin du jeu le lisent via `BB_GAME_DIR` ou `local.settings.json` et sont ignorés sans lui.
- Un format n'est accepté que s'il se relit et se réécrit à l'octet près sur les fichiers du jeu (test dédié).
- Après modification : `dotnet build BloodborneFormats.slnx` (warnings = erreurs) et `dotnet test BloodborneFormats.slnx`.

## commit

Carte `chemin → scope` (Conventional Commits en français). Les tests prennent le scope du code testé.

| Chemin | Scope |
|---|---|
| `src/Bloodborne.Formats/**`, `tests/Bloodborne.Formats.Tests/**` | `formats` |
| `README.md`, `CLAUDE.md` | `docs` |
| `.github/workflows/**`, `.github/dependabot.yml` | `ci` (sans scope) |
| `*.slnx`, `Directory.*.props`, `global.json`, `.gitignore`, `.gitattributes`, `local.settings.example.json`, `LICENSE` | `build` / `chore` (sans scope) |
