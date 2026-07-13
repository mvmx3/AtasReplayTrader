# ATAS 复盘交易日志

`AtasReplayTrader` 是一个 ATAS 自定义指标，用于复盘交易记录。它会记录模拟复盘交易，绘制类似 F5/F6 的风险和收益区间，在设置变化时重新计算结果，并导出 CSV 文件以便复盘或后续恢复。

## 核心功能

- 方向模式：`Long` 和 `Short`
- 入场模式：
  - `Mkt Q`：接近信号 K 线收盘价的市价式复盘入场
  - `Limit W`：手动指定限价入场价，然后指定止损价
  - `Mid E`：使用信号 K 线中点作为限价入场价，然后指定止损价
- 每笔交易使用固定盈亏比
- 可切换 `Fixed RR` / `Manual TP`：固定盈亏比自动计算止盈，或手动点击结构止盈价
- 通过 `Batch RR` 和 `Apply RR` 批量重算盈亏比
- `Stats` 显示已完成交易数、多单数量、空单数量和胜率，展开后可查看交易夏普、日夏普、当前值与 Batch 预览
- 可配置鼠标侧键动作
- 每笔交易可添加备注，备注会显示在图表上，并随 CSV 导出/导入保留
- `Context` 行提供 `Manage Tags`，用于维护全局 Tag 目录、查看使用次数，以及增加、改名、启停或删除 Tag
- `Context` 行提供完整的 `中性偏见`、`多头偏见`、`空头偏见` 三选一；新交易保存创建时的偏见快照
- `Tag Stats` 打开独立统计窗口，按 Tag 比较交易笔数、多空、胜率、平均 R、总 R、盈亏比、夏普和最大回撤
- 可对选中交易手动指定出场 K 线，用于修正单根 K 内无法从 OHLC 判断先后顺序的情况
- `Delete` 删除选中的复盘交易
- `Esc` 取消当前待处理操作和选择
- CSV 导出会保留分析列直到 `remarks3`
- 可导出接近 ATAS 统计格式的 XLSX 工作簿
- 在 `remarks3` 后追加恢复列，便于后续导入复盘交易
- 可从匹配当前图表的 CSV 恢复复盘交易
- `Smart Import` 可从 CSV 推断周期和日期范围，尝试自动切换图表并在数据载入后完成导入
- 可将另一份复盘 CSV 作为只读 `Ref` 对照层叠加到当前图表
- 可读取研究端导出的 `signals.csv`，只在图上绘制挂单、止损、止盈，不做真实下单

## 快捷键

- `Alt + A`：方向设为 `Long`
- `Alt + S`：方向设为 `Short`
- `Alt + Q`：模式设为 `Market`
- `Alt + W`：模式设为 `Limit`
- `Alt + E`：模式设为 `Midpoint`
- `Alt + T`：切换 `Fixed RR` / `Manual TP`
- `Alt + R`：为选中复盘交易指定出场 K 线
- `Delete`：删除选中的复盘交易
- `Esc`：取消待处理入场或选择

鼠标侧键可以在指标参数中配置：

- `XButton1 action`
- `XButton2 action`

可选动作：

- `PriceAction`：在当前流程中使用点击位置的价格
- `ToggleSide`：切换 `Long` / `Short`
- `None`：禁用该侧键

默认值：

- `XButton1 action = PriceAction`
- `XButton2 action = ToggleSide`

## 使用流程

1. 将指标添加到 ATAS 图表。
2. 在工具栏或参数中设置稳定选项：
   - `RR`
   - `Batch RR`
   - `Lots`
   - `Offset`
   - `Export directory`
3. 使用界面或 `Alt + A/S` 选择方向。
4. 使用界面或 `Alt + Q/W/E` 选择模式。
5. 正常查看图表。左键不会用于创建复盘交易。
6. 图表最右侧可见 K 线会被作为信号 K 线。
7. 使用配置为价格动作的鼠标侧键放置复盘价格。

编辑交易上下文时，先在图表上选中一笔复盘交易，点击 `Tags/Note`。窗口中可以修正该笔交易的市场偏见、搜索并多选已有 Tag，以及编辑 `Note 1/2/3`。偏见、Tag 和非空备注会显示在图表交易标签下方。

`Manage Tags` 打开全局 Tag 目录管理窗口。已被交易使用的 Tag 删除时，可以选择停用并保留历史，或确认后永久从相关交易移除。交易只能从目录中选择 Tag，不再直接输入任意 Tag 名称。

`Tag Stats` 提供 Tag 总览、搜索、列排序和最低样本量筛选。可以切换 `Actual` 与当前 `Batch RR` 预览；选中某个 Tag 后，会比较包含该 Tag 的交易、其他交易和该 Tag 的 Batch 结果。Tag Batch 只做预览，不修改交易数据。

修正出场时，先在图表上选中一笔复盘交易，点击 `Exit R` 或按 `Alt + R`，然后用鼠标左键点击应该判定为出场的 K 线。该 K 线只触及止盈则记为 `Win`，只触及止损则记为 `Loss`，如果同一根同时触及止盈和止损，按保守规则记为 `Loss`。

### 止盈模式

`Fixed RR` 是默认模式，按当前 `RR` 自动计算止盈价。

`Manual TP` 用于结构止盈。创建交易时先按当前入场模式点击入场/止损，随后再点击一次止盈价。指标会根据入场价、止损价、止盈价反算该笔交易的实际盈亏比。

`Apply RR` 只会批量更新 `Fixed RR` 交易，不会覆盖 `Manual TP` 交易的手动止盈价。

做多时必须满足：

```text
止损价 < 入场价 < 止盈价
```

做空时必须满足：

```text
止盈价 < 入场价 < 止损价
```

### 市价模式

在 `Mkt Q` 模式中，点击止损价。

入场价根据信号 K 线收盘价计算：

- Long：信号 K 线收盘价 + offset ticks
- Short：信号 K 线收盘价 - offset ticks

### 限价模式

在 `Limit W` 模式中：

1. 第一次价格动作点击：限价入场价
2. 第二次价格动作点击：止损价

如果限价单始终没有成交，结果会记录为 `no_fill`。

### 中点模式

在 `Mid E` 模式中，只需要点击止损价。

入场价会自动设为信号 K 线中点：

```text
(high + low) / 2
```

中点入场会按限价单逻辑评估。

## 复盘结果规则

- 市价模式会在信号 K 线上成交。
- 限价和中点模式会从信号 K 线之后的下一根 K 线开始寻找成交。
- 如果限价/中点订单成交，并且成交 K 线也触发止损，该笔交易记录为亏损。
- 如果同一根 K 线同时触及止损和止盈，使用保守结果：先触发止损。
- `Aggressive entry-bar TP` 默认关闭。开启后，限价/中点的成交 K 未触发止损且影线触及止盈时，会推断为成交 K 内止盈；如果同一根同时触发止损，仍按保守规则先算止损。
- `Exit R` / `Alt + R` 可以手动覆盖选中交易的出场 K。手动点击的 K 线可以早于或晚于自动评估出的出场 K，但不能早于该笔交易的实际入场 K。
- 未结束交易会随着新 K 线计算持续更新。

## 批量盈亏比

使用 `Batch RR` 和 `Apply RR` 可以对当前品种的 `Fixed RR` 复盘交易测试新的盈亏比。

`Apply RR` 会：

- 直接更新每笔交易当前的 `RewardRiskRatio`
- 重新计算每笔交易的目标价
- 重新运行复盘评估
- 跳过 `Manual TP` 交易，不覆盖手动止盈价
- 不改变现有导出流程

## 导出

点击 `Export` 会写出：

```text
backtest-trades-yyyyMMdd-HHmmss.csv
```

导出目录默认是桌面。可以使用 `Browse` 打开系统文件夹选择器来选择目录。

如果 `Export directory` 为空，文件会回退保存到 ATAS 数据路径下默认的 `ReplayTradeJournal` 文件夹。

CSV 会保留分析表结构直到 `remarks3`，然后追加恢复列：

```csv
replayTradeId,replayInstrument,replayTimeFrame,replaySide,replayMode,replayResult,replaySignalTime,replayEntryTime,replayExitTime,replayEntryPrice,replayStopPrice,replayTargetPrice,replayExitPrice,replayRiskPoints,replayRewardRiskRatio,replayTargetMode,replayLots,replayPointValue,replayRMultiple,replayMaxFavorablePoints,replayMaxAdversePoints,replayMaxFavorableMoney,replayMaxAdverseMoney,replayTimeZone,replayCreatedAt,replayBias,replayTagIds,replayTags,replayNote1,replayNote2,replayNote3
```

市场偏见写入 `replayBias`，稳定 Tag ID 写入 `replayTagIds`，可读名称继续写入 `tags` 和 `replayTags`。备注会写入原始的备注列，也会写入追加的 `replayNote1/replayNote2/replayNote3` 列。旧 CSV 没有偏见和 Tag ID 时，默认使用中性偏见并按名称映射到本地 Tag 目录。

点击 `ATAS` 会写出接近 ATAS 统计格式的工作簿：

```text
ATAS_statistics_replay_yyyyMMdd_HHmmss.xlsx
```

工作簿包含 ATAS 统计导出中使用的三个中文工作表：统计、日志、执行。只会导出已完成的复盘交易（`Win` / `Loss`）。`Open` 和 `NoFill` 交易没有完整的入场/出场配对，因此会跳过。

`ATAS export symbol` 控制写入工作簿的品种名称。留空时使用当前图表品种。手续费导出为 `0`。

## 导入

点击 `Import` 选择由本指标导出的 CSV 文件。

导入规则较严格：

- 必须存在恢复列
- `replayInstrument` 必须匹配当前图表品种
- `replayTimeFrame` 必须匹配当前图表周期
- 不匹配的文件不会导入

如果当前图表已有复盘交易，指标会先自动写出备份 CSV：

```text
backtest-trades-before-import-yyyyMMdd-HHmmss.csv
```

如果备份无法写出，导入会停止，现有交易不会被修改。若想跳过自动备份，可以先手动 `Clear`，再使用 `Import`。

### Smart Import

点击 `Smart Import` 后选择复盘 CSV。指标会要求文件内只有一个品种和一个周期，并根据文件中最早、最晚的信号/入场/出场时间计算加载范围：

```text
最早交易日期前 7 个自然日 ... 最晚交易日期后 2 个自然日
```

当前图表品种仍需与 CSV 匹配。指标会尝试调用当前 ATAS 版本的图表运行时接口，一次设置 CSV 周期和上述日期范围。待导入任务会先保存到 `ReplayTradeJournal\smart-import-pending.json`，因此日期切换导致 ATAS 重建图表或指标实例时，新实例仍能继续任务。图表重载完成并出现交易日期的 K 线后，只有成功认领该任务的实例会自动替换该品种、该周期的本地交易，避免重复导入；已有交易仍会先执行与普通 `Import` 相同的备份。

周期和日期切换依赖 ATAS 内部图表接口，不属于指标公开 API。ATAS 更新导致自动切换不可用时，`Smart Pending` 会继续保留待导入任务，并在状态行显示需要手动切换的周期和日期范围。手动调整图表后会自动完成导入，不需要再次选择 CSV。按 `Esc`、点击 `Clear` 或执行普通 `Import` 会取消待导入任务。

## Ref 对照层

点击工具栏底部独立 `Layers` 行中的 `Ref Load`，选择另一份由本指标导出的复盘 CSV。参考交易会以双色区域绘制在当前交易下面，只用于肉眼比较：

- 收益区使用蓝青色边框和极淡填充，风险区使用橙色边框和极淡填充
- 多单的收益区在进场线上方、风险区在下方；空单上下相反
- 两个区域的交界使用 3px 深灰实线表示进场价
- 使用 `REF L` / `REF S` 和小型 `TP` / `E` / `SL` 标签明确方向与价格位置

- 不写入 `trades.json`
- 不参与当前统计、Batch RR、导出
- 不响应选择、备注、手动出场或删除
- `Clear` 只清空当前交易，不清空参考层

`Ref Hide (N)` / `Ref Show (N)` 显示已加载的参考交易数量并切换参考层显隐。`Trade Hide (N)` / `Trade Show (N)` 切换当前交易层整体显隐，便于在交易密集时单独查看当前交易或参考交易；隐藏当前交易层不影响统计、Batch RR、导出和存储。`Ref Clear` 只清空参考层。重新点击 `Ref Load` 可以替换参考文件。参考文件必须匹配当前图表的品种和周期，重载指标后需要重新选择。

`Ref Stats` 常驻显示参考交易的笔数、多空数量和胜率。点击后展开与普通 `Stats` 相同的实际值和 Batch 预览，包括交易夏普、日夏普、最大回撤、盈亏比和连续胜负。Ref Batch 预览直接使用工具栏顶部现有的 `Batch RR`，不会增加独立倍数参数，也不会改写参考 CSV 数据。

## 信号导入

点击 `Signal` 选择研究端导出的 `signals.csv`。也可以在参数中设置 `Signal CSV path` 并开启 `Auto load signal CSV`，插件会在文件修改后自动刷新。

信号相关按钮放在工具栏第三行：

- `Signal`：导入研究端信号 CSV
- `Signal CSV`：导出当前图表已导入的信号，并附加 ATAS K 线重算结果和对比结论
- `Signal ATAS`：把 ATAS 重算后已完成的 historical signals 导出为接近 ATAS 统计格式的工作簿

信号 CSV 字段：

```csv
signal_id,schema_version,record_type,symbol,timeframe,strategy_name,candidate,time_policy,split,side,direction,signal_time_utc,order_time_utc,entry_price,stop_price,target_price,expire_time_utc,signal_valid_for_execution,status,expected_entry_time_utc,expected_exit_time_utc,expected_exit_reason,expected_exit_price,expected_pnl_ticks,expected_r_multiple,risk_ticks,target_r,zone_id,zone_time_utc,stop_zone_id,dominant_side,dominant_size,total_size,order_to_entry_min,same_bar_entry,params,note_timezone,note
```

插件兼容早期简版字段 `signal_time`、`order_time`、`expire_time`。使用 `atas-signal-v1` 时，`*_utc` 时间会按 `note_timezone` 转成图表时间用于定位 K 线，并在备注里保留 UTC 审计信息。

导入时会校验：

- `symbol` 必须匹配当前图表品种；例如 `GC` 可以匹配当前 GC 合约名
- `timeframe` 必须匹配当前图表周期
- `entry_price`、`stop_price`、`target_price` 如果没有落在当前品种 tick size 上，会按当前品种 tick size 向上取整后导入画图，并在状态栏提示数量
- 单个文件内 `signal_id` 不能重复

Phase 1 只画图，不提交订单。信号会以挂单区间显示在图上，备注中包含 `signal_time_utc`、`order_time_utc`、`expected_entry_time_utc`、`expected_exit_time_utc`、zone 信息、策略名、参数和 note。

`Signal CSV` 会写出：

```text
atas-signals-yyyyMMdd-HHmmss.csv
```

该 CSV 保留 `atas-signal-v1` 字段，并追加 ATAS 重算列：

```text
atas_status,atas_entry_time,atas_exit_time,atas_exit_reason,atas_exit_price,atas_pnl_ticks,atas_r_multiple,atas_pnlMoney,result_match,mismatch_reason
```

其中 `pnlMoney` 也会写入 ATAS 重算后的盈亏金额，可直接用于读取 `pnlMoney` 列的分析脚本。`result_match` 用于判断外部 expected 结果和 ATAS 重算结果是否一致；不一致时 `mismatch_reason` 会说明差异。

`Signal ATAS` 会写出：

```text
ATAS_statistics_signals_yyyyMMdd_HHmmss.xlsx
```

## 存储

复盘交易会持久化保存在 ATAS 数据路径下：

```text
ReplayTradeJournal\trades.json
```

## 构建

```powershell
dotnet build .\AtasReplayTrader.csproj -c Release
```

构建输出：

```text
bin\Release\net10.0-windows\AtasReplayTrader.dll
```

发布用 DLL 当前保存在仓库根目录的本地 `release` 文件夹，并通过 GitHub Releases 发布：

```text
release\AtasReplayTrader.dll
```
