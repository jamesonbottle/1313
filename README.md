# ScreenShare Receiver

Windows half of a local screen share: Android phone → Windows PC over the regular LAN.

- What - receives, decodes (H.264 or H.265) and plays the phone's screen and sound; optional mouse control of the phone
- Sender - https://github.com/jamesonbottle/1414
- Requires - Windows 11 24H2+, .NET 11 SDK; H.265 needs an HEVC decoder (HEVC Video Extensions or the PC maker's)
- Build and test - CLAUDE.md > Commands
- File map and decisions - CLAUDE.md
- Wire spec - docs/PROTOCOL.md
