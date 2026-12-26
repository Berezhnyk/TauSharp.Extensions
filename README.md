# TauSharp.Extensions

Extensions for [TauSharp](https://github.com/Berezhnyk/TauSharp), a coding agent for the terminal and the desktop. Each has its own package on nuget.org and its own versions.

| Extension | What it adds |
|---|---|
| [TauSharp.Extensions.WebAccess](src/TauSharp.Extensions.WebAccess) | Web search, and reading web pages and PDFs |

## Install

In the desktop app, open **Settings > Extensions > Find more** and search for the name. In the terminal:

```sh
tausharp install nuget:TauSharp.Extensions.WebAccess
```

## Develop

You need the .NET 11 SDK.

```sh
dotnet test --solution TauSharp.Extensions.slnx
dotnet build src/TauSharp.Extensions.WebAccess
tausharp -e src/TauSharp.Extensions.WebAccess/bin/Debug/net11.0/TauSharp.Extensions.WebAccess.dll
```

To add an extension, make a folder under `src/` with the name of its package, a project like the one next to it, a `README.md` and a `CHANGELOG.md`, and add the project to `TauSharp.Extensions.slnx`. `src/Directory.Build.props` has what all packages share. See also [how to write an extension](https://github.com/Berezhnyk/TauSharp/blob/main/docs/extensions.md).

To publish one, raise `Version` in its project, describe the version in its `CHANGELOG.md`, and run the workflow **Release** on `main` with the name of the package.

## License

[Apache-2.0](LICENSE), Copyright 2026 Ivan Berezhnyk. Keep the [NOTICE](NOTICE) in copies.
