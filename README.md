# ScreenShare Receiver

Windows half of a local screen share: Android phone → Windows PC over the regular LAN.

- What - receives, decodes and plays the phone's screen and sound; optional mouse control of the phone
- Sender - https://github.com/jamesonbottle/1414
- Requires - Windows 11 24H2+, .NET 11 SDK
- HEVC - optional; needs a Windows HEVC decoder (codec pack), otherwise the phone is asked for H.264
- Build and test - CLAUDE.md > Commands
- File map and decisions - CLAUDE.md
- Wire spec - docs/PROTOCOL.md
