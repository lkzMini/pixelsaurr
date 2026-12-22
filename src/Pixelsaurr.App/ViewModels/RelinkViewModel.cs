using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.App.ViewModels;

/// <summary>New path for each media file that was found again.</summary>
public sealed record RelinkResult(IReadOnlyDictionary<Guid, string> NewPaths);

public sealed partial class RelinkItemViewModel(MediaReference media) : ObservableObject
{
    public MediaReference Media { get; } = media;

    public string Name => Media.Name;

    public string OldPath => Media.Path;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(IsFound))]
    public partial string? NewPath { get; set; }

    public bool IsFound => NewPath is not null;

    public string Status => NewPath ?? Localizer.Instance["Relink_NotFound"];
}

/// <summary>The "relink" dialog shown when a project references files that are no longer where they were.</summary>
public sealed partial class RelinkViewModel : DialogViewModel<RelinkResult>
{
    private readonly IDialogService _dialogs;

    public RelinkViewModel(IEnumerable<MediaReference> missing, IDialogService dialogs)
    {
        _dialogs = dialogs;
        Items = [.. missing.Select(m => new RelinkItemViewModel(m))];
    }

    public ObservableCollection<RelinkItemViewModel> Items { get; }

    [RelayCommand]
    private async Task Locate(RelinkItemViewModel item)
    {
        if (await _dialogs.PickReplacementFileAsync(item.Name) is { } path)
        {
            item.NewPath = path;
        }
    }

    /// <summary>Searches a folder (and its subfolders) for the missing file names and relinks every one it finds.</summary>
    [RelayCommand]
    private async Task SearchFolder()
    {
        if (await _dialogs.PickFolderAsync(Loc["Relink_SearchFolder"].TrimEnd('…')) is not { } folder)
        {
            return;
        }

        var wanted = Items.Where(i => !i.IsFound).ToList();
        var found = await Task.Run(() => Find(folder, wanted.Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase)));
        foreach (var item in wanted)
        {
            if (found.TryGetValue(item.Name, out var path))
            {
                item.NewPath = path;
            }
        }
    }

    protected override RelinkResult? BuildResult() =>
        new(Items.Where(i => i.NewPath is not null).ToDictionary(i => i.Media.Id, i => i.NewPath!));

    private static Dictionary<string, string> Find(string folder, HashSet<string> names)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 8 };
        foreach (var file in Directory.EnumerateFiles(folder, "*", options))
        {
            var name = Path.GetFileName(file);
            if (names.Contains(name) && !result.ContainsKey(name))
            {
                result[name] = file;
                if (result.Count == names.Count)
                {
                    break;
                }
            }
        }

        return result;
    }
}
