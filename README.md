# DualFaceCover

A mod for SPT 5 (5.0.1 or newer) that adds a second FACE COVER slot, so you can wear a mask and a balaclava at the same time.

## Features

- Two face cover slots, both shown on your gear.
- Wear one mask together with one balaclava or shemagh, in either slot.
- Clipping fix for everything worn on the head: balaclavas, masks, glasses, headsets and helmets. Fabric stays under the gear, straps lie on top, and skin does not show through. Each combination is worked out once in the background. `Clipping Fix Speed` in the F12 menu sets how many processor cores may work on it, from 1 to 8. Expect bugs with more than 4.
- Beards, mustaches and the pipe can't be combined with anything that covers them.
- The pipe can be worn together with a beard. You can turn that off in the F12 menu.
- Optional setting to turn off every face cover restriction.
- Works with Live Gear Preview (optional): both slots are stacked in its layouts.
- Works with Configurable Restrictions (optional): it has the same clipping fix, and the `Fix Clipping` and speed settings of both mods change together.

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

**Everything else:** press F12 in the game. You can turn off the pipe with beards there, and change the slot label, the slot gap and the visuals, including `Fix Clipping`. The settings are saved in `BepInEx/config/com.vipeexx2.dualfacecover.cfg`.

## Known limits

- Masks with many loose parts, such as the one with dreadlocks, can still show small spots of the balaclava underneath.
- Below the chin nothing is changed, so a collar can still sit over a mask there.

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

