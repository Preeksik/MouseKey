# MouseKey

Control the mouse cursor from your keyboard. MouseKey turns itself on when you unplug your mouse and turns itself off when you plug one back in.

It is a small Windows app in a single `.exe`, with no installation and no dependencies.

## Features

- Detects when no mouse is connected and enables mouse mode automatically
- Moves the cursor with acceleration: a tap moves one pixel, holding a key speeds up
- Left, right and middle click, dragging and scrolling
- Every key can be reassigned in the settings window
- Skips keyboards that report themselves as a mouse, which many gaming keyboards do
- Quits when a game from your list is running (see the warning below)
- Can start with Windows and runs in the system tray

## Getting started

1. Download `MouseKey.exe` from the [Releases](../../releases) page.
2. Run it. The settings window opens.
3. Unplug your mouse, or press `Ctrl + Alt + M`.

The app is not code-signed and it uses a keyboard hook, so Windows or your antivirus may show a warning. You can build it yourself from source instead (see below).

## Warning: online games and anti-cheat

**Quit MouseKey before playing online games with anti-cheat.** MouseKey is not a cheat and does not touch game files or memory, but it uses a global keyboard hook and sends simulated mouse input. Anti-cheat software may treat that as a macro tool, block the game or penalize your account.

- Turning mouse mode off or hiding the window is not enough, because the app keeps running. Use **Quit**.
- By default, MouseKey quits when it detects a game from its list, and it does not start while one is running. You can edit the list in the settings window.
- This is a safety net, not a guarantee. The list does not cover every game, and a game is only detected after it has started, usually within two seconds. An anti-cheat service may already be running by then.
- MouseKey does not restart by itself when you close the game.

MouseKey does not try to hide from anti-cheat software and never will. You use it alongside games at your own risk.

## Default keys

| Key | Action |
|---|---|
| `Ctrl + Alt + M` | Turn mouse mode on or off |
| Arrow keys | Move the cursor |
| `Right Ctrl` | Left click (hold to drag) |
| `Right Shift` | Right click |
| `Page Up` / `Page Down` | Scroll |
| Not assigned | Middle click |

If your keyboard has no Right Ctrl, as on some laptops, assign another key to left click in the settings window.

The on/off shortcut must be a key combination. Right Alt (AltGr) does not count as Alt, so it stays free for typing accented letters.

While mouse mode is on, the assigned keys do not type or perform their usual function. `Ctrl`, `Alt` or `Win` combined with a movement or scroll key still works as a normal shortcut.

## If it does not turn on automatically

Open the settings window and look at the device list. Anything ticked there counts as a mouse. Untick devices that should be ignored, such as:

- a laptop touchpad
- a wireless receiver that stays plugged in
- a keyboard that reports itself as a mouse and was not recognized by name

## Building from source

You need Windows with .NET Framework 4.x, which is included in Windows 10 and 11. No Visual Studio or SDK is required.

1. Close MouseKey if it is running.
2. Run `build.bat`.

This creates `MouseKey.exe` in the same folder.

## Known limitations

- MouseKey cannot control windows running as administrator unless it is also run as administrator.
- It does not work on the lock screen or in UAC prompts.

## Privacy

MouseKey reads key presses only to act on the keys you assigned. It does not log them. It checks the names of running programs only to find games from your list, and it makes no network connections. Settings are stored in `%APPDATA%\MouseKey\settings.ini`.

## Roadmap

- Linux version
- macOS version

## License

[MIT](LICENSE)
