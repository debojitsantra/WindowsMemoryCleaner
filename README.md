# Memory Cleaner

A standalone Windows 10+ WPF app for the five manual memory actions.

## Build and run

Install the .NET 8 SDK on Windows, then run this from the `MemoryCleanerApp` directory:

```powershell
dotnet run
```

For Standalone Exe:

```powershell
dotnet publish MemoryCleanerApp.csproj -c Release -r win-x64 --self-
  contained true -p:PublishSingleFile=true
```

it will be under `bin\Release\net8.0-windows10.0.19041.0\win-
  x64\publish\MemoryCleaner.exe`

## Based on [theantipopau/omencore](https://github.com/theantipopau/omencore)
