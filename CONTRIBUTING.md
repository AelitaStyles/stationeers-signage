# Contributing

## Workflow
- **Bug fixes & small changes**: open a PR directly.
- **New features or breaking changes**: open an issue first.

## Building & Testing
- Follow [README.md](README.md#building) to set up `stationeers-uikit` and build.
- Match existing code style; Release builds must pass with 0 warnings and 0 errors (`dotnet build Signage.csproj -c Release`).
- Test in-game (singleplayer, plus multiplayer and save/load where relevant).

## AI Policy
Applies to maintainers and contributors alike:
- **Code**: AI coding tools are allowed for drafting, refactoring, and debugging, but design, review, and in-game testing must be human-led. If you submit AI-assisted code, you must understand every line, test it in-game, and answer review questions; PRs that fail this will be closed.
- **Art, models & audio**: No AI-generated assets. All visual and audio assets must be human-made or properly licensed.

## Licence
Contributions are licensed under the [MIT License](LICENSE).
