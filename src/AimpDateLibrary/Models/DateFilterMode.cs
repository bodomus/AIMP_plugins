namespace AimpDateLibrary.Models;

/// <summary>
/// Режим выбора даты файла/папки на диске для фильтрации.
/// </summary>
public enum DateFilterMode
{
    /// <summary>
    /// Дата последнего изменения на диске (LastWriteTime).
    /// </summary>
    LastWriteTime = 0,

    /// <summary>
    /// Дата создания на диске (CreationTime).
    /// </summary>
    CreationTime = 1
}
