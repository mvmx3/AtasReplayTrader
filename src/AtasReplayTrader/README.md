# ATAS Replay Trade Journal

`Replay Trade Journal` is an ATAS custom indicator for replay journaling. It records hypothetical replay trades, draws F5/F6-style risk and reward zones, recalculates results when settings change, and exports CSV files for review or later restore.

## Core Features

- Direction modes: `Long` and `Short`
- Entry modes:
  - `Mkt Q`: market-style replay entry near the signal candle close
  - `Limit W`: manual limit entry, then stop price
  - `Mid E`: limit entry at the signal candle midpoint, then stop price
- Fixed reward-risk ratio per trade
- Batch reward-risk re-analysis with `Batch RR` and `Apply RR`
- Configurable mouse side button actions
- Per-trade notes shown on the chart and preserved by CSV export/import
- `Delete` removes the selected replay trade
- `Esc` cancels the current pending action and selection
- CSV export that preserves the analysis columns through `remarks3`
- ATAS-style XLSX export for completed replay trades
- Restore columns appended after `remarks3` for future replay-trade import
- CSV import for restoring replay trades on the matching chart

## Shortcuts

- `Alt + A`: set direction to `Long`
- `Alt + S`: set direction to `Short`
- `Alt + Q`: set mode to `Market`
- `Alt + W`: set mode to `Limit`
- `Alt + E`: set mode to `Midpoint`
- `Delete`: delete selected replay trade
- `Esc`: cancel pending entry/selection

Mouse side buttons are configurable in indicator parameters:

- `XButton1 action`
- `XButton2 action`

Available actions:

- `PriceAction`: use the clicked price for the current workflow
- `ToggleSide`: toggle `Long` / `Short`
- `None`: disable the side button

Defaults:

- `XButton1 action = PriceAction`
- `XButton2 action = ToggleSide`

## Workflow

1. Add the indicator to an ATAS chart.
2. Set stable options in the toolbar or parameters:
   - `RR`
   - `Batch RR`
   - `Lots`
   - `Offset`
   - `Export directory`
3. Select direction with the UI or `Alt + A/S`.
4. Select mode with the UI or `Alt + Q/W/E`.
5. Review the chart normally. Left click is not used for creating replay trades.
6. The signal candle is the rightmost visible candle on the chart.
7. Use the configured price-action side button to place replay prices.

To add notes, select a replay trade on the chart, click `Note`, edit `Note 1/2/3`, and save. Non-empty notes are shown under the trade label.

### Market Mode

In `Mkt Q` mode, click the stop-loss price.

Entry is calculated from the signal candle close:

- Long: signal candle close + offset ticks
- Short: signal candle close - offset ticks

### Limit Mode

In `Limit W` mode:

1. First price-action click: limit entry price
2. Second price-action click: stop-loss price

If the limit order is never filled, the result is `no_fill`.

### Midpoint Mode

In `Mid E` mode, click only the stop-loss price.

Entry is automatically set to the signal candle midpoint:

```text
(high + low) / 2
```

The midpoint entry is evaluated like a limit order.

## Replay Result Rules

- Market mode is filled on the signal candle.
- Limit and midpoint modes start looking for a fill from the candle after the signal candle.
- If a limit/midpoint order is filled and the fill candle also hits the stop, the trade is recorded as a loss.
- If stop and target are both touched in the same candle, the conservative result is used: stop-loss first.
- Open trades are updated as new candles are calculated.

## Batch RR

Use `Batch RR` and `Apply RR` to test a different reward-risk ratio on all replay trades for the current instrument.

`Apply RR`:

- directly updates each trade's current `RewardRiskRatio`
- recalculates each target
- reruns replay evaluation
- does not change the existing export workflow

## Export

Click `Export` to write:

- `backtest-trades-yyyyMMdd-HHmmss.csv`

The export directory defaults to the desktop. Use `Browse` to select it with a system folder picker.

If `Export directory` is empty, files fall back to the default `ReplayTradeJournal` folder under the ATAS data path.

CSV keeps the analysis-sheet shape through `remarks3`, then appends restore columns:

```csv
replayTradeId,replayInstrument,replayTimeFrame,replaySide,replayMode,replayResult,replaySignalTime,replayEntryTime,replayExitTime,replayEntryPrice,replayStopPrice,replayTargetPrice,replayExitPrice,replayRiskPoints,replayRewardRiskRatio,replayLots,replayPointValue,replayRMultiple,replayMaxFavorablePoints,replayMaxAdversePoints,replayMaxFavorableMoney,replayMaxAdverseMoney,replayTimeZone,replayCreatedAt,replayNote1,replayNote2,replayNote3
```

Notes are written to the original `备注1/备注2/备注3` columns and to the appended `replayNote1/replayNote2/replayNote3` columns. These restore columns are intended for rebuilding this indicator's replay trades later. They do not try to restore ATAS native drawings or other indicators' lines.

Click `ATAS` to write an ATAS-style workbook:

```text
ATAS_statistics_replay_yyyyMMdd_HHmmss.xlsx
```

The workbook contains the same three Chinese-named sheets used by ATAS statistics exports: statistics, log, and executions. Only completed replay trades (`Win` / `Loss`) are exported. `Open` and `NoFill` trades are skipped because they do not have a complete entry/exit pair.

`ATAS export symbol` controls the symbol written to the workbook. Leave it empty to use the current chart instrument. Commission is exported as `0`.

## Import

Click `Import` to select a CSV file exported by this indicator.

Import is strict:

- restore columns must exist
- `replayInstrument` must match the current chart instrument
- `replayTimeFrame` must match the current chart timeframe
- mismatched files are not imported

If the current chart already has replay trades, the indicator first writes an automatic backup CSV:

```text
backtest-trades-before-import-yyyyMMdd-HHmmss.csv
```

If the backup cannot be written, import stops and existing trades are left unchanged. To skip the automatic backup, manually `Clear` first, then use `Import`.

## Storage

Replay trades are persisted in:

```text
ReplayTradeJournal\trades.json
```

under the ATAS data path.

## Build

```powershell
dotnet build .\AtasReplayTradeJournal.csproj -c Release
```

Build output:

```text
bin\Release\net8.0-windows\AtasReplayTradeJournal.dll
```

Release copy used in this repository:

```text
release\AtasReplayTradeJournal\AtasReplayTradeJournal.dll
```
