using System;
using System.ComponentModel;
using System.IO;
using Dock.Model.Mvvm.Controls;
using WolvenKit.App.Models.Docking;
using WolvenKit.App.ViewModels.Documents;

namespace WolvenKit.Desktop.Docking;

/// <summary>
/// Dock.Avalonia <see cref="Tool"/> wrapper around a clean <see cref="WolvenKit.App"/> <see cref="IDockElement"/>.
/// </summary>
public sealed class WolvenToolDockable : Tool
{
    public WolvenToolDockable(IDockElement element)
    {
        Element = element;
        Id = element.GetType().Name;
        Title = string.IsNullOrWhiteSpace(element.Header) ? Id : element.Header;
        CanClose = true;
        CanFloat = true;
        CanPin = false;
        CanDrag = true;
        CanDrop = true;
        CanPin = true;
        CanDrag = true;
        CanDrop = true;

        Element.PropertyChanged += OnElementPropertyChanged;
    }

    public IDockElement Element { get; }

    public string HomeDockId { get; set; } = string.Empty;

    private void OnElementPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IDockElement.Header))
        {
            Title = Element.Header;
        }
    }
}

/// <summary>
/// Dock.Avalonia <see cref="Document"/> wrapper around an open <see cref="IDocumentViewModel"/>.
/// </summary>
public sealed class WolvenDocumentDockable : Document
{
    public WolvenDocumentDockable(IDocumentViewModel document)
    {
        DocumentModel = document;
        Id = string.IsNullOrWhiteSpace(document.ContentId)
            ? Guid.NewGuid().ToString("N")
            : document.ContentId;
        Extension = Path.GetExtension(document.ContentId ?? string.Empty).TrimStart('.').ToLowerInvariant();
        RelativePath = (document as RedDocumentViewModel)?.RelativePath ?? document.FilePath ?? document.ContentId ?? string.Empty;
        CanClose = true;
        CanFloat = true;
        CanPin = false;
        CanDrag = true;
        CanDrop = true;

        SyncTitle();
        DocumentModel.PropertyChanged += OnDocumentPropertyChanged;
    }

    public IDocumentViewModel DocumentModel { get; }

    public string Extension { get; }

    public string RelativePath { get; }

    private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IDocumentViewModel.Header) or nameof(IDocumentViewModel.IsDirty))
        {
            SyncTitle();
        }
    }

    private void SyncTitle()
    {
        var header = string.IsNullOrWhiteSpace(DocumentModel.Header) ? "Document" : DocumentModel.Header;
        Title = DocumentModel.IsDirty && !header.EndsWith('*') ? $"{header}*" : header;
    }
}
