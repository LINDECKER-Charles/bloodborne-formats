# Bloodborne.Formats

.NET library that reads and writes the file formats of Bloodborne (PS4, version 1.09). It is the shared base of the Bloodborne mods, such as [bloodborne-mod-auto-from-storage](https://github.com/LINDECKER-Charles/bloodborne-mod-auto-from-storage), which include it as a git submodule.

| Format | Support |
|---|---|
| DCX | decompress and compress |
| BND4 | read; files edited in place (same size), or the archive rebuilt with files of any size |
| PARAMDEF | read |
| PARAM | read; fields edited in place (integers, bit fields, floats); rows inserted |
| FMG | read; texts added, everything else kept byte for byte; or written whole on a template's groups |
| EMEVD | read and write |
| ESD (talk scripts) | read and write: machines, states, conditions, commands; evaluators kept as bytecode |
| TPF | read and write; BC7 encode and decode, PS4 tiling (menu icons) |

The library ships no game files. You need your own dump of the game: point the code at the dump folder that holds `dvdroot_ps4`. A copy of the PS4 `/app0` folder works.

Every writer reproduces the game's files byte for byte when nothing is changed, checked by a test on each file of
the game.

## Bloodborne.Modding: the bbmod standard

`src/Bloodborne.Modding` lets several mods change the **same** game files (gameparam, `common.emevd`, talk scripts,
texts) without overwriting each other. Each mod ships a package (`bbmod.json` plus its patches). The merger applies
every installed package on the file the game would load without them, and writes one merge for bbport
(`<mods>/zz-bbmod`) or shadPS4 (`<game>-mods`).

- [docs/bbmod/STANDARD.md](docs/bbmod/STANDARD.md): the contract (French).
- [docs/bbmod/ADOPTER.md](docs/bbmod/ADOPTER.md): converting a mod.
- [docs/bbmod/REGISTRE.md](docs/bbmod/REGISTRE.md): the event flag, event and text ranges assigned to each mod.

## Build and test

```
dotnet build BloodborneFormats.slnx
dotnet test BloodborneFormats.slnx
```

Some tests read real game files. They run only when `BB_GAME_DIR`, or `gameDir` in `local.settings.json` (copy it from `local.settings.example.json`), points at a dump. Otherwise they are skipped, as on CI.

## Use as a submodule

```
git submodule add https://github.com/LINDECKER-Charles/bloodborne-formats.git lib/bloodborne-formats
```

Then reference `lib/bloodborne-formats/src/Bloodborne.Formats/Bloodborne.Formats.csproj` from your projects, and
`lib/bloodborne-formats/src/Bloodborne.Modding/Bloodborne.Modding.csproj` to install mods through the bbmod standard.
Your CI must check out submodules.

## License

MIT, see `LICENSE`.
