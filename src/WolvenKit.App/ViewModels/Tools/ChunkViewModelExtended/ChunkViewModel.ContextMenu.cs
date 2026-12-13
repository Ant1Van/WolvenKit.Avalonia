using CommunityToolkit.Mvvm.ComponentModel;
using WolvenKit.App.Services;
using WolvenKit.RED4.Types;

namespace WolvenKit.App.ViewModels.Shell;

public partial class ChunkViewModel
{
    [ObservableProperty] private bool _isShiftKeyPressed;

    [ObservableProperty] private bool _isCtrlKeyPressed;
    [ObservableProperty] private bool _isAltKeyPressed;

    [ObservableProperty] private bool _isMaterial;

    [ObservableProperty] private bool _isMaterialArray;
    [ObservableProperty] private bool _shouldShowCreateMatDef;
    [ObservableProperty] private bool _shouldShowCreateExternalMatDef;

    [ObservableProperty] private bool _duplicatesAsNew;

    [ObservableProperty] private bool _isMultipleItemsSelected;
    [ObservableProperty] private bool _isMultipleItemsCopied;



    public void RefreshContextMenuFlags()
    {
        IsShiftKeyPressed = ModifierViewStateService.IsShiftBeingHeld;
        IsCtrlKeyPressed = ModifierViewStateService.IsCtrlBeingHeld;
        IsAltKeyPressed = ModifierViewStateService.IsAltBeingHeld;

        IsMaterial = ResolvedData is CMaterialInstance or CResourceAsyncReference<IMaterial>;

        IsMaterialArray = ResolvedData is CArray<IMaterial> or CArray<CResourceAsyncReference<IMaterial>>;

        DuplicatesAsNew = ResolvedData is worldCompiledEffectPlacementInfo or CMeshMaterialEntry;

        IsMultipleItemsSelected = (Parent?.Tab?.SelectedChunks?.Count ?? 0) > 1;
}
}
