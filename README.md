<div align="center">

<img src="docs/assets/banner.jpg" alt="CrossForge — Custom Crosshair Utility" width="760">

# paste valorant code. shoot anywhere.

**External Windows crosshair overlay with instant VALORANT / VCRDB share code import. Zero injection. 0% idle CPU.**

<a href="https://github.com/HarvestCore-official/CrossForge/releases/latest"><img src="https://img.shields.io/github/v/release/HarvestCore-official/CrossForge?style=flat-square&color=00E58F&label=release" alt="Latest release"></a>
<a href="https://github.com/HarvestCore-official/CrossForge/releases"><img src="https://img.shields.io/github/downloads/HarvestCore-official/CrossForge/total?style=flat-square&color=38BDF8&label=downloads" alt="Total downloads"></a>
<img src="https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0EA5E9?style=flat-square" alt="Windows 10/11 x64">
<a href="./LICENSE"><img src="https://img.shields.io/badge/license-MIT-green?style=flat-square" alt="MIT License"></a>
<a href="https://github.com/HarvestCore-official/CrossForge/stargazers"><img src="https://img.shields.io/github/stars/HarvestCore-official/CrossForge?style=flat-square&color=F0A63C&label=stars" alt="GitHub stars"></a>

<table>
<tr>
<td align="center" width="25%"><h3>VALORANT / VCRDB</h3>paste share code → instant crosshair<br><sub>Supports Patch 4.05+ codes &amp; builder URLs</sub></td>
<td align="center" width="25%"><h3>0.000% CPU</h3>idle in System Tray<br><sub>Measured 4s window with live overlay</sub></td>
<td align="center" width="25%"><h3>28.8 MB RAM</h3>background Working Set<br><sub>Auto-trimmed when minimized to tray</sub></td>
<td align="center" width="25%"><h3>48 / 48 Passed</h3>automated xUnit tests<br><sub>0 build warnings, 0 binding errors</sub></td>
</tr>
</table>

**[Download](#download) · [Screenshots](#screenshots) · [Features](#features) · [Hotkeys](#hotkeys) · [Safety](#safety--limitations) · [Build](#build-from-source) · [ภาษาไทย](#ภาษาไทย)**<br>
Part of **[HARVEST CORE](https://harvest-core-web.harvestcore-official.workers.dev/product?slug=crossforge)** — free desktop utilities for gamers (not cheats).

</div>

---

## Screenshots

<div align="center">
  <img src="docs/assets/preview.jpg" alt="CrossForge v1.2.0 Dashboard and Crosshair Designer" width="760">
  <br><sub>Actual CrossForge v1.2.0 UI — Overlay Dashboard (left) and Crosshair Designer with VALORANT / VCRDB import (right).</sub>
</div>

---

## Download

Free download via **GitHub Releases** — no .NET Runtime install required:

| Package | Size | Description |
| --- | --- | --- |
| [**`CrossForge-Setup-v1.2.0.exe`**](https://github.com/HarvestCore-official/CrossForge/releases/download/v1.2.0/CrossForge-Setup-v1.2.0.exe) | 78.7 MB | **Recommended.** Installs to `%LocalAppData%\Programs\CrossForge` (no admin needed). |
| [**`CrossForge-Portable-win-x64.zip`**](https://github.com/HarvestCore-official/CrossForge/releases/download/v1.2.0/CrossForge-Portable-win-x64.zip) | 86.9 MB | Extract anywhere and run `CrossForge.App.exe` directly. |

You can also browse and download from the [HARVEST CORE product page](https://harvest-core-web.harvestcore-official.workers.dev/product?slug=crossforge).

### SHA-256 Checksums (`v1.2.0`)

```text
0bd631b0a4d6ec9a4298de052fa715237761c358d7bd8de1ed9e81d24f491184  CrossForge-Setup-v1.2.0.exe
388248e46940c93886dc9420d311314cccac5ab61cf3c99155737fad5c257bfe  CrossForge-Portable-win-x64.zip
```

Verify in PowerShell:

```powershell
Get-FileHash .\CrossForge-Setup-v1.2.0.exe -Algorithm SHA256
```

---

## Features

- **Instant VALORANT / VCRDB Import** — Copy any Patch 4.05+ share code (`0;s;1;P;...`) or `vcrdb.net/builder?c=...` URL, paste it in, and CrossForge converts colors, outlines, center dots, and inner/outer lines right away. Also accepts Clipboard, `.txt`, `.val`, `.json`, and mixed text snippets.
- **External Click-Through Overlay** — True Win32 layered window (`WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`). Never steals focus, passes every mouse click straight to your game.
- **Multi-Monitor & DPI Aware** — Handles mixed resolutions, negative left-monitor coordinates, Per-Monitor DPI scaling, and game window tracking (`MonitorCenter` or `GameWindowCenter` + X/Y offset).
- **Crosshair Designer & 9 Presets** — Live preview with `1x–8x` zoom, pixel grid, before/after compare, custom image crosshairs (`.png`, `.bmp`, `.ico`, `.webp`, `.jpg`), and 9 built-in presets (`Small Dot`, `Classic Cross`, `Thin Cross`, `Circle`, `Square`, `Diamond`, `Hollow Cross`, `Minimalist`, `T-Cross`).
- **Auto Game Profiles** — Matches foreground game window via standard Windows `SetWinEventHook` and switches your crosshair automatically. Stored locally in SQLite (`%LocalAppData%\CrossForge\crossforge.db`).
- **Lightweight Tray Mode** — Built on `.NET 10` with memory conservation. Closing the window hides it to the System Tray (`28.8 MB` RAM, `0.000%` idle CPU) while keeping your overlay and hotkeys live.
- **6 Themes & Bilingual UI** — Instant `TH / EN` language switch with clean vector icons across all views.

---

## Hotkeys

| Hotkey | Action |
| --- | --- |
| `F8` | Toggle Overlay on / off |
| `F9` | Hide / Show crosshair |
| `F10` / `F11` | Next / Previous crosshair profile |
| `Ctrl + Shift + Up / Down` | Scale up / down |
| `Ctrl + Shift + Right / Left` | Opacity up / down |
| `Ctrl + Shift + L` | Lock / Unlock position |
| `Ctrl + Shift + R` | Reset position to center |

All hotkeys can be rebound or cleared inside **Settings**.

---

## Safety & Limitations

- **External desktop overlay only (not a cheat):** No DLL injection, no game memory reading/writing, no kernel drivers, and no game file edits.
- **Display mode:** Requires **Borderless Windowed** or **Windowed** mode. Exclusive Fullscreen games can draw over desktop overlays.
- **Dynamic crosshair:** Firing/movement error uses **Manual Dynamic Mode** (left-click simulation only) because CrossForge never reads game memory.
- **Anti-cheat notice:** CrossForge cannot guarantee 100% approval from every game's anti-cheat policy. Check your game's rules and use at your own discretion.
- **VCRDB profile pages:** Builder URLs (`vcrdb.net/builder?c=...`) decode instantly. Profile URLs that require client-side scripts open in your browser so you can copy the share code directly.

---

## Build from Source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows:

```powershell
git clone https://github.com/HarvestCore-official/CrossForge.git
cd CrossForge
dotnet build CrossForge.sln -c Release
dotnet test CrossForge.sln -c Release
```

Optional installer build uses [Inno Setup 6](https://jrsoftware.org/isinfo.php) with `installer/CrossForge.iss`.

---

## ภาษาไทย

**CrossForge** คือโปรแกรมแสดงเป้ากลางจอภายนอก (External Crosshair Overlay) สำหรับ Windows 10/11 (64-bit) — **ไม่ใช่โปรแกรมโกง**

- **จุดขายหลัก:** ก๊อปโค้ดเป้าจากเกม **VALORANT** หรือเว็บ **VCRDB** มาวางในโปรแกรมเพื่อแปลงใช้งานกับทุกเกมได้ทันที (ตั้งค่าเกมเป็น **Borderless Windowed** หรือ **Windowed**)
- **คลิกทะลุไม่ขโมยโฟกัส:** รองรับหลายจอ ปรับขนาด/ความโปร่งใสเรียลไทม์ มี 9 พรีเซ็ต และออกแบบเป้าเพิ่มเองได้
- **เบาเครื่องสุดๆ:** พับลง System Tray เหลือ RAM ~`28.8 MB` และ CPU `0.000%`
- **วิธีดาวน์โหลด:** โหลด [`CrossForge-Setup-v1.2.0.exe`](https://github.com/HarvestCore-official/CrossForge/releases/download/v1.2.0/CrossForge-Setup-v1.2.0.exe) (แนะนำ) หรือ [`CrossForge-Portable-win-x64.zip`](https://github.com/HarvestCore-official/CrossForge/releases/download/v1.2.0/CrossForge-Portable-win-x64.zip) หรือดูหน้าแนะนำสินค้าได้ที่ [HARVEST CORE](https://harvest-core-web.harvestcore-official.workers.dev/product?slug=crossforge)
- **คีย์ลัดหลัก:** `F8` เปิด/ปิด Overlay, `F9` ซ่อน/แสดงเป้า, `F10`/`F11` สลับเป้า, `Ctrl+Shift+ลูกศร` ปรับขนาดและความโปร่งใส
- **หมายเหตุความปลอดภัย:** ไม่มีการ Inject DLL ไม่อ่าน/เขียนหน่วยความจำเกม และไม่แก้ไขไฟล์ตัวเกม อย่างไรก็ตาม นโยบาย Overlay ภายนอกขึ้นอยู่กับแต่ละเกม ผู้ใช้ควรตรวจสอบและตัดสินใจด้วยตนเอง

---

## License

[MIT](./LICENSE) © 2026 HARVEST CORE
