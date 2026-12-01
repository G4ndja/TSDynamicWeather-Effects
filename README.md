# TSDynamicWeather-Effects

Lightweight client-side **Rain** and **Snow** weather mod for **TaleSpire** (BepInEx 5).  
Лёгкий клиентский мод динамической погоды (**дождь** и **снег**) для **TaleSpire** на базе BepInEx 5.

---

## English

### Features
- **Rain & Snow with Wind Presets**: Choose `Light`, `Moderate`, or `Heavy` precipitation paired with `Calm`, `Breeze`, or `Gale` wind. Weather crossfades smoothly or can be applied immediately from the menu.
- **Roof & Board-Cut Shelter**: Precipitation, indoor sound, and surface wetness respect roofs, ceilings, and TaleSpire's active cut/hide volumes — rooms stay dry even when roofs are sliced away.
- **Wet Surfaces, Puddles & Ripples**: Exposed outdoor tiles darken naturally and form Perlin-noise puddles with animated raindrop ripples and ground splashes without darkening transparent VFX or miniatures.
- **Camera Lens Droplets**: Subtle refractive droplets form and slide on the lens outdoors and fade away under cover.
- **Overcast Sky & Native Rain Audio**: Softens harsh sunlight and shadows during rain/snow and plays TaleSpire's built-in rain ambience with an independent volume slider.

### Controls
- **`Left Ctrl + F10`** — Open / close the **Dynamic Weather** window on a board (`Esc` closes it).
- Settings are saved locally in `BepInEx/config/com.g4ndja.talespire.dynamicweather.cfg`.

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
- **Дождь, снег и ветер**: три уровня интенсивности (`Light`, `Moderate`, `Heavy`) и три режима ветра (`Calm`, `Breeze`, `Gale`) с плавной сменой погоды и кнопкой мгновенного применения.
- **Учёт крыш и среза доски**: осадки, намокание и звук учитывают перекрытия и активный срез TaleSpire — помещения остаются сухими даже со скрытой крышей.
- **Намокание, лужи и круги на воде**: открытые тайлы темнеют и покрываются процедурными лужами с капельной рябью и брызгами без затемнения прозрачных эффектов и миниатюр.
- **Капли на объективе**: лёгкие преломляющие капли появляются на камере под открытым небом и исчезают под укрытием.
- **Пасмурный свет и штатный звук дождя**: мягкое приглушение солнца и теней в непогоду и воспроизведение встроенного аудио дождя из игры с отдельным ползунком громкости.

### Управление
- **`Left Ctrl + F10`** — открыть / закрыть окно **Dynamic Weather** на доске (`Esc` закрывает окно).
- Настройки сохраняются локально в `BepInEx/config/com.g4ndja.talespire.dynamicweather.cfg`.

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
