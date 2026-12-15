using System;
using System.IO;
using WolvenKit.App.Extensions;
using WolvenKit.App.Helpers;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.Shell;
using WolvenKit.Common.Conversion;
using WolvenKit.RED4.CR2W.JSON;

namespace WolvenKit.App.Scripting;

public class ScriptDocumentWrapper
{
    private readonly IDocumentViewModel _documentViewModel;
    private readonly AppViewModel _appViewModel;

    public ScriptDocumentWrapper(IDocumentViewModel documentViewModel, AppViewModel appViewModel)
    {
        _documentViewModel = documentViewModel;
        _appViewModel = appViewModel;

        if (documentViewModel is RedDocumentViewModel redDocumentViewModel)
        {
            RelativePath = redDocumentViewModel.RelativePath;
        }

        FilePath = _documentViewModel.FilePath ?? Path.Combine(Path.GetTempPath(), Path.GetTempFileName());
        FileName = Path.GetFileName(FilePath);
        Extension = Path.GetExtension(FilePath).Replace(".", "");

        if (documentViewModel is DocumentViewModel doc)
        {
            IsDirty = doc.IsDirty;
        }
    }

    public string FilePath { get; }
    public string? RelativePath { get; }

    public string FileName { get; }
    public string Extension { get; }

    public bool IsDirty { get; set; }

    public object? GetGameFile(string type)
    {
        if (_documentViewModel is not RedDocumentViewModel red)
        {
            return null;
        }

        if (type == "cr2w")
        {
            return red.Cr2wFile;
        }

        if (type == "json")
        {
            var dto = new RedFileDto(red.Cr2wFile);
            return RedJsonSerializer.Serialize(dto);
        }

        throw new NotSupportedException($"Unknown type \"{type}\"");
    }

    public void Save() => _documentViewModel.SaveCommand.SafeExecute();

    public bool Reload(bool force) => _documentViewModel.Reload(force);

    public void Close() => DispatcherHelper.RunOnMainThread(() => _appViewModel.CloseFile(_documentViewModel));
}
