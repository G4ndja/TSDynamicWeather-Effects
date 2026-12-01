# TSDynamicWeather-Effects

GM-controlled multiplayer **Rain** and **Snow** weather mod for **TaleSpire** (BepInEx 5 + Photon).  
Мод динамической погоды (**дождь** и **снег**) для **TaleSpire** с управлением от мастера и синхронизацией по сети (BepInEx 5 + Photon).

---

## English

### Features
- **GM-Controlled Multiplayer Sync**: Only the Game Master can change board weather; all players on the board automatically receive the active weather over Photon, and each board remembers its own weather.
- **Rain & Snow with Wind Presets**: Choose `Light`, `Moderate`, or `Heavy` precipitation paired with `Calm`, `Breeze`, or `Gale` wind, with smooth crossfades or one-click instant apply.
- **Roof & Board-Cut Shelter**: Precipitation, indoor sound, and surface wetness respect roofs, ceilings, and TaleSpire's active cut/hide volumes — rooms stay dry even when roofs are sliced away.
- **Anti-Aliased Puddles, Splashes & Lens Droplets**: Smooth Perlin puddles with animated raindrop ripples, ground splashes on exposed surfaces, and refractive droplets sliding down the camera lens outdoors.
- **Overcast Sky & Native Rain Audio**: Softens harsh sunlight and shadows during rain/snow and plays TaleSpire's built-in rain ambience with a personal volume slider for every player.

### Controls
- **`Left Ctrl + F10`** — Open / close the **Dynamic Weather** window on a board (`Esc` closes it).
- Local hotkey and personal audio volume are saved in `BepInEx/config/com.g4ndja.talespire.dynamicweather.cfg`.

### Installation & Build
1. Install [BepInExPack for TaleSpire](https://thunderstore.io/c/talespire/p/bbepisTaleSpire/BepInExPack/) in **Gale** (or **r2modman**).
2. Download the latest `.zip` from [Releases](https://github.com/G4ndja/TSDynamicWeather-Effects/releases) and import it as a local mod.
3. Build from source and auto-import into Gale:
   ```powershell
   .\build.ps1 -ProfileName "ModDevMain"
   ```

### Credits & License
Built-in modding flag (`AppStateManager.UsingCodeInjection`) and `"Installed Mods:"` login screen registration are adapted from [SetInjectionFlag](https://github.com/TaleSpire-Modding/SetInjectionFlag) (`Barry Coding`, `HolloFox`, MIT). Full notices: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).  
Licensed under the **[MIT License](LICENSE)**.

---

## Русский

### Возможности
- **Управление от мастера и сетевая синхронизация**: менять погоду на доске может только ГМ — все игроки автоматически получают установленную погоду через Photon, а выбранный режим сохраняется отдельно для каждой доски.
- **Дождь, снег и ветер**: три уровня интенсивности (`Light`, `Moderate`, `Heavy`) и три режима ветра (`Calm`, `Breeze`, `Gale`) с плавными переходами и кнопкой мгновенного применения.
- **Учёт крыш и среза доски**: осадки, намокание и звук учитывают перекрытия и активный срез TaleSpire — помещения остаются сухими даже со скрытой крышей.
- **Сглаженные лужи, брызги и капли на камере**: ровные процедурные лужи без ступенек на стыках тайлов, круги на воде, брызги на открытых поверхностях и заметные преломляющие капли на объективе.
- **Пасмурный свет и штатный звук дождя**: мягкое приглушение солнца и теней в непогоду и воспроизведение встроенного аудио дождя с личным ползунком громкости у каждого игрока.

### Управление
- **`Left Ctrl + F10`** — открыть / закрыть окно **Dynamic Weather** на доске (`Esc` закрывает окно).
- Горячая клавиша и личная громкость дождя сохраняются в `BepInEx/config/com.g4ndja.talespire.dynamicweather.cfg`.

### Установка и сборка
1. Установите [BepInExPack для TaleSpire](https://thunderstore.io/c/talespire/p/bbepisTaleSpire/BepInExPack/) в **Gale** (или **r2modman**).
2. Скачайте свежий `.zip` из [Releases](https://github.com/G4ndja/TSDynamicWeather-Effects/releases) и импортируйте его как локальный мод.
3. Сборка из исходников с автоустановкой в профиль Gale:
   ```powershell
   .\build.ps1 -ProfileName "ModDevMain"
   ```

### Благодарности и лицензия
Встроенная установка флага моддинга (`AppStateManager.UsingCodeInjection`) и отображение в списке `"Installed Mods:"` на экране входа реализованы по мотивам плагина [SetInjectionFlag](https://github.com/TaleSpire-Modding/SetInjectionFlag) (`Barry Coding`, `HolloFox`, MIT). Подробности в [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).  
Проект распространяется под лицензией **[MIT](LICENSE)**.
