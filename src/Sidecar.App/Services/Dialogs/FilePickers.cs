using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Sidecar.App.ViewModels;
using Sidecar.App.Views;
using Sidecar.Core.Config;
using Sidecar.Core.Lists;
using Sidecar.Core.Reference;
using Sidecar.Core.Search;

namespace Sidecar.App.Services.Dialogs;

/// <summary>The system's pickers for folders and files.</summary>
public sealed class FilePickers(Window owner) : IFilePickers
{
    public async Task<string?> PickFolder(string title)
    {
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<string?> PickPicture(string title, bool orProgram = false)
    {
        var fileType = orProgram ? PicturesAndPrograms : FilePickerFileTypes.ImageAll;
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = false, FileTypeFilter = [fileType] });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    private static FilePickerFileType PicturesAndPrograms =>
        new("Pictures and programs") { Patterns = [.. FilePickerFileTypes.ImageAll.Patterns ?? [], "*.ico", "*.exe"] };

    public async Task<IReadOnlyList<string>> PickReferenceFiles(string title, bool several)
    {
        var fileType = new FilePickerFileType("Pictures, tables and text") { Patterns = [.. FilePickerFileTypes.ImageAll.Patterns ?? [], "*.csv", "*.md", "*.txt"] };
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = several, FileTypeFilter = [fileType] });
        return files.Select(file => file.TryGetLocalPath()).OfType<string>().ToList();
    }
}
