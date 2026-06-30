# AtasReplayTrader

ATAS custom indicator for replay trade journaling. It lets you mark hypothetical replay trades on the chart, draw risk/reward zones, add notes, export CSV records, restore trades from CSV, and export an ATAS-style statistics workbook.

## Install

Download the latest DLL from the [Releases page](https://github.com/mvmx3/AtasReplayTrader/releases/latest), then copy it into your ATAS indicators folder.

```text
AtasReplayTrader.dll
```

Restart ATAS, then add `Replay Trade Journal` from the custom indicators list.

## Source

The source project is in:

```text
src\AtasReplayTrader
```

## Build

```powershell
dotnet build .\src\AtasReplayTrader\AtasReplayTrader.csproj -c Release
```

## Notes

Only this plugin is included in this public package. Other local ATAS plugins are intentionally excluded.
