using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.App.ViewModels;

/// <summary>Bringing other pictures into the image: from files, from the clipboard, and resizing one layer.</summary>
public sealed partial class RasterDocumentViewModel
{
    [RelayCommand]
    private async Task AddPicture()
    {
        foreach (var path in await Dialogs.PickPicturesAsync())
        {
            await AddFileAsync(path);
        }
    }

    /// <summary>Adds a picture file as a new layer, made smaller when it does not fit.</summary>
    public async Task AddFileAsync(string path)
    {
        if (!CanEdit)
        {
            return;
        }

        FinishGesture();
        var name = Path.GetFileName(path);
        var picture = await RunBusyAsync(Loc.Format("Busy_Opening", name), token => ImageImporter.Import(path, cancellationToken: token).Flatten(), path);
        if (picture is not null)
        {
            await AddPictureAsync(picture, Path.GetFileNameWithoutExtension(path), null, "Doc_AddPicture");
        }
    }

    /// <summary>Puts <paramref name="picture"/> on its own layer, at <paramref name="position"/> or in the middle.</summary>
    private async Task AddPictureAsync(PixelBuffer picture, string name, (int X, int Y)? position, string description)
    {
        var (width, height) = (_document.Width, _document.Height);
        var fit = Math.Min(1, Math.Min((double)width / picture.Width, (double)height / picture.Height));
        var layer = await RunBusyAsync(Loc["Busy_Working"], token =>
        {
            var pixels = fit < 1
                ? RasterTransforms.Resize(picture, Math.Max(1, (int)(picture.Width * fit)), Math.Max(1, (int)(picture.Height * fit)), ResampleMethod.Lanczos, token)
                : picture;
            var (x, y) = fit == 1 && position is { } p && Shows(p, picture)
                ? p
                : ((width - pixels.Width) / 2, (height - pixels.Height) / 2);
            return LayerPieces.Place(new RasterLayer(name, pixels), [LayerPieces.Plain(pixels, x, y)], width, height);
        });
        if (layer is null)
        {
            return;
        }

        InsertAboveSelected(layer, description);
        SelectedTool = Tools.First(t => t.Kind == RasterToolKind.Move);
        Say(fit < 1 ? "Status_PictureShrunk" : "Status_PictureAdded");
    }

    private bool Shows((int X, int Y) position, PixelBuffer picture) =>
        !new PixelRect(position.X, position.Y, picture.Width, picture.Height).Intersect(_document.Grid.Bounds).IsEmpty;

    /// <summary>Copies the selected area of the layer, or everything on it.</summary>
    [RelayCommand]
    private async Task<bool> Copy()
    {
        if (!CanEdit || SelectedLayer is not { } layer)
        {
            return false;
        }

        FinishGesture();
        var pixels = layer is { Mask: { } mask, IsMaskOn: true } ? Compositor.Flatten([LayerPieces.Plain(layer.Pixels, 0, 0, mask)], _document.Width, _document.Height) : layer.Pixels;
        if (RasterOps.Extract(pixels, _document.Selection) is not { } copied)
        {
            Say("Status_NothingToCopy");
            return false;
        }

        await Dialogs.CopyAsync(new ClipboardContent(copied.Pixels, (copied.X, copied.Y)));
        Say("Status_Copied");
        return true;
    }

    [RelayCommand]
    private async Task Cut()
    {
        if (!CanEdit || PaintableLayer() is not { } layer)
        {
            return;
        }

        FinishGesture();
        var area = _document.Selection ?? Selections.All(_document.Width, _document.Height);
        if (!await Copy())
        {
            return;
        }

        var recorder = new PixelEditRecorder(_document, layer);
        _document.NotifyPixelsChanged(layer, RasterOps.ClearSelected(recorder, area));
        Record(recorder.Finish("Doc_Cut"));
    }

    /// <summary>Puts what is on the clipboard on a new layer.</summary>
    [RelayCommand]
    private async Task Paste()
    {
        if (!CanEdit)
        {
            return;
        }

        FinishGesture();
        if (await Dialogs.PasteAsync() is not { Picture: { } picture } content)
        {
            Say("Status_NothingToPaste");
            return;
        }

        await AddPictureAsync(picture, NewLayerName(), content.Position, "Doc_Paste");
    }

    /// <summary>Makes what is on the selected layer bigger or smaller, around its centre.</summary>
    [RelayCommand(CanExecute = nameof(HasSelectedLayer))]
    private async Task ResizeLayer()
    {
        if (!CanEdit || PaintableLayer() is not { } layer)
        {
            return;
        }

        if (LayerPieces.Content(layer) is not { } content)
        {
            Say("Status_LayerEmpty");
            return;
        }

        var (from, x, y, hidden) = content;
        var request = await Dialogs.ShowDialogAsync(new ResizeViewModel(Loc["Cmd_ResizeLayer"].TrimEnd('…'), from.Width, from.Height, showMethod: true));
        if (request is null || (request.Width == from.Width && request.Height == from.Height))
        {
            return;
        }

        var resized = await RunBusyAsync(Loc["Busy_Working"], token =>
        {
            PixelBuffer Scale(PixelBuffer pixels) => RasterTransforms.Resize(pixels, request.Width, request.Height, request.Method, token);
            return LayerPieces.Place(layer, [LayerPieces.Plain(Scale(from), x + ((from.Width - request.Width) / 2), y + ((from.Height - request.Height) / 2),
                hidden is null ? null : LayerMask.FromPixels(Scale(hidden.ToPixels())))], _document.Width, _document.Height);
        });
        if (resized is null)
        {
            return;
        }

        Execute(new ReplaceLayersCommand(_document, [.. Layers.Select(l => l == layer ? resized : l)], _document.Width, _document.Height, "Doc_ResizeLayer"));
        SelectedLayer = resized;
    }
}
