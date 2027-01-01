# AGENTS.md — AIMP_plugins

Руководство для ИИ-агентов и разработчиков, работающих с репозиторием **AIMP_plugins** (коллекция плагинов для проигрывателя **AIMP 5 x64** на C# / .NET Framework 4.8 + WPF через `AimpSDK-X64` / `aimp_dotnet`).

## Архитектура репозитория

```text
AIMP_plugins/
├── AimpDateLibrary.sln          # Решение Visual Studio / dotnet CLI (x64)
├── Directory.Build.props        # Платформа x64 по умолчанию для всех проектов
├── scripts/
│   └── Deploy-Plugin.ps1        # Упаковка и установка плагина в AIMP 5 (x64)
├── src/
│   └── AimpDateLibrary/         # Плагин «Библиотека по дате» (net48, x64, WPF)
│       ├── DateLibraryPlugin.cs # Точка входа AimpPlugin, меню и ActionManager
│       ├── Models/              # Модели и дерево «Папки -> Файлы» с 3-state CheckBox
│       ├── Services/            # Чтение фонотеки (ML UI + Local.adb), фильтрация, плейлист
│       └── UI/                  # WPF-окно и MVVM ViewModel
├── tests/
│   └── AimpDateLibrary.Tests/   # Модульные тесты (xUnit, net48, x64)
└── .agents/
    └── skills/                  # Проектные скилы для разработки, деплоя и новых плагинов
```

## Обязательные правила для AIMP 5 (x64) и `aimp_dotnet`

1. **Таргет и архитектура**
   - Все плагины на базе `AimpSDK-X64` **должны** таргетировать `net48` и `PlatformTarget=x64` (`AimpSDK-X64` 5.3.2394.5 работает на CLR .NET Framework 4.8).
   - Версия языка зафиксирована как C# 15 в `Directory.Build.props`, SDK — в `global.json`. Microsoft официально поддерживает C# 15 только на .NET 11+, поэтому на `net48` используйте только возможности компилятора (primary constructors, `field`, collection expressions с `with(...)`), не требующие новых типов рантайма.
   - Не используйте синтаксис C# (`record`, `init`), требующий полифилла `IsExternalInit`, если не добавляете его явно.

2. **Правило упаковки `aimp_dotnet` (критично!)**
   - AIMP загружает нативную DLL с именем папки плагина (`Plugins\<Name>\<Name>.dll`).
   - Поэтому при деплое **нельзя** просто копировать `bin\...`:
     - `aimp_dotnet.dll` → переименовать в `<PluginName>.dll`
     - управляемая сборка `<PluginName>.dll` → переименовать в `<PluginName>_plugin.dll`
     - `AIMP.SDK.dll` и прочие зависимости → положить рядом.
   - Всегда используйте `scripts/Deploy-Plugin.ps1`.

3. **Потоки и COM-вызовы AIMP SDK**
   - Вызовы сервисов AIMP (`ServiceMenuManager`, `ServiceActionManager`, `ServiceMusicLibraryUI`, `ServicePlaylistManager`, `ServicePlayer`) выполнять **только на главном UI-потоке AIMP**.
   - Тяжёлую работу с диском (`FileInfo` / `DirectoryInfo` / парсинг файлов) выносить в `Task.Run` с `CancellationToken`, чтобы не блокировать интерфейс проигрывателя.
   - Для создания `IAimpAction` и `IAimpMenuItem` использовать `Player.Core.CreateObject(AimpObjectType.AimpAction)` / `AimpObjectType.AimpMenuItem` (не устаревший `ServiceActionManager.CreateAction()`).
   - В `Dispose()` плагина обязательно закрывать открытые окна, удалять пункты меню (`ServiceMenuManager.Delete`) и освобождать `IDisposable`-объекты SDK.

4. **WPF-окна внутри нативного хоста AIMP (Delphi/Win32)**
   - Устанавливать владельца окна через `new WindowInteropHelper(this) { Owner = Player.Win32Manager.GetAimpHandle() }`.
   - Обязательно вызывать `ElementHost.EnableModelessKeyboardInterop(this)` (сборка `WindowsFormsIntegration`), иначе в немодальном WPF-окне внутри цикла сообщений AIMP перестанут работать Tab, Backspace, Enter и ввод текста/дат.

5. **Работа с фонотекой и плейлистами**
   - В `aimp_dotnet` объект `IAimpLocalDataStorage` не реализует `IAimpDataProvider`; для получения полной фонотеки используйте комбинацию `IAimpServiceMusicLibraryUI.GetFiles(FilesType.All)` + безопасное чтение `Local.adb` (по пути `Player.Core.GetPath(AimpCorePathType.Audiolibrary)`) в режиме `FileAccess.Read` + `FileShare.ReadWrite | FileShare.Delete`. Никогда не пишите в `Local.adb`.
   - В записях `Local.adb` диск хранится отдельно от пути: `02 [буква диска] 13 [серийный номер тома, 8 байт] 02 [формат] 06 [длина, 2 байта]`, затем строка UTF-16LE вида `:\Music\...`. Два байта перед `:` — это длина строки, а не буква диска.
   - Отслеживаемые папки хранятся в настройках AIMP (`AIMP.ini`, UTF-16) в секции `MusicLibrary.TAIMPMLLocalDataStorage.SearchOptions`: `SearchPathCount`, `SearchPath0`, `SearchPath1.Recursive=0` (ключ `Recursive` есть, только если флажок «Sub-folders» снят). Имя ключа исключённых папок `ExcludedPath0` предположено по аналогии с `ExcludedPathCount` и на реальных данных не проверено.
   - Перед немедленным запуском воспроизведения (`ServicePlayer.Play`) добавляйте треки в новый плейлист с флагом `PlaylistFlags.NoAsync` внутри `BeginUpdate()`/`EndUpdate()`.

6. **Тестируемость**
   - Изолируйте работу с ФС и AIMP SDK за интерфейсами (`IFileSystemMetadataProvider`, `IPlaylistLauncher` и т.д.), чтобы бизнес-логика и ViewModel покрывались быстрыми xUnit-тестами без запущенного AIMP.

## Команды сборки, тестов и деплоя

```powershell
# Сборка Release x64
dotnet build AimpDateLibrary.sln -c Release

# Запуск всех модульных тестов
dotnet test AimpDateLibrary.sln -c Release

# Упаковка в dist\AimpDateLibrary
powershell -ExecutionPolicy Bypass -File .\scripts\Deploy-Plugin.ps1 -Configuration Release

# Установка напрямую в каталог AIMP 5 (x64)
powershell -ExecutionPolicy Bypass -File .\scripts\Deploy-Plugin.ps1 -Configuration Release -AimpDir "C:\Path\To\AIMP"
```

## Проектные скилы

Перед профильными задачами подключайте соответствующие скилы из `.agents/skills/`:
- `aimp-plugin-dev` — правила и паттерны разработки C#/WPF плагинов для AIMP 5 (x64).
- `aimp-plugin-deploy` — сборка, упаковка и диагностика загрузки `aimp_dotnet` плагинов.
- `aimp-new-plugin` — добавление нового плагина в этот репозиторий.
