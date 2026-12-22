using System;
using System.Windows;
using System.Windows.Forms.Integration;
using System.Windows.Interop;

namespace AimpDateLibrary.UI;

/// <summary>
/// Окно плагина AIMP «Библиотека файлов по дате».
/// </summary>
public partial class DateLibraryWindow : Window
{
    private readonly DateLibraryViewModel _viewModel;

    public DateLibraryWindow(DateLibraryViewModel viewModel, IntPtr ownerHandle)
    {
        InitializeComponent();

        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;

        if (ownerHandle != IntPtr.Zero)
        {
            var interopHelper = new WindowInteropHelper(this)
            {
                Owner = ownerHandle
            };
        }

        // Корректная обработка клавиатурного ввода (Tab, Enter, Backspace, ввод даты)
        // в немодальном WPF-окне, открытом из нативного Win32/Delphi цикла сообщений AIMP.
        ElementHost.EnableModelessKeyboardInterop(this);
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.Dispose();
        base.OnClosed(e);
    }
}
