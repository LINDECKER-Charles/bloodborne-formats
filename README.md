# Bloodborne.Formats

.NET library that reads and writes the file formats of Bloodborne (PS4, version 1.09). It is the shared base of the Bloodborne mods, such as [bloodborne-mod-auto-from-storage](https://github.com/LINDECKER-Charles/bloodborne-mod-auto-from-storage), which include it as a git submodule.

| Format | Support |
|---|---|
| DCX | decompress and compress |
| BND4 | read; files edited in place (same size) |
| PARAMDEF | read |
| PARAM | read; fields edited in place (no row insertion yet) |
| FMG | read |
| EMEVD | read and write |

The library ships no game files. You need your own dump of the game: point the code at the dump folder that holds `dvdroot_ps4`. A copy of the PS4 `/app0` folder works.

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

Then reference `lib/bloodborne-formats/src/Bloodborne.Formats/Bloodborne.Formats.csproj` from your projects. Your CI must check out submodules.

## License

MIT, see `LICENSE`.
