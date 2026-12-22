# Инструменты и порядок работы

**Владелец:** основная сессия.

## Unity и проект

- **Unity:** 6000.3.10f1 (Unity 6.3 LTS), URP (`PC_RPAsset` / `Mobile_RPAsset`), Input System 1.18 (старый Input Manager выключен), uGUI 2.0.
- **Платформа редактора:** Android. Она же нужна для Unity Remote. Модуль Android Build Support со встроенными SDK/NDK/JDK установлен.
- **Цели:** большинство Android-телефонов и iPhone. Тестовые устройства: Redmi Note 9 (слабый Android), iPhone 14 Pro, Mac для сборок под iOS.
- **Пакеты для редактора:** Device Simulator Devices 1.0.1 — профили телефонов для Device Simulator.
- **Сборка:** первая сцена — NoirStreet. Сборки APK и iOS ещё не делались, у темы пока нет владельца.

## Unity MCP (управление редактором из Claude)

- **Пакет:** `com.coplaydev.unity-mcp` `#v10.3.0` в `Packages/manifest.json`. Поднят с v10.0.0 2026-11-28 по команде пользователя «Обнови пакет до 10.3.0»: сервер 2026-11-18 сам обновился до 10.3.0, и версии разошлись.
- **Сервер:** `mcp-for-unity` v10.3.0, установлен через `uv tool`. Подключён в `.mcp.json` как `UnityMCP` с `--default-instance Wait_a_second_please`. Версии пакета и сервера должны совпадать: сверяй `uv tool list` с тегом в `manifest.json`. Признак расхождения — инструмент виден, а Unity отвечает «Unknown or unsupported command type».
- **Мост в Blender** (с v10.3.0): инструмент `blender_bridge`. Действия: `status`, `scene_info`, `object_info`, `run_python`, `screenshot`, `import_model` (экспорт из Blender, импорт в Unity, установка в сцену по размеру), `compare_screenshot`.
  - Unity говорит с аддоном BlenderMCP напрямую по сокету 127.0.0.1:9876, отдельный сервер в `.mcp.json` не нужен. Настройки — Window > MCP for Unity > Generative > Blender Bridge.
  - Blender 4.3 стоит в `C:\Program Files\Blender Foundation\Blender 4.3`.
  - **Аддон подключён 2026-11-28.** Это `addon.py` из `ahujasid/mcp-for-blender` (бывший blender-mcp), коммит `33e384e`.
    - Лежит в `%APPDATA%\Blender Foundation\Blender\4.3\scripts\addons\addon.py`: по этому пути его ищет мост. Положила сессия «Препятствия на дороге» после «Да, скачай» пользователя.
    - Включает его пользователь: аддон «MCP for Blender». В боковой панели (N) > вкладка «MCP for Blender» > Connect to MCP server — после каждого запуска Blender.
  - **Что делает аддон.**
    - Выполняет в Blender любой Python.
    - Слушает только localhost:9876. Телеметрия выключена.
    - Внешние сервисы (Poly Haven, Sketchfab, Hyper3D и др.) включаются только отдельными галочками.
    - При запуске проверяет на GitHub новую версию, но сам не обновляется.
  - В `status` поле `addon_in_sync` = false: путь к копии репозитория не задан. На работу это не влияет, путь нужен только для `check_updates` и `sync_addon`.
  - Моделирует препятствия сессия «Препятствия на дороге»: модели идут в `Assets/Models/Obstacles/`, скрипты-генераторы — в `Tools/Blender/`. Первая модель — фургон PanelVan (`e065b77`).
  - **Порядок выгрузки и ловушки** — [obstacles.md](obstacles.md), раздел «Модели»:
    - модель обновляют экспортом FBX поверх старого файла, а не через `import_model` (тот создаёт `*_1.fbx`, и префаб теряет ссылку);
    - сетку перед экспортом триангулируют.
  - Отдельная сессия для Blender — идея пользователя на будущее (`ideas/blender-session`).
- **Ловушки:**
  - **Перезагрузка домена.** Пока редактор перезагружает домен (компиляция, вход в Play), сервер молча шлёт команды в другой открытый редактор (Alkahest и др.). После каждой перезагрузки проверь `mcpforunity://instances` и заново вызови `set_active_instance` с `Wait_a_second_please@731eaaaa`. В `execute_code` проверяй `Application.productName`.
  - **Фокус.** Без фокуса окна Unity Play Mode не тикает и зависает на входе. Гонять кадры: `EditorApplication.isPaused = true; EditorApplication.Step();` (каждый `Step` — кадр с unscaledDeltaTime 0,02).
  - **`execute_code`** компилируется как C# 6: без интерполяции строк, `UnityEngine.Object.Find...`.
  - **`execute_code` не удаляет ассеты:** `AssetDatabase.MoveAssetToTrash` блокирует проверка безопасности, а отключать её нельзя. Ненужный файл удаляют через shell, с разрешения пользователя (нашла сессия «Препятствия на дороге», 2026-11-29).
  - **Ввод в тестах:** имитация через `InputState.Change(Mouse.current, MouseState)`. Нажатие кнопки — через `MouseState.WithButton`; `InputState.Change` на сам `leftButton` не работает.
  - **Скриншоты** — в `Temp/Screenshots`. Обычный скриншот MCP снимает только камеру, без HUD.
  - **Снимок вместе с HUD** (Overlay-UI и IMGUI, в разрешении Device Simulator): в `execute_code` вызвать `ScreenCapture.CaptureScreenshot("Temp/....png")`, затем `EditorApplication.Step()` — снимок пишется в конце кадра (нашла сессия «Шрифт и надписи», 2026-11-09).
  - **Повернуть Device Simulator в Play Mode:** `Screen.orientation = ScreenOrientation.LandscapeLeft`. Переключатель `ControlOptions` SCREEN его не поворачивает: в симуляторе `Application.isMobilePlatform` = false.
  - **Ожидание перезагрузки:** фоновый цикл по `netstat` до появления порта 6400 (foreground `sleep` запрещён).

## Unity Remote 5 (тест на телефоне без сборки)

- **Работает только при активной платформе Android.** На Windows-платформе Unity не делает `adb forward tcp:7201 tcp:7201`, и картинки нет; обход — проброс вручную встроенным adb.
- **adb:** встроенный, `C:\Program Files\Unity\Hub\Editor\6000.3.10f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe`. В EditorPrefs `AndroidSdkRoot` указывает на несуществующий `C:/Android/SDK` — Unity всё равно берёт встроенный.
- **Порядок:** открыть Remote на телефоне → в Unity нажать Play → не уходить из окна Unity.
- **Ввод:** через Remote приходят Touchscreen и включённый акселерометр; гравитация и гироскоп — позже и выключенными (`TiltInput` это учитывает).
- **Звук через Remote на телефон не идёт.**
- `%LOCALAPPDATA%\Unity\Editor\Editor.log` может содержать вывод других редакторов — сначала смотри заголовок.

## Serena

C#-навигация (найти символ, ссылки, обзор файла) — сервер `serena` в `.mcp.json`, конфиг `.serena/project.yml`. Дашборд и окно логов выключены: на Windows они плодят процессы WebView2 на десятки ГБ.

## Git

- **Ветка прототипа:** `prototype/tilt-time-noir` (на GitHub). `main` не трогаем без просьбы.
- **Коммиты:** каждая сессия — только свои файлы, по очереди. Если файлы сессий друг без друга не собираются — одним коммитом.
- **Пуш** делает основная сессия, после проверки: консоль Unity чистая, рабочая копия совпадает с HEAD.
- **Документ темы** в `Docs/` обновляется в том же коммите, что и код.
- В конце сообщения коммита — строка `Co-Authored-By`.

## Сессии и правила пользователя

| Сессия | Тема |
|---|---|
| основная | общий порядок, инструменты, git, пуш, Unity Remote |
| «Окружение: нуарная улица» | [environment.md](environment.md) |
| «Обсуждение выстрела» | [shot.md](shot.md) |
| «Обсуждение врагов» | [enemies.md](enemies.md) |
| «Управление игроком» | [time-and-controls.md](time-and-controls.md) |
| «Звук и музыка» | [audio.md](audio.md) |
| «Шрифт и надписи» | [text.md](text.md) |
| «Препятствия на дороге» | [obstacles.md](obstacles.md) |
| «Вибрация» | [haptics.md](haptics.md) |
| «Очки и счёт» | [score.md](score.md) |

- **Без «реализуй» — только обсуждение** (2026-11-07): «давай сначала обсуждать и без явной команды (например "реализуй") не приступать к реализации». Переслать идею другой сессии — не команда; пересылая, помечай «только обсуждение».
- **Исправление — у владельца темы** (2026-11-05): «когда я прошу что то исправить это исправление передавалось нужной сессии, либо предложить создать новую сессию, если тема не подходит». Пересылать дословно.
- **Пользователь сравнивает варианты переключателями,** а не выбирает заранее — меню CONTROLS.
- **Документация** (2026-11-07): игра описана в `Docs/`, информация обновляется при каждой правке — чтобы в любой сессии быстро находить, что сделано и что дальше, даже после сжатия контекста.
