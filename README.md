# Telekinesis

A small force-grip mod for BRUTALISTICK VR (MelonLoader 0.7.3). A tiny nod to a certain bald sorcerer.

Hold an enemy in the air with your hand, move it around by pointing your index finger, throw it into walls, or press B to crush its bones with a blood burst.

## Install

Grab the latest zip from Releases and copy `Telekinesis.dll` plus the `Telekinesis` folder into:

`C:\Program Files (x86)\Steam\steamapps\common\BRUTALISTICK VR\Mods\`

Restart the game.

## Controls

- **Grip** (empty hand, trigger up) — grab the enemy under your gaze.
- **Trigger + grip** is a fist: trigger first means no telekinesis.
- **Trigger** while holding — throw the enemy forward; wall hits deal damage.
- **B** while holding — crush bones with a blood burst and release.
- **Stick forward/back** while holding — adjust distance.

## Build from source

Open `Telekinesis.csproj`, set `GameDir` in the property group to your BRUTALISTICK VR folder, then:

```
dotnet build -c Release
```

Copy `bin\Release\net6.0\Telekinesis.dll` into the game's `Mods` folder.

## Config

`MelonLoader\Preferences\Telekinesis.cfg`: enabled, range, hold distance, stiffness, throw force, stick distance.

Client-side only. No asset bundle, no other mods required.
