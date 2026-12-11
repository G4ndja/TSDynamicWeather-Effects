# TSDynamicWeather-Effects

> **Vibecoded** mod for TaleSpire (built in **Google Antigravity**). Open-source under the MIT License.  
> **Навайбкоженный** мод для TaleSpire (создан в **Google Antigravity**). Открытый код под лицензией MIT.

GM-controlled multiplayer **Rain** and **Snow** weather mod for **TaleSpire** (BepInEx 5 + Photon).  
Мод динамической погоды (**дождь** и **снег**) для **TaleSpire** с управлением от мастера и синхронизацией по сети (BepInEx 5 + Photon).

![TSDynamicWeather-Effects Preview](https://raw.githubusercontent.com/G4ndja/TSDynamicWeather-Effects/main/docs/preview.jpg)

---

## English

### Features
- **GM-Controlled Multiplayer Sync**: Only the Game Master can change board weather; all players on the board automatically receive the active weather over Photon, and each board remembers its own weather.
- **Rain & Snow with Wind Presets**: Choose `Light`, `Moderate`, or `Heavy` precipitation paired with `Calm`, `Breeze`, or `Gale` wind, with smooth crossfades or one-click instant apply.
- **Snow cover** builds up on open ground, pitched roofs, and props. Roof tiles shelter the ground below, while trees and other props let snow reach it. Miniatures and their bases stay clear. Heavy snowfall speeds up accumulation, and rain speeds up melting.
- **Roof & Board-Cut Shelter**: Precipitation, indoor sound, and surface wetness respect roofs, ceilings, and TaleSpire's active cut/hide volumes — rooms stay dry even when roofs are sliced away.
- **Smooth Puddles, Splashes & Lens Droplets**: Natural Perlin puddles with animated raindrop ripples, ground splashes on exposed surfaces, and crystal-clear water droplets sliding down the camera lens outdoors.
- **Overcast Sky & Native Rain Audio**: Softens harsh sunlight and shadows during rain/snow and plays TaleSpire's built-in rain ambience with a personal volume slider for every player.

### Controls
- **`Left Ctrl + F10`** — Open / close the **Dynamic Weather** window on a board (`Esc` closes it).
- You can rebind the shortcut anytime in your mod manager's **Config editor**.

### Installation
- Install via **Gale** or **r2modman** directly from Thunderstore (or import the `.zip` from [GitHub Releases](https://github.com/G4ndja/TSDynamicWeather-Effects/releases) as a local mod).

### Credits & License
Built-in modding flag (`AppStateManager.UsingCodeInjection`) and `"Installed Mods:"` login screen registration are adapted from [SetInjectionFlag](https://github.com/TaleSpire-Modding/SetInjectionFlag) (`Barry Coding`, `HolloFox`, MIT). Full notices: [THIRD-PARTY-NOTICES.md](https://github.com/G4ndja/TSDynamicWeather-Effects/blob/main/THIRD-PARTY-NOTICES.md).  
Licensed under the **[MIT License](https://github.com/G4ndja/TSDynamicWeather-Effects/blob/main/LICENSE)**.

---

## Русский

### Возможности
- **Управление от мастера и сетевая синхронизация**: менять погоду на доске может только ГМ — все игроки автоматически получают установленную погоду через Photon, а выбранный режим сохраняется отдельно для каждой доски.
- **Дождь, снег и ветер**: три уровня интенсивности (`Light`, `Moderate`, `Heavy`) и три режима ветра (`Calm`, `Breeze`, `Gale`) с плавными переходами и кнопкой мгновенного применения.
- **Снежный покров** постепенно появляется на открытой земле, скатах крыш и предметах. Плитки крыши защищают землю от снега, а деревья и другие декоративные объекты пропускают его. Миниатюры и подставки остаются чистыми. Сильный снегопад ускоряет накопление снега, а дождь ускоряет таяние.
- **Учёт крыш и среза доски**: осадки, намокание и звук учитывают перекрытия и активный срез TaleSpire — помещения остаются сухими даже со скрытой крышей.
- **Сглаженные лужи, брызги и капли на камере**: ровные процедурные лужи с кругами на воде, брызги на открытых поверхностях и прозрачные капли на объективе под открытым небом.
- **Пасмурный свет и штатный звук дождя**: мягкое приглушение солнца и теней в непогоду и воспроизведение встроенного аудио дождя с личным ползунком громкости у каждого игрока.

### Управление
- **`Left Ctrl + F10`** — открыть / закрыть окно **Dynamic Weather** на доске (`Esc` закрывает окно).
- Горячую клавишу при желании можно переназначить во вкладке **Config editor** в менеджере модов.

### Установка
- Установите мод в один клик через **Gale** или **r2modman** из Thunderstore (либо импортируйте `.zip` из [GitHub Releases](https://github.com/G4ndja/TSDynamicWeather-Effects/releases) как локальный мод).

### Благодарности и лицензия
Встроенная установка флага моддинга (`AppStateManager.UsingCodeInjection`) и отображение в списке `"Installed Mods:"` на экране входа реализованы по мотивам плагина [SetInjectionFlag](https://github.com/TaleSpire-Modding/SetInjectionFlag) (`Barry Coding`, `HolloFox`, MIT). Подробности: [THIRD-PARTY-NOTICES.md](https://github.com/G4ndja/TSDynamicWeather-Effects/blob/main/THIRD-PARTY-NOTICES.md).  
Проект распространяется под лицензией **[MIT](https://github.com/G4ndja/TSDynamicWeather-Effects/blob/main/LICENSE)**.
