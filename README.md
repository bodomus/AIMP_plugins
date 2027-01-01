# AIMP_plugins

Коллекция плагинов для 64-битного проигрывателя **AIMP 5 (x64)** на **C# (.NET Framework 4.8 + WPF)** с использованием **AimpSDK-X64 (`aimp_dotnet`)**.

## Плагины в репозитории

### `AimpDateLibrary` — Библиотека файлов по дате

- Добавляет пункт **«Библиотека по дате...»** в главное меню проигрывателя AIMP (раздел функций) и в меню фонотеки, а также регистрирует действие в менеджере горячих клавиш AIMP.
- Считывает зарегистрированные в фонотеке AIMP файлы (`IAimpServiceMusicLibraryUI` + безопасное чтение `Local.adb` из папки `Audiolibrary` без блокировки файла), с опциональной галочкой учёта открытых плейлистов.
- Ищет файлы и прямо на диске в папках, которые отслеживает фонотека AIMP (с учётом флажка «Sub-folders»), поэтому находит и то, что AIMP ещё не просканировал. Такие файлы помечены «ещё нет в фонотеке»; в базу AIMP плагин ничего не записывает.
- Фильтрует **файлы и папки** на диске за выбранную пользователем дату с переключением режима:
  - **Дата изменения на диске** (`LastWriteTime`, по умолчанию)
  - **Дата создания на диске** (`CreationTime`)
- Отображает результаты в виде дерева **«Папки → Файлы»** с трёхсостоянийными чекбоксами, быстрыми кнопками выбора/разворачивания и статусом.
- По нажатию **«Проиграть»** создаёт новый плейлист (`Библиотека за ДД.ММ.ГГГГ`), добавляет отмеченные элементы и сразу запускает воспроизведение.

## Требования

- **AIMP 5 (64-bit / x64)**
- **.NET Framework 4.8** (встроен в Windows 10/11)
- Для сборки: **.NET SDK 11.0.100+** (задан в `global.json`) или **Visual Studio 2026** с .NET Framework 4.8 Targeting Pack; код написан на **C# 15**

## Сборка и запуск тестов

```powershell
dotnet build AimpDateLibrary.sln -c Release
dotnet test AimpDateLibrary.sln -c Release
```

## Упаковка и установка в AIMP 5 (x64)

1. Соберите проект в конфигурации `Release` и упакуйте плагин скриптом `scripts\Deploy-Plugin.ps1`:

```powershell
# Собрать готовый каталог dist\AimpDateLibrary:
powershell -ExecutionPolicy Bypass -File .\scripts\Deploy-Plugin.ps1 -Configuration Release

# Или сразу скопировать в папку установленного AIMP 5 (x64):
powershell -ExecutionPolicy Bypass -File .\scripts\Deploy-Plugin.ps1 -Configuration Release -AimpDir "C:\Program Files\AIMP"
```

2. Если копируете вручную, перенесите папку `dist\AimpDateLibrary` в каталог `Plugins` вашего AIMP:
   ```text
   <Папка AIMP>\Plugins\AimpDateLibrary\
       AimpDateLibrary.dll         (нативный загрузчик aimp_dotnet x64)
       AimpDateLibrary_plugin.dll  (управляемая сборка плагина)
       AIMP.SDK.dll                (SDK)
   ```
3. Перезапустите AIMP и убедитесь в настройках (*Настройки → Плагины → Дополнения*), что плагин **«Библиотека по дате»** включён.
4. Откройте окно плагина через меню AIMP → **«Библиотека по дате...»**.

## Структура проекта

- `AGENTS.md` — инструкции и архитектурные правила репозитория для ИИ-агентов.
- `.agents/skills/` — проектные скилы (`aimp-plugin-dev`, `aimp-plugin-deploy`, `aimp-new-plugin`).
- `src/AimpDateLibrary/DateLibraryPlugin.cs` — точка входа `AimpPlugin`, регистрация действия и пунктов меню.
- `src/AimpDateLibrary/Services/AimpLibrarySource.cs` — сбор зарегистрированных файлов из фонотеки AIMP (`IAimpServiceMusicLibraryUI`, `Local.adb`, опционально плейлисты).
- `src/AimpDateLibrary/Services/LocalAdbPathExtractor.cs` — безопасное извлечение локальных и UNC-путей из `Local.adb`.
- `src/AimpDateLibrary/Services/WatchedFolders.cs`, `WatchedFolderScanner.cs` — список отслеживаемых папок из настроек AIMP и поиск аудиофайлов в них.
- `src/AimpDateLibrary/Services/CueSheet.cs` — поиск файла-образа для CUE, чтобы альбом не попадал в список дважды.
- `src/AimpDateLibrary/Services/DateLibraryFilterService.cs` — фильтрация файлов и папок по `LastWriteTime`/`CreationTime` и построение дерева.
- `src/AimpDateLibrary/Services/AimpPlaylistLauncher.cs` — создание плейлиста, добавление выбранных треков и запуск воспроизведения.
- `src/AimpDateLibrary/UI/` — WPF-окно (`DateLibraryWindow.xaml`) и `DateLibraryViewModel`.
- `tests/AimpDateLibrary.Tests/` — модульные тесты (xUnit).
