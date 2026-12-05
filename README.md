# ZetaX Clicker

### [⬇ Download ZetaX.exe](https://github.com/Kdena10/ZetaX/releases/latest/download/ZetaX.exe)

No install needed: download it and double-click. Works on Windows 10/11.

![preview](docs/preview.png)

## Quick start

1. Open `ZetaX.exe`.
2. Click the mouse wheel (Mouse 3) to turn it on.
3. Hold left click in your game and it clicks for you. Normal clicks stay normal.

Want it to click by itself without holding anything? Switch **Mode** to **Standard**: it left-clicks nonstop from the moment you turn it on until you press the toggle again.

> If Windows shows "Windows protected your PC", click **More info → Run anyway**. It shows up because the exe isn't signed.

## How it works

- **Toggle** with a global keyboard hotkey (Ctrl/Alt/Shift + key), a **side button / mouse wheel click**, or the **power button**. The default is Mouse 3 (wheel click).
- **Two modes**:
  - **Hold** (default): while it's on, **hold left click** and it clicks for you. Let go and it stops instantly.
  - **Standard**: it **left-clicks on its own** as soon as it's on, until you press the toggle again. Nothing to hold.
- **Hold delay** (0–1000 ms, Hold mode only): quick clicks shorter than the delay stay normal.
- **CPS range from 1 to 100**: every click picks a random CPS inside the range and a random press time (40–60% of the cycle).
- **Right click**: optional, same behavior when holding right click.
- **Block-hit**: with the option on, holding **left + right** alternates block (right) and hit (left) on every click. If you release only left while still holding right, the block stays held.
- **Collapsible panel**: the arrow at the top, next to minimize, hides the settings and leaves only the power button and CPS. The state is saved.
- **Overlay**: small label in the top-left corner of the screen; clicks pass right through it.
- **Custom hotkey**: click the toggle box and press a combination with Ctrl, Alt or Shift. Combinations already used by another app are rejected.
- **Clean exit**: removes the hook, releases any synthetic button and restores the Windows timer resolution.
- It never auto-clicks while the ZetaX window itself is focused.

## Build

**Visual Studio**: open `ZetaX.csproj` and build `Release | x64`. The exe goes to `bin\Release\`.

**Without Visual Studio**: double-click `build.bat`. It uses the `csc.exe` that ships with Windows and outputs `bin\ZetaX.exe`.

**.NET Framework MSBuild**:
```
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe ZetaX.csproj /p:Configuration=Release
```

Requires .NET Framework 4.8, which already comes with Windows 10/11.

## Project layout

| File | Contents |
|---|---|
| `src/Program.cs` | Entry point. `--snapshot file.png` renders a preview of the UI without installing the hook. |
| `src/Engine.cs` | Global mouse hook (`WH_MOUSE_LL`), click threads, CPS range, hotkey. |
| `src/Gfx.cs` | Colors, fonts, text helpers, rounded rectangles, background, vector logo. |
| `src/Overlay.cs` | Small click-through status window. |
| `src/SystemWindow.cs` | Main window: layout, drawing, input and settings. |
| `src/Sfx.cs` | UI sounds, generated in memory. |
| `assets/zetax.ico` | Exe and taskbar icon. To regenerate it: `ZetaX.exe --make-icon assets\zetax.ico`. |
| `assets/logo.webp` | Original logo artwork. The app and the icon use a vector version (`Gfx.Logo`). |

## Settings

Saved to `ZetaX.cfg` next to the exe. If it doesn't exist, settings are read from an old `AutoClicker.cfg`, if there is one.

```
cpsmin=14
cpsmax=18
delay=100         # ms holding before it starts clicking
toggle=3          # 3 = wheel click, 4/5 = side buttons; 0 when using a keyboard hotkey
hotkeymodifiers=6 # bits: Ctrl=2, Alt=1, Shift=4
hotkeykey=117     # virtual key code; 0 disables the keyboard hotkey
right=0
blockhit=0
mode=0            # 0 = Hold, 1 = Standard (clicks on its own until toggled off)
overlay=1
collapsed=0       # collapsed panel
sound=1           # 0 turns off the UI sounds
scale=72          # window size in % (50 to 150)
x=...  y=...      # window position
```

## Where to change things

- **CPS range limits**: `SMIN`/`SMAX` in `SystemWindow.cs`.
- **Defaults**: static fields at the top of `Engine.cs`.
- **Colors**: the UI is monochrome. `Gfx.Bright` (values and active controls), `Gfx.Dim` (labels), `Gfx.Faint`/`Gfx.Rule` (details and tracks). Color only shows up in the red X of the name and in the status dot (`Gfx.Accent` on, `Gfx.Hot` clicking), in `Gfx.cs`.
- **Layout**: the `R*` rectangles in `SystemWindow.cs`, with design size `W`×`H`.
- **Click logic**: `Engine.Worker`. It sends alternating UP/DOWN while the physical button is held, and always sends a final UP so the button never gets stuck.
