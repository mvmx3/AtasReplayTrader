# 信号重算审计语义

日期：2026-07-04

ATAS 插件导入研究端 `signals.csv` 后，默认职责是做独立复核，而不是强行复现研究端回测。

## 核心原则

```text
research_expected：研究端认为的成交、出场、盈亏。
atas_replay：插件根据 ATAS 图表 K 线独立重算。
comparison：两者不一致时标记 mismatch，并解释原因。
```

因此，导入信号里的 `params` 只作为研究端元数据，不默认改变插件独立重算规则。

## entry_touch_mode 的含义

研究端可能在 `params` 中写入：

```text
"entry_touch_mode":"directional"
```

这表示研究端当时使用 directional 成交语义。例如做空时，研究端要求价格先在入场价下方，然后反抽触碰入场价，才算限价单成交。

插件独立复核不会因为这个字段而改变成交规则。它只会在成交时间不一致时，把该字段用于解释：

```text
entry_touch_rule_diff expected directional_touch actual independent_auto_touch
```

这样可以保留插件发现研究端潜在 bug 或语义差异的能力。
