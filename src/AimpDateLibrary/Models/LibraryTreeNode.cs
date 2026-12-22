using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;

namespace AimpDateLibrary.Models;

/// <summary>
/// Узел дерева «Папка -> Файлы» с поддержкой каскадного трёхсостоянийного чекбокса.
/// </summary>
public sealed class LibraryTreeNode : INotifyPropertyChanged
{
    private bool? _isChecked = true;
    private bool _isExpanded = true;
    private bool _suppressCascade;

    public LibraryTreeNode(
        string name,
        string fullPath,
        bool isFolder,
        DateTime? diskDate,
        bool matchedDirectly,
        string? badgeText = null,
        LibraryTreeNode? parent = null)
    {
        Name = name;
        FullPath = fullPath;
        IsFolder = isFolder;
        DiskDate = diskDate;
        MatchedDirectly = matchedDirectly;
        BadgeText = badgeText ?? string.Empty;
        Parent = parent;
        Children = new ObservableCollection<LibraryTreeNode>();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Вызывается при изменении состояния выбора узла или его потомков.
    /// </summary>
    public event EventHandler? SelectionChanged;

    public string Name { get; }

    public string FullPath { get; }

    public bool IsFolder { get; }

    public DateTime? DiskDate { get; }

    /// <summary>
    /// Показывает, совпал ли именно этот элемент (файл или сама папка) по дате на диске.
    /// </summary>
    public bool MatchedDirectly { get; }

    public string BadgeText { get; }

    public bool HasBadge => !string.IsNullOrEmpty(BadgeText);

    public string DateText => DiskDate.HasValue
        ? DiskDate.Value.ToString("dd.MM.yyyy HH:mm")
        : "—";

    public string IconGlyph => IsFolder ? "📁" : "🎵";

    public LibraryTreeNode? Parent { get; }

    public ObservableCollection<LibraryTreeNode> Children { get; }

    public string ChildrenSummary => IsFolder
        ? $"({Children.Count} {FormatTrackWord(Children.Count)})"
        : string.Empty;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value)
            {
                return;
            }

            _isExpanded = value;
            OnPropertyChanged();
        }
    }

    public bool? IsChecked
    {
        get => _isChecked;
        set
        {
            // При ручном клике пользователя по неопределённому (null) чекбоксу папки
            // переводим в checked (true), а не оставляем null.
            if (_isChecked == value)
            {
                return;
            }

            _isChecked = value;
            OnPropertyChanged();

            if (!_suppressCascade)
            {
                if (IsFolder && value.HasValue)
                {
                    foreach (var child in Children)
                    {
                        child.SetCheckedFromParent(value.Value);
                    }
                }

                Parent?.RecalculateStateFromChildren();
            }

            RaiseSelectionChangedUpward();
        }
    }

    public void AddChild(LibraryTreeNode child)
    {
        Children.Add(child);
        OnPropertyChanged(nameof(ChildrenSummary));
    }

    /// <summary>
    /// Возвращает все выбранные пути аудиофайлов из данного узла и его дочерних узлов.
    /// Если папка выбрана и не содержит дочерних файлов, возвращает путь самой папки.
    /// </summary>
    public IEnumerable<string> GetSelectedPaths()
    {
        if (!IsFolder)
        {
            if (IsChecked == true)
            {
                yield return FullPath;
            }

            yield break;
        }

        if (Children.Count == 0)
        {
            if (IsChecked == true)
            {
                yield return FullPath;
            }

            yield break;
        }

        foreach (var child in Children)
        {
            foreach (var path in child.GetSelectedPaths())
            {
                yield return path;
            }
        }
    }

    /// <summary>
    /// Устанавливает состояние чекбокса для всех узлов поддерева.
    /// </summary>
    public void SetCheckedRecursive(bool isChecked)
    {
        IsChecked = isChecked;
    }

    private void SetCheckedFromParent(bool value)
    {
        _suppressCascade = true;
        try
        {
            if (_isChecked != value)
            {
                _isChecked = value;
                OnPropertyChanged(nameof(IsChecked));
            }

            foreach (var child in Children)
            {
                child.SetCheckedFromParent(value);
            }
        }
        finally
        {
            _suppressCascade = false;
        }
    }

    private void RecalculateStateFromChildren()
    {
        if (Children.Count == 0)
        {
            return;
        }

        bool allChecked = Children.All(c => c.IsChecked == true);
        bool allUnchecked = Children.All(c => c.IsChecked == false);
        bool? newState = allChecked ? true : (allUnchecked ? false : null);

        _suppressCascade = true;
        try
        {
            if (_isChecked != newState)
            {
                _isChecked = newState;
                OnPropertyChanged(nameof(IsChecked));
            }
        }
        finally
        {
            _suppressCascade = false;
        }

        Parent?.RecalculateStateFromChildren();
    }

    private void RaiseSelectionChangedUpward()
    {
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        Parent?.RaiseSelectionChangedUpward();
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private static string FormatTrackWord(int count)
    {
        int mod100 = count % 100;
        int mod10 = count % 10;
        if (mod100 is >= 11 and <= 14)
        {
            return "файлов";
        }

        return mod10 switch
        {
            1 => "файл",
            2 or 3 or 4 => "файла",
            _ => "файлов"
        };
    }
}
