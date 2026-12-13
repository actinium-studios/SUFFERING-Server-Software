# SUFFERING-Server-Software
Yes its exactly what it sounds like :3


> [!IMPORTANT]
> If you need help with setup please refer to https://docs.actinium.top/SUFFERING-Server-Software/gettingStarted.html


## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Git, when building from source

## Build from source

Clone the repository and build the project in Release configuration:

```bash
git clone https://github.com/actinium-studios/SUFFERING-Server-Software.git
cd SUFFERING-Server-Software
dotnet restore
dotnet build --configuration Release
```

The compiled assembly is written to `bin/Release/net10.0/`.

## Run from source

Run the server directly with the .NET SDK:

```bash
dotnet run --configuration Release
```

## Publish a release build

Publish a self-contained, single-file executable for Linux:

```bash
dotnet publish SUFFERING-Server-Software.csproj \
  --configuration Release \
  --runtime linux-x64 \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:DebugType=None \
  --output publish/linux-x64
```

Replace `linux-x64` with `linux-arm64` for Linux ARM64. Windows release
archives are single-file but framework-dependent to reduce their size, so
they require the [.NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
for the matching Windows architecture.

macOS releases are provided as a smaller, framework-dependent universal
command-line build containing both `osx-x64` and `osx-arm64` binaries. Install
the [.NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) for
your Mac before running it. After extracting the archive, run it from Terminal:

```bash
unzip SufferingServer-macos-universal.zip -d SufferingServer
cd SufferingServer
./SufferingServer
```

The server requires an interactive terminal; launching it from Finder will
not provide the console input it needs.

## Download a release

Prebuilt release archives are available on the repository's
[Releases page](https://github.com/actinium-studios/SUFFERING-Server-Software/releases).
Choose the archive matching your operating system and CPU architecture:

- `SufferingServer-linux-x64.tar.gz`
- `SufferingServer-linux-arm64.tar.gz`
- `SufferingServer-win-x64.zip`
- `SufferingServer-win-arm64.zip`
- `SufferingServer-macos-universal.zip`

## License

SUFFERING Server Software is licensed under the
[Mozilla Public License 2.0](LICENSE).

MPL-2.0 applies to the source and executable portions covered by this
repository. Modifications to covered source files must remain available under
the MPL-2.0, and distributions must provide the applicable source-code
information required by the license.

### Third-party libraries

The project also distributes or depends on the following libraries. Their
licenses remain separate from and do not replace the project's MPL-2.0 license:

| Library | Version | Purpose | License |
| --- | --- | --- | --- |
| [LiteNetLib](https://github.com/RevenantX/LiteNetLib) | 2.1.5 | Reliable UDP networking | [MIT](https://licenses.nuget.org/MIT) |
| [MoonSharp](https://www.moonsharp.org/) | 2.0.0 | Lua scripting engine | [MIT](https://github.com/moonsharp-devs/moonsharp/blob/master/LICENSE) |
| [Serilog](https://serilog.net/) | 4.4.2 | Structured logging | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) |
| [Serilog.Sinks.Console](https://github.com/serilog/serilog-sinks-console) | 6.1.2 | Console log output | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) |
| [Serilog.Sinks.File](https://github.com/serilog/serilog-sinks-file) | 8.0.0 | File log output | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) |
| [YamlDotNet](https://github.com/aaubry/YamlDotNet) | 18.1.1 | YAML parsing and serialization | [MIT](https://licenses.nuget.org/MIT) |

Copyright and license notices for these libraries are included with their
NuGet packages. Review each upstream license before redistributing a packaged
build.
