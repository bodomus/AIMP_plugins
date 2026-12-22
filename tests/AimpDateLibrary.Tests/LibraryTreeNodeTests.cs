using System;
using System.Linq;
using AimpDateLibrary.Models;
using Xunit;

namespace AimpDateLibrary.Tests;

public sealed class LibraryTreeNodeTests
{
    [Fact]
    public void FolderCheckboxes_CascadeAndUpdateIndeterminateState()
    {
        var folder = new LibraryTreeNode(@"D:\Music\Album", @"D:\Music\Album", true, DateTime.Today, false);
        var file1 = new LibraryTreeNode("01.mp3", @"D:\Music\Album\01.mp3", false, DateTime.Today, true, parent: folder);
        var file2 = new LibraryTreeNode("02.mp3", @"D:\Music\Album\02.mp3", false, DateTime.Today, true, parent: folder);
        folder.AddChild(file1);
        folder.AddChild(file2);

        // Изначально всё отмечено
        Assert.Equal(true, folder.IsChecked);
        Assert.Equal(2, folder.GetSelectedPaths().Count());

        // Снимаем один файл -> папка переходит в неопределённое состояние (null)
        file1.IsChecked = false;
        Assert.Null(folder.IsChecked);
        Assert.Equal(new[] { @"D:\Music\Album\02.mp3" }, folder.GetSelectedPaths().ToArray());

        // Снимаем второй файл -> папка становится unchecked (false)
        file2.IsChecked = false;
        Assert.Equal(false, folder.IsChecked);
        Assert.Empty(folder.GetSelectedPaths());

        // Отмечаем папку -> оба файла снова отмечены
        folder.IsChecked = true;
        Assert.Equal(true, file1.IsChecked);
        Assert.Equal(true, file2.IsChecked);
        Assert.Equal(2, folder.GetSelectedPaths().Count());
    }

    [Fact]
    public void GetSelectedPaths_EmptyFolder_DoesNotReturnFolderPath()
    {
        var emptyFolder = new LibraryTreeNode(@"D:\Music\Folder", @"D:\Music\Folder", true, DateTime.Today, true);

        Assert.Empty(emptyFolder.GetSelectedPaths());
    }
}
