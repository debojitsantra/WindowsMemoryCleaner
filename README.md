# Memory Cleaner

A standalone Windows 10+ WPF app for the five manual memory actions.

## Build and run

Install the .NET 8 SDK on Windows, then run this from the `MemoryCleanerApp` directory:

```powershell
dotnet run
```

For Standalone Exe:

```powershell
dotnet publish .\MemoryCleanerApp.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -m:1 -o .\standalone
```

it will be under `standalone\MemoryCleaner.exe`

## Based on [theantipopau/omencore](https://github.com/theantipopau/omencore)
