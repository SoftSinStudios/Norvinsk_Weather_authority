# Norvinsk Weather Authority 1.0.0

Select a season for local raids on official SPT 5.0.0, build 48982. The snow renderer targets Windows x64 and Direct3D 11. Other mods that override the same weather, foliage or terrain can conflict.

## Seasonal showcase

### Summer

![Lakeshore and green forest in Summer](screenshots/summer.png)

### Autumn

![Orange shrubs along the Autumn forest road](screenshots/autumn.png)

### Late Autumn

![Late Autumn foliage around the lumber yard](screenshots/Late%20Autumn.png)

### Winter

![The snow-covered lumber yard in Winter](screenshots/Winter2.png)

![Frost at the edges of the view over a snowy road](screenshots/winter1.png)

### Early Spring

![Patchy snow along the Early Spring shoreline](screenshots/Early%20Spring.png)

### Spring

![Flowering ground cover beside the forest road](screenshots/Spring.png)

## Factory showcase

![Snow beneath the damaged Factory roof](screenshots/Factory1.png)

![Snow in the Factory courtyard](screenshots/Factory2.png)

![Winter view across the Factory floor](screenshots/Factory3.png)

### Factory at night

![Winter on Factory at night, first view](screenshots/Factory_Night1.png)

![Winter on Factory at night, second view](screenshots/Factory_Night2.png)

## Install

1. Close SPT and the game.
2. Open the release ZIP and extract both top-level folders into the SPT installation directory.
3. Start the server and game.

For upgrades, back up config.json and rotation-start.txt before extracting. Remove old development plugins and restore your settings after updating.

## Configuration

Press **F12** and expand **Norvinsk_Weather_Authority** to choose a season mode, set rotation days and manage winter weather and frostbite. These settings save to `SPT_Runtime/user/mods/Norvinsk_Weather_Authority/config.json`. Restart the server and game to apply them. You can also edit the JSON while both are closed.

In F12, **As Online** saves the existing `Automatic` setting and delegates the season and forecast to SPT. Choose **LiveCalendar** to return to NWA’s default calendar.

The server picks a season once at startup using its local date. Start the server before launching the game. If a transition passes while playing, close the game, restart the server and reopen the game. The scheduled season stays fixed for the session.

- `season` defaults to `LiveCalendar`. This repeating calendar approximates the 2024 live transitions. It works offline and receives no updates from BSG.
- For a shorter year, change `season` to `Rotation` and set the six whole-day durations under `rotation`. Zero skips a season. Leave at least one positive. Invalid durations fall back to LiveCalendar with a warning.
- Fixed choices remain Summer, Autumn, Late Autumn, Winter, Early Spring and Spring. The legacy `Automatic` option delegates to SPT.
- `winterWeather` accepts Natural, Snowfall, or Storm.
- `frostbite` controls the native winter frostbite event.
- `frostbiteDamage` controls its native health damage.

| Season | LiveCalendar begins | Default rotation days |
|---|---|---|
| Summer | August 20 | 14 |
| Autumn | October 31 | 7 |
| Late Autumn | November 11 (approximate) | 7 |
| Winter | December 26 | 14 |
| Early Spring | April 3 | 7 |
| Spring | April 25 | 7 |

Rotation starts with the first enabled season in table order and repeats every 56 real days with the supplied durations. The server saves its first rotation date in `rotation-start.txt`. Offline days count. Editing durations recalculates the cycle from that same date. Delete this file while stopped to start over or enter a past date in YYYY-MM-DD format. Keep it when upgrading. The server also generates `active-season.txt` for the local client. Leave this file alone.

Keep `winterWeather` on Natural for native forecast generation and seasonal weights. NWA retains its winter cold temperature adjustment, with frostbite and damage enabled by default.

## Early Spring snow

Early Spring uses patchy snow at a fixed 85% strength. Bare ground remains visible. The old F12 snow slider has been removed and previous slider settings are ignored.

## Local raid weather

![Practice mode settings with Summer, no precipitation, light wind and no fog](screenshots/Practice-mode-settings.png)

In Practice mode settings, **As Online** is the default for each raid. It keeps the current server season and forecast, even with Random weather off. The three weather controls stay disabled until you select a specific season and turn Random weather off. No connection to live servers is required. Random weather leaves the three weather channels to the game and keeps the season selector available.

With a specific season selected and Random weather off, the panel starts with no precipitation, light wind and no fog. Manual precipitation uses 0%, 25%, 50%, 75% and 100% for No precipitation, Light, Medium, Hard and Heavy. Manual wind uses No wind, Light, Medium and High. Fog uses No fog, Light fog and Heavy fog. Manual settings apply at local spawn. Temperature follows the forecast. During Winter, snowfall sets a minimum cloud cover that increases with precipitation intensity. Dry weather keeps the forecast sky and settled snow.

As Online inherits the server cold settings. An explicit nonwinter season disables local frostbite and its damage. An explicit Winter selection uses the configured frostbite and damage settings when available. The server continues to generate its own forecast.

## Removal

Close the game and server. Back up config.json. Remove the Norvinsk_Weather_Authority folders under BepInEx/plugins and SPT_Runtime/user/mods.

## Maps and limitations

Woods was exercised across all six seasons. Factory day and night show winter accumulation in its yard and parts of the damaged building. The server generated Labyrinth and Icebreaker during transit tests. Icebreaker uses its native Winter environment. A full six-season matrix on every map and return transit are outside the verified coverage.

## Build the managed plugins

Use the .NET 10 SDK and PowerShell 7. Launch the matching SPT client once to generate its BepInEx interop assemblies. Set the SPT_ROOT environment variable to your installation directory, then run from the source root:

    ./Build.ps1 -SptRoot $env:SPT_ROOT

Release DLLs are written under Client/bin/Release/net10.0 and Server/bin/Release/net10.0. RuntimeDependencies.json lists the required references and hashes.

## Build the shaders for validation

Use a temporary Unity 6000.5.7f1 project for each shader variant. For the winter variant copy Shader/SurfaceSnow.*, Shader/SurfaceSnowMaterial.mat and Editor/SoftSinSnowBuild.cs to Assets, preserving the Editor subdirectory. For Early Spring use the corresponding SpringShader files. Both variants also require Shader/CharacterSnowMask.shader and its .meta file in Assets. Keep the included shader .meta files alongside their sources so the material resolves the intended shader. Enable com.unity.modules.assetbundle 1.0.0. Run Unity from that project's directory with -batchmode -force-d3d11 -projectPath pointing at the project and -executeMethod SoftSinSnowBuild.Build -quit. Use a fresh project for each evaluation. The editor verifies the generated assets after building.

## Package a private candidate

Supply the matching SeasonTextures directory separately. Use Python 3.8 or later after building both plugins. Choose a new output path.

    python Build-Package.py --assets <SeasonTextures-directory> --output <candidate.zip>

The packager verifies every seasonal input by SHA-256. Public distribution requires confirmation of redistribution rights. LICENSE applies exclusively to original NWA code, including authored shaders. Adapted source retains its upstream notices in THIRD-PARTY-NOTICES.txt. The NWA MIT grant does not cover game assets, seasonal texture data, foliage caches, engine components or third-party software.
