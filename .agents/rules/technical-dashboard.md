---
trigger: model_decision
description: Technical IoT/operations dashboard UI design and layout verification rules (WPF, WinUI, Web).
---

# Technical Dashboard UI Rules (Operate Mode)

- **Clarity & Operation first:** Prioritize instant scannability, clear hierarchy, and fast operator actions over decorative visuals.
- **No AI slop:** Avoid loud purple/neon gradients, excessive animations, floating glass gimmicks, emoji clutter, or fabricated KPIs/metrics — every number must come from live data.
- **Responsive layout, zero text clipping:** Always use `Grid` with star/auto sizing, `MinWidth`, `TextWrapping` or clean ellipsis, and auto-height controls with comfortable padding (`Padding="12,6"`). Never hardcode tight fixed `Height` on buttons or labels that clips at 125%–150% DPI.
- **Dual-encoded status:** Communicate `ONLINE/OFFLINE` and `ON/OFF` with both a semantic color badge/dot and an explicit text label.
- **Visual verification required:** Before finishing any desktop UI change, capture screenshots of the real running window at current DPI and at minimum target size (e.g., `1100x680`), inspect them for clipping or misalignment, and fix every defect found.
