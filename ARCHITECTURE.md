# AtasReplayTrader 架构说明

本文档记录当前重构后的模块边界。后续继续拆分或新增功能时，应同步更新本文档。

专题设计记录：

- `TAG_SYSTEM_PLAN.md`：市场偏见、Tag 目录、迁移、UI 与分阶段实现计划。

## 当前状态

当前重构阶段已完成：

- 从单一指标类中拆出核心领域模型。
- 拆出交易定价和基础回测评估逻辑。
- 拆出 JSON 存储。
- 拆出 CSV 导出/恢复导入。
- 新增研究端信号订单 CSV 协议解析，用于 Phase 1 只画图信号接入。
- 拆出 ATAS 统计格式 Excel 导出。
- 删除截图导出和截图增强 Excel 相关职责。
- 增加轻量测试项目，覆盖交易规则、CSV roundtrip、JSON store、ATAS xlsx 包结构。
- 增加市场偏见、稳定 Tag ID、独立 Tag catalog 存储和旧字符串 Tag 自动迁移。

仍保留在指标主类中的职责：

- ATAS `Indicator` 生命周期入口。
- 图表渲染和工具栏绘制。
- 内存中的只读 Ref 交易对照层加载、绘制和预览统计；不进入本地交易存储和导出。
- 鼠标/键盘事件处理。
- WinForms 弹窗。
- ATAS 图表上下文读取，例如当前品种、周期、tick size、K 线定位。
- API probe 相关运行时探测。
- `Smart Import` 的 ATAS 图表运行时适配：通过反射尝试设置周期和自定义日期范围，并在不可用时保留待导入任务供手动切换后自动完成。

## 项目结构

```text
src/
  AtasReplayTrader/
    AtasReplayTrader.csproj
    ReplayTradeJournalIndicator.cs

  AtasReplayTrader.Core/
    Domain/
    Journal/
    Storage/
    ImportExport/

tests/
  AtasReplayTrader.Tests/
```

## 依赖方向

依赖方向必须保持单向。`AtasReplayTrader.Core` 是源码模块，不作为独立 DLL 发布。

```text
AtasReplayTrader 编译包含 AtasReplayTrader.Core 源码
tests 编译包含 AtasReplayTrader.Core 源码
```

`AtasReplayTrader.Core` 不应引用 ATAS DLL、WPF、WinForms 或渲染库。它应该保持为可单独测试的普通 .NET 逻辑。

发布产物保持为单 DLL：

```text
src/AtasReplayTrader/bin/Release/net10.0-windows/AtasReplayTrader.dll
```

不要发布 `AtasReplayTrader.Core.dll`。Core 目录只是源码分层，最终会被编译进主 DLL。

## 模块边界

### AtasReplayTrader

主插件项目，负责和 ATAS 平台交互。

主要文件：

- `ReplayTradeJournalIndicator.cs`

应该放在这里的代码：

- `Indicator` 派生类生命周期方法。
- `OnCalculate`、`OnRender`、`OnRecalculate`。
- 鼠标、键盘、工具栏事件分发。
- 图表坐标、价格坐标、K 线读取。
- WinForms 弹窗。
- ATAS 平台路径、品种、周期、tick size 等上下文。

不应该继续放在这里的代码：

- CSV 字段拼装或 CSV parser。
- JSON 序列化细节。
- ATAS Excel XML 生成细节。
- 不依赖 ATAS 的交易规则。

### Domain

路径：

```text
src/AtasReplayTrader.Core/Domain/
```

负责核心数据结构和枚举。

当前包含：

- `ReplayTrade`
- `MarketBias`
- `TradeTagDefinition`
- `TradeTagCatalog`
- `ReplayCandle`
- `SignalOrder`
- `StoreState`
- `TradeTags`
- `TradeSide`
- `EntryMode`
- `TargetMode`
- `TradeResult`

修改建议：

- 新增交易字段时，优先从 `ReplayTrade` 开始。
- 如果字段需要持久化恢复，同步修改 `ReplayTradeCsv` 和相关测试。
- 如果字段只影响图表显示，不一定要进入 Domain。
- 交易标签的稳定关联属于 `ReplayTrade.TagIds`，名称由 `TradeTagCatalog` 解析；`ReplayTrade.Tags` 和 `TradeTags` 暂时保留用于旧 JSON/CSV 兼容。后续统计不得从备注文本中解析标签。

### Journal

路径：

```text
src/AtasReplayTrader.Core/Journal/
```

负责交易规则和可测试的交易计算。

当前包含：

- `TradePricing`
- `TradePriceResult`
- `TradeEvaluator`
- `TradeTagCatalogService`

修改建议：

- 入场、止损、止盈、RR、手动 TP 等规则修改放这里。
- 同 K 线止损/止盈优先级修改放这里。
- 修改规则时必须补测试。

### Storage

路径：

```text
src/AtasReplayTrader.Core/Storage/
```

负责本地 JSON 存储。

当前包含：

- `ReplayTradeStore`
- `TradeTagCatalogStore`

职责：

- 从 `trades.json` 读取 `StoreState`。
- 将 `StoreState` 保存到 `trades.json`。
- 从 `tag-catalog.json` 读取和保存全局 Tag 目录。
- 处理文件不存在或 JSON 解析失败的回退。

修改建议：

- 如果后续要加版本迁移、备份、压缩或多文件存储，优先扩展这里。
- 不要把 ATAS 平台路径计算放进 Core；路径由指标项目传入。

### ImportExport

路径：

```text
src/AtasReplayTrader.Core/ImportExport/
```

负责不依赖 ATAS 的导入导出格式。

当前包含：

- `ReplayTradeCsv`
- `SignalOrderCsv`
- `AtasWorkbookExporter`

#### ReplayTradeCsv

用途：

- 复盘日志导出。
- 从 CSV 恢复交易。
- 保留恢复列，例如 `replayTradeId`、`replayInstrument`、`replayTimeFrame`。

约定：

- CSV 是复盘数据和恢复导入的主格式。
- 新增需要恢复的字段时，必须同步更新 CSV headers、fields、read 逻辑和 roundtrip 测试。
- 市场偏见使用 `replayBias`，稳定标签 ID 使用 `replayTagIds`，可读名称使用 `replayTags` 和显示列 `tags`；多个值用英文分号连接。旧 CSV 缺少新列时按中性偏见和标签名称兼容导入。

#### ReplayTradeSmartImportPlan

用途：

- 校验 Smart Import CSV 只包含一个品种和一个周期。
- 汇总信号、入场和出场时间，计算实际需要覆盖的交易日期。
- 以最早日期前 5 个自然日、最晚日期后 2 个自然日生成 ATAS 历史数据加载范围。

ATAS 图表切换不进入 Core。`AtasChartAutomation` 位于指标项目中，只通过反射访问当前 ATAS 运行时；任何反射失败都必须回退到待导入状态，不能影响普通 `Import`。

#### SignalOrderCsv

用途：

- 读取研究端导出的 `signals.csv`。
- 固定 Phase 1 `atas-signal-v1` 信号字段，包含 `schema_version`、`record_type`、`signal_time_utc`、`order_time_utc`、`expected_entry_time_utc`、`expected_exit_time_utc`、zone 元数据和回测审计字段。
- 兼容早期简版字段：`signal_time`、`order_time`、`expire_time`。
- 只负责协议解析和基础校验，不依赖 ATAS API，也不触发下单。

约定：

- `signal_id` 在单个文件内必须唯一。
- `side` 支持 `Long`/`Short`、`Buy`/`Sell`、`多`/`空`。
- `*_utc` 时间字段会按 `note_timezone` 转为图表定位时间，UTC 原始时间仍保留在 `SignalOrder` 中用于审计备注。
- 当前图表品种、周期和 tick size 处理由 `ReplayTradeJournalIndicator` 负责；信号价格如果出现半 tick，会按当前品种 tick size 向上取整后绘制。
- 工具栏第三行承载信号入口：`Signal` 导入、`Signal CSV` 导出标准化信号和 ATAS K 线重算结果、`Signal ATAS` 导出 ATAS 重算后的 historical signals workbook。

#### AtasWorkbookExporter

用途：

- 导出接近 ATAS 统计格式的 xlsx。
- 包含三张表：统计、日志、执行。

约定：

- 这里只负责 ATAS Excel。
- 不再维护截图增强 Excel。
- 不应依赖 ATAS API；调用方传入 symbol、tick size 和交易列表。

## 已删除的职责

截图相关功能已从当前架构中移除：

- 交易截图导出。
- Footprint 截图导出。
- 带图片的截图增强 Excel。
- xlsx drawing/media 图片嵌入。

当前导出边界固定为：

```text
CSV: 复盘日志 + 恢复导入
Signal CSV: 研究端订单计划 + 图上展示
ATAS Excel: 对接 ATAS 统计格式
```

## 测试策略

测试项目：

```text
tests/AtasReplayTrader.Tests/
```

当前是无第三方依赖的控制台测试项目，避免引入额外包管理复杂度。

运行方式：

```powershell
dotnet run --project tests/AtasReplayTrader.Tests/AtasReplayTrader.Tests.csproj
```

主项目构建：

```powershell
dotnet build src/AtasReplayTrader/AtasReplayTrader.csproj
```

新增功能时的测试要求：

- 改交易规则：补 `TradePricing` 或 `TradeEvaluator` 测试。
- 改 CSV 字段：补 CSV roundtrip 测试。
- 改 JSON 存储：补 store save/load 测试。
- 改 ATAS Excel：补 xlsx package 或 worksheet 内容测试。
- 改指标 UI/渲染：至少保证主项目构建通过；如果逻辑可抽出，应先抽到 Core 再测试。

## 后续拆分建议

可以继续拆，但建议按风险从低到高推进：

1. `Charting`
   拆出交易区域、pending 状态、toolbar 的绘制计算。

2. `Input`
   拆出键盘和鼠标命令映射。

3. `UI`
   拆出备注编辑、导入文件选择、导出目录选择。

4. `AtasInterop`
   拆出 ATAS API probe 和运行时反射探测。

5. `Application`
   如果功能继续增多，可增加服务层，把主类变成更薄的协调入口。

## 修改指南

常见需求应该改哪里：

```text
新增交易字段:
  Domain/ReplayTrade.cs
  ImportExport/ReplayTradeCsv.cs
  tests/AtasReplayTrader.Tests

修改 RR/TP/SL 规则:
  Journal/TradePricing.cs
  Journal/TradeEvaluator.cs
  tests/AtasReplayTrader.Tests

修改 CSV 导出列:
  ImportExport/ReplayTradeCsv.cs
  tests/AtasReplayTrader.Tests

修改研究信号 CSV:
  Domain/SignalOrder.cs
  ImportExport/SignalOrderCsv.cs
  ReplayTradeJournalIndicator.cs
  tests/AtasReplayTrader.Tests

修改 ATAS Excel:
  ImportExport/AtasWorkbookExporter.cs
  tests/AtasReplayTrader.Tests

修改文件保存位置:
  ReplayTradeJournalIndicator.cs
  Storage/ReplayTradeStore.cs 仅在存储机制变化时修改

修改图表上的显示:
  ReplayTradeJournalIndicator.cs
  后续拆出 Charting 后改 Charting 模块
```

## 维护原则

- Core 不依赖 ATAS。
- 主指标类只处理平台上下文、渲染、用户输入和流程协调。
- 可测试的业务逻辑优先放到 Core。
- 删除不用的导出路径，不保留隐藏分支。
- 每完成一轮拆分，都运行 build 和 tests。
- 每新增一个模块或改变模块职责，都更新本文档。
