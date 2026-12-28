# DualFaceCover

A mod for SPT 5 (5.0.1 or newer) that adds a second FACE COVER slot, so you can wear a mask and a balaclava at the same time.

## Features

- Two face cover slots, both shown on your gear.
- Wear one mask together with one balaclava or shemagh, in either slot.
- No Clipping fix: the mask sits on top of the balaclava instead of the fabric poking through, and goggle straps go over both. Each combination is worked out once in the background.
- Beards, mustaches and the pipe can't be combined with anything that covers them.
- Optional setting to turn off every face cover restriction.
- Works with Live Gear Preview (optional): both slots are stacked in its layouts.

## Installation

1. Close the game and the SPT server.
2. Extract the zip into your SPT folder, the one with `EscapeFromTarkov.exe`.
3. Start SPT as usual.

Updating replaces `config.json`, so back it up first if you changed it.

## Configuration

**Restrictions:** `SPT_Runtime/user/mods/DualFaceCover-Server/config.json`

| Setting | Default | What it does |
|---|---|---|
| `DisableAllRestrictions` | `false` | `true` lets you wear any two face covers together, with any helmet, headset or eyewear. Expect a lot of clipping. |

Restart the server and the game after changing it.

**Visuals:** `BepInEx/config/com.vipeexx2.dualfacecover.cfg` is created the first time the game starts. It holds the slot label and gap, and `Fix Clipping`.

## Known limits

- The clipping fix only covers a balaclava or shemagh worn with a mask, plus goggle straps over that pair.
- Below the chin nothing is changed, so a collar can still sit over a mask there.
- Welding goggles still disappear partly into bulky masks.

## Building

You need the .NET 10 SDK and an SPT 5.0.1 install that has been started at least once, because the client project references files BepInEx generates.

```powershell
dotnet build DualFaceCover.Client -c Release -p:SptDir="C:\SPT"
dotnet build DualFaceCover.Server -c Release -p:SptDir="C:\SPT"
```

The DLLs end up in each project's `bin/Release` folder.

## Credits

Made by Vipe_Exx2, with code written using AI tools (Google Antigravity and Claude).

## License

[MIT](LICENSE)

