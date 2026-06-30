# AtasReplayTrader

ATAS 自定义指标，用于复盘交易记录。它可以在图表上标记模拟复盘交易，绘制风险/收益区间，添加备注，导出 CSV 记录，从 CSV 恢复交易，并导出接近 ATAS 统计格式的工作簿。

## 安装

从 [Releases 页面](https://github.com/mvmx3/AtasReplayTrader/releases/latest) 下载最新的 DLL，然后复制到你的 ATAS 指标目录。

```text
AtasReplayTrader.dll
```

重启 ATAS，然后在自定义指标列表中添加 `Replay Trade Journal`。

## 源码

源码项目位于：

```text
src\AtasReplayTrader
```

## 构建

```powershell
dotnet build .\src\AtasReplayTrader\AtasReplayTrader.csproj -c Release
```
