<div align="center">

<img src="Images/solarnewedited.png" alt="Solar Client" width="128" />

# Solar Client

**A Roblox launcher with an in-game overlay that stays out of your way until you need it.**

[![License][badge-license]](LICENSE)
[![Build][badge-build]][actions]

</div>

Solar Client is a custom bootstrapper for Roblox on Windows. It launches and keeps Roblox up to date like the official
launcher does, and adds the **Solar Overlay**: a HUD over the game, and a menu of floating windows one key press away.

> [!IMPORTANT]
> The only official place to download Solar Client is the [Releases page][releases] of this repository.

<div align="center">

![The Solar Overlay over a game, with the HUD Mods window open](Images/overlay-preview.png)

</div>

## Solar Overlay

Press **Shift+Tab** in game to open the overlay, and **Shift+Tab** or **Esc** to go back. While you play it shows only
the HUD and lets every click through to the game.

### The dock and its windows

A dock along the bottom of the screen opens floating windows, each of which can be dragged by its header, resized from
any edge or corner, and **pinned** to stay on screen, faded, after the overlay is closed.

| Window | What it does |
| --- | --- |
| **HUD Mods** | Switch HUD widgets on and off, set each one up, and drag them anywhere on screen with **Edit HUD Layout**. Three profiles (Default, PvP, Chill) keep separate layouts. |
| **Server** | Where the server you're on is hosted (city, country and flag, via [RoValra][rovalra]), its IP address, uptime, job ID and your ping. |
| **Achievements** | The badges of the experience you're in, which of them you've earned, and how far along you are. |
| **Friends** | Who's online and what they're playing, with **Join** to go straight to a friend's server. |
| **Browser** | A web browser built on WebView2, with an address bar that searches Google for anything that isn't an address, and bookmarks for Roblox, Rolimons, YouTube and Google. |
| **Settings** | The overlay's own settings (below). |

### HUD widgets

- **Keystrokes** — W, A, S, D, space and both mouse buttons as you press them. Optional **clicks per second** counter,
  a **compact WASD-only** mode, adjustable background opacity and a choice of highlight colours (the Solar gradient by
  default).
- **Ping** — round trip to the game server, optionally coloured green, yellow or red by latency.
- **Server Info** — the server's region with its country flag, and optionally its uptime and job ID.

Widgets snap to the nearest corner of the screen, so they stay in place when the game window is resized.

### Glass

The overlay is styled after macOS and visionOS: dark, translucent glass with a soft highlight along the top edge.

- **Static Glass** — a tinted pane the overlay draws itself. Works everywhere.
- **Adaptive Acrylic** — Windows blurs the game behind the dock and the open windows. When Windows won't blur (for
  example with transparency effects turned off, or in energy saver), the glass is drawn solid instead.

Glass opacity, the size of the whole overlay (75–150%), and whether the dock can be moved and resized freely are all
adjustable, and everything is remembered between sessions.

## Launcher

Solar Client keeps the launcher features of the projects it's built on, among them:

- An editor for FastFlags, and for Roblox's own in-game settings
- Mods for Roblox's fonts, cursors, sounds and more
- Discord Rich Presence, with server invites
- Channel switching, a cache cleaner, and support for Roblox Studio

## Requirements

- Windows 10 or later (64-bit)
- [.NET 8 Desktop Runtime][dotnet8] (x64)
- [Microsoft Edge WebView2 Runtime][webview2], for the overlay's browser. Windows 11 comes with it.

## Privacy

Solar Client doesn't collect anything about you. Some features do talk to other services:

- **Server region** sends the IP address of the server you're on to [RoValra][rovalra] (and to ipinfo.io if RoValra
  can't place it). It's off until you turn it on.
- **Friends** and **Achievements** read from Roblox's APIs. Seeing your friends, and which badges you've earned, needs
  the launcher to be allowed to use your Roblox session, which is also off until you turn it on.
- Remote configuration (announcements and a FastFlag safety switch) is still fetched from Fishstrap's servers.

## Building from source

```sh
git clone --recursive https://github.com/SmartProjector20/Solar-Client.git
cd Solar-Client
dotnet build -c Release
```

To get a single `SolarClient.exe`, as releases are built:

```sh
dotnet publish Bloxstrap/Bloxstrap.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```

The output lands in `Bloxstrap/bin/Release/net8.0-windows10.0.17763.0/win-x64/publish/`. The project folder and C#
namespaces are still named `Bloxstrap`, which keeps the code easy to compare with the projects it's built on.

## Acknowledgements

Solar Client is an independent fork, and isn't affiliated with or endorsed by the projects below.

- [Fishstrap][fishstrap] by returnrqt and contributors, which Solar Client is forked from
- [Bloxstrap][bloxstrap] by pizzaboxer and contributors, which Fishstrap is built on
- [WPF UI][wpfui] by lepoco, for the launcher's interface
- [RoValra][rovalra], whose API locates game servers

Solar Client is not affiliated with Roblox Corporation.

## License

Solar Client is released under the [MIT License](LICENSE), as are Fishstrap and [Bloxstrap](LICENSE.Bloxstrap).

[badge-license]: https://img.shields.io/github/license/SmartProjector20/Solar-Client?style=flat-square&color=ff9f0a
[badge-build]:   https://img.shields.io/github/actions/workflow/status/SmartProjector20/Solar-Client/ci-release.yml?branch=main&style=flat-square&label=build
[actions]:       https://github.com/SmartProjector20/Solar-Client/actions
[releases]:      https://github.com/SmartProjector20/Solar-Client/releases

[dotnet8]:   https://dotnet.microsoft.com/download/dotnet/8.0
[webview2]:  https://developer.microsoft.com/microsoft-edge/webview2/
[rovalra]:   https://www.rovalra.com
[fishstrap]: https://github.com/fishstrap/fishstrap
[bloxstrap]: https://github.com/bloxstraplabs/bloxstrap
[wpfui]:     https://github.com/lepoco/wpfui
