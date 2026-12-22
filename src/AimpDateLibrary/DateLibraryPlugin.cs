using System;
using System.Windows;
using AIMP.SDK;
using AIMP.SDK.Actions.Objects;
using AIMP.SDK.MenuManager;
using AIMP.SDK.MenuManager.Objects;
using AimpDateLibrary.Services;
using AimpDateLibrary.UI;

namespace AimpDateLibrary;

/// <summary>
/// Точка входа плагина AIMP 5 (x64): добавляет пункт меню в проигрыватель и открывает окно
/// выбора файлов и папок фонотеки по дате на диске с созданием и запуском плейлиста.
/// </summary>
[AimpPlugin(
    name: "Библиотека по дате",
    author: "AimpDateLibrary",
    version: "1.0.0",
    AimpPluginType = AimpPluginType.Addons,
    Description = "Отображает файлы и папки фонотеки AIMP, сохранённые на диске за выбранную дату, и создаёт плейлист из отмеченных элементов.")]
public sealed class DateLibraryPlugin : AimpPlugin
{
    private const string ActionId = "aimp.datelibrary.open";
    private const string PlayerMenuItemId = "aimp.datelibrary.menu.player";
    private const string MlMenuItemId = "aimp.datelibrary.menu.ml";
    private const string MenuTitle = "Библиотека по дате...";

    private IAimpAction? _openAction;
    private IAimpMenuItem? _playerMenuItem;
    private IAimpMenuItem? _mlMenuItem;
    private DateLibraryWindow? _window;

    public override void Initialize()
    {
        if (Player == null)
        {
            return;
        }

        // Регистрируем действие в ActionManager (можно назначить горячую клавишу в настройках AIMP).
        var actionResult = Player.Core?.CreateObject(AimpObjectType.AimpAction);
        if (actionResult?.ResultType == ActionResultType.OK && actionResult.Result is IAimpAction action)
        {
            _openAction = action;
            _openAction.Id = ActionId;
            _openAction.Name = MenuTitle;
            _openAction.GroupName = "Библиотека по дате";
            _openAction.Enabled = true;
            _openAction.OnExecute += OnOpenWindowRequested;
            Player.ServiceActionManager?.Register(_openAction);
        }

        // Добавляем пункт в главное меню проигрывателя и в меню фонотеки.
        _playerMenuItem = RegisterMenuItem(ParentMenuType.PlayerMainFunctions, PlayerMenuItemId);
        _mlMenuItem = RegisterMenuItem(ParentMenuType.MlMainFunctions, MlMenuItemId);
    }

    public override void Dispose()
    {
        CloseWindowIfOpen();

        RemoveMenuItem(_playerMenuItem);
        _playerMenuItem = null;

        RemoveMenuItem(_mlMenuItem);
        _mlMenuItem = null;

        if (_openAction != null)
        {
            _openAction.OnExecute -= OnOpenWindowRequested;
            _openAction.Dispose();
            _openAction = null;
        }
    }

    private IAimpMenuItem? RegisterMenuItem(ParentMenuType parentMenu, string itemId)
    {
        var menuManager = Player?.ServiceMenuManager;
        var core = Player?.Core;
        if (menuManager == null || core == null)
        {
            return null;
        }

        var createResult = core.CreateObject(AimpObjectType.AimpMenuItem);
        if (createResult.ResultType != ActionResultType.OK || createResult.Result is not IAimpMenuItem menuItem)
        {
            return null;
        }

        menuItem.Id = itemId;
        menuItem.Name = MenuTitle;
        menuItem.Style = MenuItemStyle.Normal;
        menuItem.Enabled = true;
        menuItem.Visible = true;

        if (_openAction != null)
        {
            menuItem.Action = _openAction;
        }
        else
        {
            menuItem.OnExecute += OnOpenWindowRequested;
        }

        var addResult = menuManager.Add(parentMenu, menuItem);
        if (addResult.ResultType != ActionResultType.OK)
        {
            menuItem.Dispose();
            return null;
        }

        return menuItem;
    }

    private void RemoveMenuItem(IAimpMenuItem? menuItem)
    {
        if (menuItem == null)
        {
            return;
        }

        try
        {
            menuItem.OnExecute -= OnOpenWindowRequested;
            Player?.ServiceMenuManager?.Delete(menuItem);
        }
        catch
        {
            // Игнорируем при выгрузке AIMP.
        }
        finally
        {
            menuItem.Dispose();
        }
    }

    private void OnOpenWindowRequested(object? sender, EventArgs e)
    {
        ShowOrActivateWindow();
    }

    private void ShowOrActivateWindow()
    {
        if (Player == null)
        {
            return;
        }

        if (_window != null)
        {
            if (_window.WindowState == WindowState.Minimized)
            {
                _window.WindowState = WindowState.Normal;
            }

            _window.Activate();
            return;
        }

        var librarySource = new AimpLibrarySource(Player);
        var filterService = new DateLibraryFilterService(new WindowsFileSystemMetadataProvider());
        var playlistLauncher = new AimpPlaylistLauncher(Player);

        var viewModel = new DateLibraryViewModel(
            includePlaylists => librarySource.CollectRegisteredFiles(includePlaylists),
            filterService,
            playlistLauncher);

        IntPtr ownerHandle = IntPtr.Zero;
        try
        {
            ownerHandle = Player.Win32Manager?.GetAimpHandle() ?? IntPtr.Zero;
        }
        catch
        {
            ownerHandle = IntPtr.Zero;
        }

        _window = new DateLibraryWindow(viewModel, ownerHandle);
        _window.Closed += OnWindowClosed;
        _window.Show();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (_window != null)
        {
            _window.Closed -= OnWindowClosed;
            _window = null;
        }
    }

    private void CloseWindowIfOpen()
    {
        if (_window == null)
        {
            return;
        }

        try
        {
            _window.Closed -= OnWindowClosed;
            _window.Close();
        }
        catch
        {
            // Игнорируем при завершении процесса AIMP.
        }
        finally
        {
            _window = null;
        }
    }
}
