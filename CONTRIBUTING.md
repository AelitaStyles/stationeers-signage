# Contributing

## Workflow
- **Bug fixes & small changes**: open a PR directly.
- **New features or breaking changes**: open an issue first.

## Building & Testing
- See [README.md](README.md#building) for build dependencies.
- Match existing code style; Release builds must pass with 0 warnings and 0 errors (`dotnet build Signage.csproj -c Release`).
- Test in-game (singleplayer, plus multiplayer and save/load where relevant).

## AI Policy
- **Code**: AI tools are fine for drafting, refactoring, and debugging, but design, review, and in-game testing must be human-led. Contributors must understand every line they submit and test it in-game; PRs that fail review on this will be closed.
- **Art, models & audio**: No AI-generated assets. All visual and audio assets must be human-made or properly licensed.

## Licence
Contributions are licensed under the [MIT License](LICENSE).
