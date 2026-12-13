using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DynamicData;
using DynamicData.Binding;
using WolvenKit.App.Extensions;
using WolvenKit.App.Factories;
using WolvenKit.App.Helpers;
using WolvenKit.App.Models;
using WolvenKit.App.Models.Nodify;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Documents;
using WolvenKit.App.ViewModels.GraphEditor.Nodes;
using WolvenKit.App.ViewModels.Tools.EditorDifficultyLevel;
using WolvenKit.Common;
using WolvenKit.Common.Model;
using WolvenKit.Common.Services;
using WolvenKit.Core.Exceptions;
using WolvenKit.Core.Extensions;
using WolvenKit.Core.Helpers;
using WolvenKit.Core.Interfaces;
using WolvenKit.Modkit.RED4;
using WolvenKit.Modkit.RED4.Tools;
using WolvenKit.RED4.Archive;
using WolvenKit.RED4.Archive.Buffer;
using WolvenKit.RED4.Archive.CR2W;
using WolvenKit.RED4.CR2W;
using WolvenKit.RED4.Types;
using YamlDotNet.Serialization;
using static WolvenKit.RED4.Types.RedReflection;
using CKeyValuePair = WolvenKit.RED4.Types.CKeyValuePair;
using IRedArray = WolvenKit.RED4.Types.IRedArray;
using IRedString = WolvenKit.RED4.Types.IRedString;
using ISerializable = WolvenKit.RED4.Types.ISerializable;
using Mat4 = System.Numerics.Matrix4x4;
using Quat = System.Numerics.Quaternion;
using Vec3 = System.Numerics.Vector3;
using Vec4 = System.Numerics.Vector4;

namespace WolvenKit.App.ViewModels.Shell;

public partial class ChunkViewModel : ObservableObject, ISelectableTreeViewItemModel, INode<ReferenceSocket>
{
    private readonly IChunkViewmodelFactory _chunkViewmodelFactory;
    private readonly IDocumentTabViewmodelFactory _tabViewmodelFactory;
    private readonly ILoggerService _loggerService;
    private readonly ISettingsManager _settingsManager;
    private readonly IProjectManager _projectManager;
    private readonly IAppArchiveManager _archiveManager;
    private readonly IHashService _hashService;
    private readonly AppViewModel _appViewModel;
    private readonly ITweakDBService _tweakDbService;
    private readonly ILocKeyService _locKeyService;
    private readonly Red4ParserService _parserService;
    private readonly CRUIDService _cruidService;


    private static readonly List<string> s_hiddenProperties = new()
    {
        "meshMeshMaterialBuffer.rawDataHeaders",
        "meshMeshMaterialBuffer.rawData",
        "entEntityTemplate.compiledData",
        "appearanceAppearanceDefinition.compiledData",
        "inkWidgetLibraryItem.packageData"
    };

    private bool _propertiesLoaded;

    private const BindingFlags s_defaultLookup = BindingFlags.Instance | BindingFlags.Public;

    private readonly RDTDataViewModel? _tab;

    private Flags? _flags;
    private Type? _displayAsEnumType;

    private int _propertyCountCache = -1;

    public int NodeIdxInParent = -1;

    #region Constructors

    public ChunkViewModel(IRedType data, string name, AppViewModel appViewModel,
        IChunkViewmodelFactory chunkViewmodelFactory,
        IDocumentTabViewmodelFactory tabViewmodelFactory,
        IHashService hashService,
        ILoggerService loggerService,
        IProjectManager projectManager,
        ISettingsManager settingsManager,
        IAppArchiveManager archiveManager,
        ITweakDBService tweakDbService,
        ILocKeyService locKeyService,
        Red4ParserService parserService,
        CRUIDService cruidService,
        ChunkViewModel? parent = null,
        bool isReadOnly = false
    )
    {
        _chunkViewmodelFactory = chunkViewmodelFactory;
        _tabViewmodelFactory = tabViewmodelFactory;
        _hashService = hashService;
        _loggerService = loggerService;
        _settingsManager = settingsManager;
        _projectManager = projectManager;
        _archiveManager = archiveManager;
        _tweakDbService = tweakDbService;
        _locKeyService = locKeyService;
        _parserService = parserService;
        _cruidService = cruidService;

        _appViewModel = appViewModel;
        _data = data;
        Parent = parent;
        _propertyName = name;
        _displayName = name;
        IsReadOnly = isReadOnly;

        DifficultyLevelFieldInformation =
            EditorDifficultyLevelFieldFactory.GetInstance(_settingsManager.DefaultEditorDifficultyLevel);
        // If the parent is an array, the numeric index will be passed as property name
        if (IsInArray && int.TryParse(name, out var arrayIndex))
        {
            NodeIdxInParent = arrayIndex;
        }

        SelfList = new ObservableCollectionExtended<ChunkViewModel>(new[] { this });

        if (HasChildren())
        {
            TempList = new ObservableCollectionExtended<ChunkViewModel>(new[]
            {
                chunkViewmodelFactory.ChunkViewModel(new RedDummy(), nameof(RedDummy), _appViewModel, this)
            });
        }

        CalculateIsDefault();
        CalculateValue();
        CalculateDescriptor();
        CalculateEditorDifficultyVisibility();

        CalculateDisplayName();
    }

    public ChunkViewModel(IRedType data, RDTDataViewModel tab, AppViewModel appViewModel,
        IChunkViewmodelFactory chunkViewmodelFactory,
        IDocumentTabViewmodelFactory tabViewmodelFactory,
        IHashService hashService,
        ILoggerService loggerService,
        IProjectManager projectManager,
        ISettingsManager settingsManager,
        IAppArchiveManager archiveManager,
        ITweakDBService tweakDbService,
        ILocKeyService locKeyService,
        Red4ParserService parserService,
        CRUIDService cruidService,
        bool isReadOnly = false
    )
        : this(data, nameof(RDTDataViewModel), appViewModel,
            chunkViewmodelFactory, tabViewmodelFactory, hashService, loggerService, projectManager,
            settingsManager, archiveManager, tweakDbService, locKeyService, parserService,
            cruidService, null, isReadOnly)
    {
        _tab = tab;
        RelativePath = _tab.Parent.RelativePath;
        IsExpanded = true;
    }

    public ChunkViewModel(IRedType export, ReferenceSocket socket, AppViewModel appViewModel,
        IChunkViewmodelFactory chunkViewmodelFactory,
        IDocumentTabViewmodelFactory tabViewmodelFactory,
        IHashService hashService,
        ILoggerService loggerService,
        IProjectManager projectManager,
        ISettingsManager settingsManager,
        IAppArchiveManager archiveManager,
        ITweakDBService tweakDbService,
        ILocKeyService locKeyService,
        Red4ParserService parserService,
        CRUIDService cruidService,
        bool isReadOnly = false
    )
        : this(export, nameof(ReferenceSocket), appViewModel,
            chunkViewmodelFactory, tabViewmodelFactory, hashService, loggerService, projectManager,
            settingsManager, archiveManager, tweakDbService, locKeyService, parserService,
            cruidService, null, isReadOnly
        )
    {
        Socket = socket;
        socket.Node = this;
        RelativePath = socket.File;
    }

    /// <summary>
    /// Some nodes should have a different display name, for example chunkmaterials.
    /// </summary>
    private void CalculateDisplayName()
    {
        if (!IsInArray || Parent is null)
        {
            return;
        }

        if (Parent.DisplayName is not "chunkMaterials" || Parent.ResolvedData is not CArray<CName> chunkMaterials ||
            GetRootModel().ResolvedData is not CMesh cMesh)
        {
            return;
        }

        var (numLodLevels, numSubmeshesPerLod) = MeshTools.GetLodInfo(cMesh);

        var lodSuffix = "";
        var lodIndex = 1;
        if (numLodLevels > 1 && numSubmeshesPerLod != chunkMaterials.Count && int.TryParse(Name, out var index))
        {
            index -= numSubmeshesPerLod;
            while (index >= 0)
            {
                lodIndex += 1;
                index -= numSubmeshesPerLod;
            }

            lodSuffix = $"_LOD{lodIndex}";
        }

        DisplayName = $"submesh_{Name.PadLeft(2, '0')}{lodSuffix}";
    }

    partial void OnIsSelectedChanged(bool value)
    {
        if (IsSelected && !_propertiesLoaded)
        {
            CalculateProperties();
        }
    }

    private static readonly List<Type> s_skipExpansionTypes =
    [
        typeof(CKeyValuePair), typeof(Vector4), typeof(Vector3)
    ];

    /// <summary>
    /// On expanding a node: conditionally expand child nodes for convenience (e.g. if there's only one child)
    /// </summary>
    /// <param name="value"></param>
    partial void OnIsExpandedChanged(bool value)
    {
        if (IsExpanded && !_propertiesLoaded)
        {
            CalculateProperties();
        }

        if (IsShiftKeyPressed)
        {
            SetChildExpansionStates(IsExpanded);
            return;
        }

        // expand / collapse nested elements. Why click twice.
        if (!IsArray)
        {
            var visibleProperties = TVProperties.Where(p => !p.IsHiddenByEditorDifficultyLevel).ToList();
            if (visibleProperties.Count == 1)
            {
                var prop = visibleProperties.First();
                // ... unless we don't want to expand them (e.g. because they're primitives or so)
                if (!IsExpanded || (prop.Value != prop.Descriptor &&
                                    (s_skipExpansionTypes.Contains(prop.ResolvedData.GetType()) ||
                                     prop.ResolvedData is IRedMeshComponent)))
                {
                    prop.IsExpanded = IsExpanded;
                }

                return;
            }
        }

        if (TVProperties.Where(p => !p.IsHiddenByEditorDifficultyLevel).ToList() is { Count: 1 } visibleProps)
        {
            visibleProps[0].IsExpanded = IsExpanded;
            return;
        }

        // Some special cases should be auto-expanded, e.g. if the parent only has one "interesting" property
        if (!IsExpanded)
        {
            return;
        }

        void InitializeChild(ChunkViewModel? tvPropChild)
        {
            if (tvPropChild?.ResolvedData is not RedDummy)
            {
                return;
            }

            foreach (var chunkViewModel in tvPropChild.TVProperties)
            {
                if (chunkViewModel.ResolvedData is RedDummy)
                {
                    chunkViewModel.RecalculateProperties();
                }
            }
        }


        // expand / collapse "special" children, e.g. if the parent holds no properties we care for
        switch (ResolvedData)
        {
            case meshMeshAppearance when TVProperties.FirstOrDefault() is { Name: "chunkMaterials" } tvPropChild:
            {
                InitializeChild(tvPropChild);
                tvPropChild.IsExpanded = IsExpanded;
                break;
            }
            case CMaterialInstance when GetPropertyChild("values") is ChunkViewModel valueChild:
            {
                InitializeChild(valueChild);
                valueChild.IsExpanded = IsExpanded;
                break;
            }
            case entGarmentParameter when GetPropertyChild("componentsData") is ChunkViewModel valueChild:
            {
                InitializeChild(valueChild);
                valueChild.IsExpanded = IsExpanded;
                break;
            }
            default:
                break;
        }
    }


    #endregion Constructors

    #region Properties

    public ObservableCollectionExtended<ChunkViewModel> SelfList { get; set; } = new();

    public ObservableCollectionExtended<ChunkViewModel> TempList { get; set; } = new();

    // Full list of properties
    public ObservableCollectionExtended<ChunkViewModel> Properties { get; } = new();

    // Tree view properties (for the panel on the left)
    public ObservableCollectionExtended<ChunkViewModel> TVProperties => _propertiesLoaded ? Properties : TempList;

    private List<ChunkViewModel> GetTvProperties()
    {
        CalculateProperties();
        return TVProperties.ToList();
    }

    // DisplayProperties (for the panel on the right)
    public ObservableCollectionExtended<ChunkViewModel> DisplayProperties =>
        MightHaveChildren() ? Properties : SelfList;

    // Fix annoying "Property not found" error spam
    public bool IsDeletable => true;

    // Second view column. Populated in CalculateValue().
    // For view style, see PropertyValueStyle in RedTreeView.xml
    [ObservableProperty] private string? _value;

    // First view column (e.g. name).
    // For view style, see PropertyKeyStyle in RedTreeView.xml
    [ObservableProperty] private string? _descriptor;

    // For view decoration, default values will be displayed in italic
    [ObservableProperty] private bool _isDefault;

    // Would be cool to still allow copying from readonly nodes :/
    [ObservableProperty] private bool _isReadOnly;

    // For view decoration. Extrapolated values will be darker.
    [ObservableProperty] private bool _isValueExtrapolated;

    [ObservableProperty]
    //[NotifyCanExecuteChangedFor(nameof(OpenRefCommand))]
    //[NotifyCanExecuteChangedFor(nameof(AddRefCommand))]
    //[NotifyCanExecuteChangedFor(nameof(AddHandleCommand))]
    //[NotifyCanExecuteChangedFor(nameof(AddItemToArrayCommand))]
    //[NotifyCanExecuteChangedFor(nameof(SaveBufferToDiskCommand))]
    //[NotifyCanExecuteChangedFor(nameof(LoadBufferFromDiskCommand))]
    //[NotifyCanExecuteChangedFor(nameof(RegenerateVisualControllerCommand))]
    //[NotifyCanExecuteChangedFor(nameof(AddItemToCompiledDataCommand))]
    //[NotifyCanExecuteChangedFor(nameof(DeleteItemCommand))]
    private IRedType _data;

    partial void OnDataChanged(IRedType value)
    {
        CalculateIsDefault();
        CalculateValue();
        CalculateDescriptor();
        CalculateEditorDifficultyVisibility();

        if (Parent is null)
        {
            return;
        }

        Parent.CalculateIsDefault();

        if (Tab is not null)
        {
            if (Parent.Data is IRedArray arr)
            {
                var index = int.Parse(PropertyName);
                if (index != -1)
                {
                    arr[index] = Data;
                    Tab.Parent.SetIsDirty(true);
                    Parent.NotifyChain(nameof(Data));
                }

                Parent.CalculateDescriptor();
                if (Parent.IsValueExtrapolated)
                {
                    Parent.CalculateValue();
                }

                if (Data is CName &&
                    Parent.Parent?.ResolvedData is meshMeshAppearance or redTagList or entVisualTagsSchema)
                {
                    Parent.Parent?.CalculateValue();
                }

                return;
            }

            var parentData = Parent.Data switch
            {
                IRedBaseHandle handle => handle.GetValue(),
                CVariant cVariant => cVariant.Value,
                _ => Parent.Data
            };

            if (parentData is RedBaseClass rbc)
            {
                if (Data is RedDummy)
                {
                    rbc.ResetProperty(PropertyName);
                }
                else
                {
                    rbc.SetProperty(PropertyName, Data);
                }

                Tab.Parent.SetIsDirty(true);
                Parent.NotifyChain(nameof(Data));
            }
            else
            {
                var pi = parentData?.GetType().GetProperty(PropertyName);
                if (pi is not null)
                {
                    if (pi.CanWrite)
                    {
                        pi.SetValue(parentData, Data is RedDummy ? null : Data);
                    }
                    else
                    {
                        Parent.Data = parentData is IRedRef
                            ? RedTypeManager.CreateAndInitRedType(parentData.RedType, Data)
                            : throw new InvalidOperationException($"Cannot write read-only property {PropertyName}.");
                    }

                    Tab.Parent.SetIsDirty(true);
                    Parent.NotifyChain(nameof(Data));
                }
            }
        }

        if (Parent.Data is CMeshMaterialEntry meshMaterialEntry)
        {
            string[] keys =
            {
                "localMaterialBuffer.materials", "preloadLocalMaterialInstances", "externalMaterials",
                "preloadExternalMaterials",
            };

            var idx = meshMaterialEntry.Index;

            foreach (var key in keys)
            {
                if (GetRootModel().GetPropertyChild(key) is not ChunkViewModel list || list.Properties.Count <= idx)
                {
                    continue;
                }

                list.Properties[idx].CalculateDescriptor();
                list.Properties[idx].CalculateValue();
            }
        }
        else if (Data is CResourceAsyncReference<IMaterial> or CResourceAsyncReference<CMesh>)
        {
            CalculateDescriptor();
        }

        if (Parent is null)
        {
            return;
        }

        if (Name is "chunkMask")
        {
            Parent.CalculateIsDefault();
        }
        else if (s_descriptorPropNames.Contains(Name)
                 || ResolvedData is IRedResourceAsyncReference
                 || ResolvedData is IRedResourceReference
                 || (ResolvedData is WorldPosition && Parent.ResolvedData is WorldTransform)
                 || Parent.ResolvedData is IRedResourceAsyncReference
                 || Parent.ResolvedData is CKeyValuePair
                 || Parent.ResolvedData is Multilayer_Layer
                 || Parent.ResolvedData is CMeshMaterialEntry
                 || Parent.ResolvedData is localizationPersistenceOnScreenEntry
                 || Parent.ResolvedData is IRedArray
                 || Parent.ResolvedData is appearancePartComponentOverrides)
        {
            Parent.CalculateIsDefault();
            Parent.CalculateDescriptor();
            Parent.CalculateValue();
        }
        else if (Parent.IsValueExtrapolated)
        {
            Parent.CalculateValue();
        }

        if (Parent.Parent?.IsValueExtrapolated is not true)
        {
            return;
        }

        Parent.CalculateDescriptor();
        Parent.Parent.CalculateValue();
    }

    [ObservableProperty] private ResourcePath _relativePath;

    [ObservableProperty] private bool _isSelected;

    [ObservableProperty] private bool _isDeleteReady;

    [ObservableProperty] private bool _isExpanded;

    [ObservableProperty] private bool _isHandled;

    [ObservableProperty] private string _propertyName;

    [ObservableProperty] private string _displayName;

    [ObservableProperty] private ReferenceSocket? _socket;

    [ObservableProperty] private IList<ReferenceSocket> _outputs = new ObservableCollection<ReferenceSocket>();

    [ObservableProperty] private Avalonia.Point _location;

    public bool ShouldShowWorldNodeDataImport => Data is worldCompiledNodeInstanceSetupInfo;

    public bool ShouldShowExportNodeData =>
        Parent is not null && Parent.Data is DataBuffer rb && rb.Data is worldNodeDataBuffer;

    public bool ShouldShowTweakXLMenu => (Tab?.NumSelectedItems ?? 1) == 1 &&
                                         (Data is gamedataTweakDBRecord || Data is TweakDBID ||
                                          Parent?.Data is gamedataTweakDBRecord ||
                                          Parent?.Data is TweakDBID);

    public bool ShouldShowHandleOperations => PropertyType.IsAssignableTo(typeof(IRedBaseHandle)) && !IsArray;

    public bool ShouldShowDynamicClassOperations => ResolvedData is IDynamicClass;

    public bool ShouldShowDynamicPropertyOperations => Parent is not null && Parent.ResolvedData is IDynamicClass;

    public bool ShouldShowArrayOps => IsInArray || IsArray;

    // Iterate over _all_ properties
    public int[] SelectedNodeIndices =>
        Properties.Where((x) => x.IsSelected).Select((x) => x.NodeIdxInParent).Where((x) => x > -1).ToArray();

    // For arrays of indexables, allow renumbering index properties (e.g. for materialDefinitions)
    // to get rid of duplicates and have all the ducks in a row
    public bool ShouldShowRenumberArrayIndexProperties =>
        IsArray && ResolvedData is CArray<CMeshMaterialEntry> or CArray<worldCompiledEffectPlacementInfo>;

    public IRedArray? ArraySelfOrParent => Parent?.ResolvedData is IRedArray ira ? ira : ResolvedData as IRedArray;

    public RDTDataViewModel? Tab => _tab ?? Parent?.Tab;

    public IRedType ResolvedData
    {
        get
        {
            //if (_resolvedDataCache == null)
            //{
            var data = Data;
            if (Data is IRedBaseHandle handle)
            {
                data = handle.GetValue() ?? (IRedType)new RedDummy();
            }
            else if (Data is CVariant v)
            {
                data = v.Value.NotNull();
            }
            else if (Data is TweakDBID tdb && _propertiesLoaded)
            {
                var flat = TweakDBService.GetFlat(tdb);
                if (flat is not null)
                {
                    data = flat;
                }
                else
                {
                    var record = TweakDBService.GetRecord(tdb);
                    if (record is not null)
                    {
                        data = record;
                    }
                }
            }
            else if (Data is DataBuffer db && db.Buffer.Data is IRedType irt)
            {
                data = irt;
            }

            //_resolvedDataCache = data;
            //this.RaisePropertyChanged("ResolvedData");
            //}

            //return _resolvedDataCache.NotNull();
            return data;
        }
    }

    public ChunkViewModel? Parent { get; set; }

    public string Name
    {
        get
        {
            if (IsInArray && NodeIdxInParent > -1)
            {
                return NodeIdxInParent.ToString();
            }

            // TODO: This is obsolete with NodeIdxInParent
            if (IsInArray && Parent is not null)
            {
                return Parent.GetIndexOf(this).ToString().NotNull();
            }

            if (Data is IBrowsableType ibt)
            {
                return ibt.GetBrowsableName();
            }

            //else if (Data is RedDummy dummy)
            //{
            //    return nameof(RedDummy);
            //}
            return PropertyName;
        }
    }

    // Used by RedTreeView.xaml
    public int Level => Parent == null ? 0 : Parent.Level + 1;

    // Used by RedEditorTemplateSelector
    public int DetailsLevel => IsSelected || Parent == null ? 0 : Parent.DetailsLevel + 1;

    public Type PropertyType
    {
        get
        {
            var type = Data?.GetType() ?? typeof(RedDummy);
            if (Parent is null)
            {
                return type;
            }

            //var parent = Parent.Data;
            var parentType = Parent.ResolvedPropertyType;
            // handles aren't the true parent type of these props, so need to get that
            //if (Parent.Data is IRedBaseHandle handle && handle is not null)
            //{
            //    parent = handle.GetValue();
            //    parentType = handle.GetValue().GetType();
            //}
            if ((GetPropertyByRedName(parentType, PropertyName) ?? null) is not ExtendedPropertyInfo propInfo)
            {
                return type;
            }

            if (type == typeof(RedDummy) || type == propInfo.Type)
            {
                _flags = propInfo.Flags;
                _displayAsEnumType = propInfo.DisplayEnumType;
                type = propInfo.Type;
            }

            return type;
        }
    }

    public Type? ResolvedPropertyType
    {
        get
        {
            switch (Data)
            {
                case IRedBaseHandle handle:
                    return handle.GetValue()?.GetType() ?? handle.InnerType;
                case CVariant v:
                    return v.Value?.GetType() ?? null;
                case TweakDBID tdb when TweakDBService.TryGetType(tdb, out var type):
                    return type;
                case ITweakXLItem iti when TweakDBService.TryGetType(iti.ID, out var type):
                    return type;
                case IRedString str:
                {
                    var s = str.GetString();
                    if (s is not null && s.StartsWith("LocKey#") && ulong.TryParse(s[7..], out var _))
                    {
                        return typeof(localizationPersistenceOnScreenEntry);
                    }

                    break;
                }
                case DataBuffer { Data: not null } db:
                    return db.Data.GetType();
                case SharedDataBuffer { Data: not null } sdb:
                    return sdb.Data.GetType();
                case SerializationDeferredDataBuffer { Data: not null } sddb:
                    return sddb.Data.GetType();
                case gamedataLocKeyWrapper:
                    return typeof(localizationPersistenceOnScreenEntry);
            }

            //if (Data is IBrowsableType ibt && ibt.GetBrowsableType() is var browsableType && browsableType is not null)
            //{
            //    return browsableType;
            //}
            return PropertyType;
        }
    }

    public Flags? Flags => _flags?.Clone();

    // Used for properties that are stored as integer-types but represent enum data
    // Defined with the DisplayAsEnum attribute
    public Type? DisplayAsEnumType => _displayAsEnumType;

    // Display CUInt64 values marked with DisplayAsResourcePath as depot paths.
    public bool DisplayAsResourcePath =>
        Data is CUInt64 &&
        (Parent is { Data: IRedArray } array ? array : this).GetDeclaringPropertyInfo()?.DisplayAsResourcePath == true;

    /// <summary>Gets the metadata for the property represented by this node.</summary>
    private ExtendedPropertyInfo? GetDeclaringPropertyInfo()
    {
        if (Parent is null)
        {
            return null;
        }

        var parentType = Parent.ResolvedPropertyType;
        return GetPropertyByRedName(parentType, PropertyName);
    }

    /// <summary>Formats a depot path for display.</summary>
    private string GetDepotPathValue(ResourcePath depotPath)
    {
        if (depotPath.IsResolvable)
        {
            return depotPath.GetResolvedText().NotNull();
        }

        return depotPath == ResourcePath.Empty
            ? "null"
            : $"{(ulong)depotPath}{_hashService.GetGuessedExtension(depotPath)}";
    }

    public string Type
    {
        get
        {
            try
            {
                var redName = GetRedTypeFromCSType(PropertyType, Flags);
                return redName != "" ? redName : PropertyType.Name;
            }
            catch (Exception ex)
            {
                _loggerService.Error(
                    $"Redtype could not be determined for {Name} with C# type: {PropertyType.Name}. Exception: {ex.Message}.");

                return PropertyType.Name;
            }
        }
    }

    public string ResolvedType
    {
        get
        {
            if (ResolvedPropertyType is null)
            {
                return "";
            }

            var baseResolvedType = GetTypeRedName(ResolvedPropertyType) ?? ResolvedPropertyType.Name;

            // Special case for scnQuestNode to show the quest node type in the resolved type
            if (Data is IRedBaseHandle handle && handle.GetValue() is scnQuestNode questNode)
            {
                if (questNode.QuestNode?.Chunk != null)
                {
                    var questNodeType = NodeProperties.GetNameFromClass(questNode.QuestNode.Chunk);

                    // Show the condition type for pause condition nodes
                    if (questNode.QuestNode.Chunk is questPauseConditionNodeDefinition pauseCondition)
                    {
                        if (pauseCondition.Condition?.Chunk != null)
                        {
                            var conditionType = NodeProperties.GetNameFromClass(pauseCondition.Condition.Chunk);

                            return $"scnQuestNode → {questNodeType} → {conditionType}";
                        }

                        return $"scnQuestNode → {questNodeType} → <No Condition>";
                    }

                    return $"scnQuestNode → {questNodeType}";
                }

                return "scnQuestNode → <No Quest Node>";
            }

            return baseResolvedType;
        }
    }

    // Controls if value text is being displayed or not
    public bool TypesDiffer => PropertyType != ResolvedPropertyType;

    public bool IsInArray => Parent is not null && Parent.IsArray;

    // Used in view for conditional colouring
    public bool DisplayAsArrayItem => IsInArray && Name != DisplayName;

    // Used in view for muting scene event descriptors
    public bool ShouldMuteDescriptor => ResolvedData is scnSceneEvent;

    // Used in view
    public bool ShowScrollToMaterial => ResolvedData is CMeshMaterialEntry ||
                                        (ResolvedData is CName && Parent?.Name == "chunkMaterials");

    // Used in view
    public bool HasValue => !IsValueExtrapolated &&
                            ((ResolvedData is TweakDBID tweakDbId && tweakDbId != TweakDBID.Empty) ||
                             (!string.IsNullOrEmpty(Value) && Value!.ToLower() != "none"));

    public bool IsArray => PropertyType.IsAssignableTo(typeof(IRedArray)) ||
                           (ResolvedPropertyType is not null && (
                               ResolvedPropertyType.IsAssignableTo(typeof(IList))
                               || ResolvedPropertyType.IsAssignableTo(typeof(CR2WList))
                               || ResolvedPropertyType.IsAssignableTo(typeof(RedPackage))));

    public bool IsCurve => (ResolvedPropertyType is not null &&
                            ResolvedPropertyType.IsAssignableTo(typeof(IRedLegacySingleChannelCurve)));


    public int PropertyCount
    {
        get
        {
            if (_propertyCountCache != -1)
            {
                return _propertyCountCache;
            }

            var count = 0;
            if (ResolvedData is IRedArray ary)
            {
                count += ary.Count;
            }
            else if (ResolvedData is IRedRef)
            {
                // ignore
            }
            else if (ResolvedData is CKeyValuePair)
            {
                count += 2;
            }
            //else if (ResolvedData is inkWidgetReference)
            //{
            //    count += 1; // TODO
            //}
            else if (Data is TweakDBID tdb)
            {
                // not actual
                if (TweakDBService.Exists(tdb))
                {
                    count += 1;
                }
            }
            else if (Data is LocalizationString)
            {
                // ignore
            }
            else if (ResolvedData is IRedString str)
            {
                var s = str.GetString();
                if (s is not null && s.StartsWith("LocKey#") && ulong.TryParse(s[7..], out var locKey))
                {
                    // not actual
                    count += 1;
                }
            }
            else if (ResolvedData is gamedataLocKeyWrapper locKey)
            {
                // not actual
                count += 1;
            }
            else if (ResolvedData is RedBaseClass redClass)
            {
                var pis = GetTypeInfo(redClass).PropertyInfos;
                count += pis.Count;

                var dps = redClass.GetDynamicPropertyNames();
                count += dps.Count;
            }
            else if (ResolvedData is SerializationDeferredDataBuffer sddb)
            {
                if (sddb.Data is RedPackage p4)
                {
                    count += p4.Chunks.Count;
                }
                else if (sddb.Data is not null)
                {
                    count += sddb.Data.GetType().GetProperties(s_defaultLookup).Count();
                }
            }
            else if (ResolvedData is SharedDataBuffer sdb)
            {
                if (sdb.Data is RedPackage p42)
                {
                    count += p42.Chunks.Count;
                }

                if (sdb.Data is not null)
                {
                    count += 1; // needs refinement?
                }
            }
            else if (ResolvedData is DataBuffer db)
            {
                if (db.Data is RedPackage p43)
                {
                    count += p43.Chunks.Count;
                }
                else if (db.Data is CR2WList cl)
                {
                    count += cl.Files.Count;
                }
                else if (db.Data is IList list)
                {
                    count += list.Count;
                }
                else if (db.Data is not null)
                {
                    count += 1; // needs refinement?
                }
            }
            else if (ResolvedData is not null)
            {
                if (Data is IBrowsableDictionary ibd)
                {
                    var pns = ibd.GetPropertyNames();
                    count += pns.Count();
                }
                else if (Data is IList list)
                {
                    count += list.Count;
                }
                else if (Data is Dictionary<string, object> dict)
                {
                    count += dict.Count;
                }
                else if (Data is not null)
                {
                    var pis = Data.GetType().GetProperties(s_defaultLookup);
                    count += pis.Length;
                }

                if (Data is worldCompiledNodeInstanceSetupInfo)
                {
                    count += 1;
                }
            }

            _propertyCountCache = count;
            //this.RaisePropertyChanged("PropertyCount");

            return _propertyCountCache;
        }
        set
        {
            _propertyCountCache = -1;
            OnPropertyChanged(nameof(PropertyCount));
        }
    }


    public string XPath
    {
        get
        {
            if (Parent == null)
            {
                return "root";
            }

            if (IsInArray)
            {
                return $"{Parent.XPath}[{Name}]";
            }

            if (Name != "")
            {
                return $"{Parent.XPath}.{Name}";
            }

            return Parent.XPath;
        }
    }

    public string Extension
    {
        get
        {
            if (DisplayAsResourcePath)
            {
                return "FileSymlinkFile";
            }

            if (PropertyType.IsAssignableTo(typeof(IRedInteger)))
            {
                return "SymbolNumeric";
            }

            if (PropertyType.IsAssignableTo(typeof(IRedString)))
            {
                return "SymbolString";
            }

            return PropertyType.IsAssignableTo(typeof(IRedArray))
                ? "SymbolArray"
                : PropertyType.IsAssignableTo(typeof(IRedEnum))
                    ? "SymbolEnum"
                    : PropertyType.IsAssignableTo(typeof(IRedRef))
                        ? "FileSymlinkFile"
                        : PropertyType.IsAssignableTo(typeof(IRedBitField))
                            ? "SymbolEnum"
                            : PropertyType.IsAssignableTo(typeof(CBool))
                                ? "SymbolBoolean"
                                : PropertyType.IsAssignableTo(typeof(IRedBaseHandle))
                                    ? "References"
                                    : PropertyType.IsAssignableTo(typeof(DataBuffer)) ||
                                      PropertyType.IsAssignableTo(typeof(SerializationDeferredDataBuffer))
                                        ? "GroupByRefType"
                                        : PropertyType.IsAssignableTo(typeof(CResourceAsyncReference<>)) ||
                                          PropertyType.IsAssignableTo(typeof(CResourceReference<>))
                                            ? "RepoPull"
                                            : PropertyType.IsAssignableTo(typeof(TweakDBID))
                                                ? "DebugBreakpointConditionalUnverified"
                                                : PropertyType.IsAssignableTo(typeof(IRedPrimitive))
                                                    ? "DebugBreakpointDataUnverified"
                                                    : PropertyType.IsAssignableTo(typeof(WorldTransform))
                                                        ? "Compass"
                                                        : PropertyType.IsAssignableTo(typeof(WorldPosition))
                                                            ? "Move"
                                                            : PropertyType.IsAssignableTo(typeof(Quaternion))
                                                                ? "IssueReopened"
                                                                : PropertyType.IsAssignableTo(typeof(CColor))
                                                                    ? "SymbolColor"
                                                                    : "SymbolClass";
        }
    }

    public IRedType? ParentData => Parent?.Data switch
    {
        IRedBaseHandle handle => handle.GetValue(),
        CVariant cVariant => cVariant.Value,
        _ => Parent?.Data
    };

    #endregion Properties

    public ChunkViewModel? GetPropertyChild(params string[] propertyNames)
    {
        if (propertyNames.Length == 0)
        {
            return this;
        }

        CalculateProperties();

        if (TVProperties.FirstOrDefault(prop => propertyNames[0].Equals(prop.Name, StringComparison.OrdinalIgnoreCase))
            is not ChunkViewModel cvm)
        {
            return null;
        }

        return cvm.GetPropertyChild(propertyNames.Skip(1).ToArray());
    }

    public static bool IsHandle(IRedType? irb, bool weakHandleOnly = false)
    {
        var propertyType = irb?.GetType();
        if (propertyType?.IsAssignableTo(typeof(IRedBaseHandle)) != true)
        {
            return false;
        }

        var gt = propertyType.GetGenericTypeDefinition();
        if (weakHandleOnly)
        {
            return gt == typeof(CWeakHandle<>);
        }

        return gt == typeof(CWeakHandle<>) || gt == typeof(CHandle<>);
    }

    private void ReindexChildren()
    {
        if (!IsArray)
        {
            return;
        }

        for (var i = 0; i < Properties.Count; i++)
        {
            Properties[i].NodeIdxInParent = i;
            Properties[i].CalculateDisplayName();

            // Lightweight fix: renumber remaining children and notify once
            if (Data is IRedArray)
            {
                Properties[i].PropertyName = $"{i}";
            }
        }


        if (Name != "materialEntries")
        {
            return;
        }

        Parent?.GetPropertyChild("localMaterialBuffer")?.GetPropertyChild("materials")?.RecalculateProperties();
    }

    #region methods

    private string? GetNodeName(CWeakHandle<animAnimNode_Base>? linkNode)
    {
        if (linkNode is null)
        {
            return null;
        }

        if (linkNode.GetValue() is not null && linkNode.GetValue()?.GetType() is { Name: not null } t)
        {
            return t.Name.Split("_").LastOrDefault();
        }

        if (linkNode.InnerType is { Name: not null })
        {
            return linkNode.InnerType.Name?.Split("_").LastOrDefault();
        }

        return null;
    }

    /// <summary>
    /// Names of properties to initialize, even if they are handles
    /// </summary>
    private static List<string> s_InitializeAnyway =
    [
        "appearances", "externalMaterials"
    ];

    public void ForceLoadPropertiesRecursive()
    {
        if (IsHandle(Data, true) && !s_InitializeAnyway.Contains(Parent?.Name ?? ""))
        {
            return;
        }

        if (Properties.Count == 0 || Data is RedDummy)
        {
            CalculateProperties();
        }

        foreach (var child in Properties)
        {
            child.ForceLoadPropertiesRecursive();
        }
    }

    public void CalculateProperties()
    {
        if (_propertiesLoaded)
        {
            return;
        }

        try
        {
            CalculateDisplayName();
        }
        catch (Exception ex)
        {
            _loggerService?.Error($"Failed to calculate display name: {ex.Message}");
        }

        _propertiesLoaded = true;

        try
        {
            OnPropertyChanged(nameof(ResolvedData));
        }
        catch (Exception ex)
        {
            _loggerService?.Error($"Failed to notify ResolvedData changed: {ex.Message}");
        }

        try
        {
            Properties.Clear();
        }
        catch (Exception ex)
        {
            _loggerService?.Error($"Failed to clear properties: {ex.Message}");
            return; // If we can't clear properties, we can't continue
        }

        // Let SFTreeView clear its items first else the ScrollBar calculations are of...
        // Can't use NotificationSubscriptionMode.CollectionChanged neither since SF never attaches to the event...
        // TVProperties also doesn't need to be Observable but doesn't matter really...
        try
        {
            OnPropertyChanged(nameof(TVProperties));
        }
        catch (Exception ex)
        {
            _loggerService?.Error($"Failed to notify TVProperties changed: {ex.Message}");
        }

        var isreadonly = IsReadOnly;
        if (Parent is not null)
        {
            isreadonly = Parent.IsReadOnly;
        }

        var obj = Data;

        // Check for required services
        if (_chunkViewmodelFactory == null)
        {
            _loggerService?.Error("ChunkViewmodelFactory is null, cannot calculate properties");
            return;
        }

        if (_appViewModel == null)
        {
            _loggerService?.Error("AppViewModel is null, cannot calculate properties");
            return;
        }

        switch (obj)
        {
            case IRedRef:
                // ignore
                return;
            case IRedBaseHandle handle:
                obj = handle.GetValue();
                break;
            case CVariant v:
                obj = v.Value;
                break;
            case TweakDBID tdb:
            {
                obj = TweakDBService.GetFlat(tdb);
                if (obj is not null)
                {
                    Properties.Add(_chunkViewmodelFactory.ChunkViewModel(obj, nameof(TweakDBID), _appViewModel,
                        this, true));
                    OnPropertyChanged(nameof(TVProperties));
                    return;
                }

                obj = TweakDBService.GetRecord(tdb);
                if (obj is null)
                {
                    return;
                }

                isreadonly = true;
                break;
            }
            case IRedString str:
            {
                var s = str.GetString();
                if (s is not null && s.StartsWith("LocKey#") && ulong.TryParse(s[7..], out var locKey))
                {
                    obj = _locKeyService.GetEntry(locKey);
                    isreadonly = true;
                }

                break;
            }
            case gamedataLocKeyWrapper locKey:
                obj = _locKeyService.GetEntry(locKey);
                isreadonly = true;
                break;
            default:
                break;
        }

        switch (obj)
        {
            case IRedArray ary:
            {
                for (var i = 0; i < PropertyCount; i++)
                {
                    if (ary[i] is not IRedType t)
                    {
                        continue;
                    }

                    Properties.Add(_chunkViewmodelFactory.ChunkViewModel(
                        t, i.ToString(), _appViewModel, this, isreadonly
                    ));
                }

                break;
            }
            case CKeyValuePair kvp:
            {
                for (var i = 0; i < PropertyCount; i++)
                {
                    var name = i == 0 ? "Key" : "Value";
                    var data = i == 0 ? kvp.Key : kvp.Value;
                    Properties.Add(_chunkViewmodelFactory.ChunkViewModel(
                        data, name, _appViewModel, this, isreadonly
                    ));
                }

                break;
            }
            case RedBaseClass redClass:
            {
                var pis = GetTypeInfo(redClass).PropertyInfos
                    .Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.Ordinal));

                var dps = redClass.GetDynamicPropertyNames();
                dps.Sort();

                foreach (var propertyInfo in pis)
                {
                    if (s_hiddenProperties.Contains(obj.GetType().Name + "." + propertyInfo.RedName))
                    {
                        continue;
                    }

                    var name = !string.IsNullOrEmpty(propertyInfo.RedName) ? propertyInfo.RedName : propertyInfo.Name;
                    ArgumentNullException.ThrowIfNull(name);

                    var t = redClass.GetProperty(name) ?? new RedDummy();

                    try
                    {
                        var childViewModel = _chunkViewmodelFactory.ChunkViewModel(t, propertyInfo.RedName.NotNull(),
                            _appViewModel,
                            this, isreadonly);
                        if (childViewModel != null)
                        {
                            Properties.Add(childViewModel);
                        }
                    }
                    catch (Exception ex)
                    {
                        _loggerService?.Error(
                            $"Failed to create child ChunkViewModel for property {propertyInfo.RedName}: {ex.Message}");
                    }
                }

                foreach (var dp in dps)
                {
                    try
                    {
                        ArgumentNullException.ThrowIfNull(dp);
                        var dynamicProperty = redClass.GetProperty(dp);
                        if (dynamicProperty != null)
                        {
                            var childViewModel = _chunkViewmodelFactory.ChunkViewModel(dynamicProperty, dp,
                                _appViewModel,
                                this, isreadonly);
                            if (childViewModel != null)
                            {
                                Properties.Add(childViewModel);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _loggerService?.Error(
                            $"Failed to create child ChunkViewModel for dynamic property {dp}: {ex.Message}");
                    }
                }

                if (Data is worldCompiledNodeInstanceSetupInfo sst && Tab is { } dvm &&
                    dvm.Chunks[0].Data is worldStreamingSector wss &&
                    (int)(ulong)sst.NodeIdx < wss.Nodes.Count)
                {
                    try
                    {
                        var nodeChunk = _chunkViewmodelFactory.ChunkViewModel(
                            wss.Nodes[(int)(ulong)sst.NodeIdx].NotNull(), "Node",
                            _appViewModel,
                            this, isreadonly);
                        nodeChunk.CalculateProperties();
                        Properties.Add(nodeChunk);
                    }
                    catch (Exception ex) { _loggerService?.Error(ex); }
                }

                break;
            }
            case SerializationDeferredDataBuffer { Data: RedPackage p4 }:
            {
                for (var i = 0; i < PropertyCount; i++)
                {
                    Properties.Add(_chunkViewmodelFactory.ChunkViewModel(p4.Chunks[i], nameof(RedPackage),
                        _appViewModel,
                        this, isreadonly));
                }

                break;
            }
            case SerializationDeferredDataBuffer sddb:
            {
                if (sddb.Data is not null)
                {
                    var pis = sddb.Data.GetType().GetProperties(s_defaultLookup);
                    foreach (var pi in pis)
                    {
                        var value = pi.GetValue(sddb.Data);
                        if (value is IRedType irt)
                        {
                            Properties.Add(_chunkViewmodelFactory.ChunkViewModel(irt, pi.Name, _appViewModel, this,
                                isreadonly));
                        }
                    }
                }

                break;
            }
            case SharedDataBuffer { Data: RedPackage p42 }:
            {
                for (var i = 0; i < PropertyCount; i++)
                {
                    Properties.Add(_chunkViewmodelFactory.ChunkViewModel(p42.Chunks[i], i.ToString(), _appViewModel,
                        this, isreadonly));
                }

                break;
            }
            case SharedDataBuffer { Data: IParseableBuffer ipb }:
            {
                Properties.Add(_chunkViewmodelFactory.ChunkViewModel(ipb.Data.NotNull(), ipb.Data.GetType().Name,
                    _appViewModel,
                    this, isreadonly));
                break;
            }
            case DataBuffer { Data: RedPackage p43 }:
            {
                for (var i = 0; i < PropertyCount; i++)
                {
                    Properties.Add(_chunkViewmodelFactory.ChunkViewModel(p43.Chunks[i], i.ToString(), _appViewModel,
                        this, isreadonly));
                }

                break;
            }
            case DataBuffer { Data: CR2WList cl }:
            {
                for (var i = 0; i < PropertyCount; i++)
                {
                    Properties.Add(_chunkViewmodelFactory.ChunkViewModel(cl.Files[i].RootChunk, i.ToString(),
                        _appViewModel, this, isreadonly));
                }

                break;
            }
            case DataBuffer { Data: IList list }:
            {
                foreach (var thing in list.OfType<IRedType>())
                {
                    var child = _chunkViewmodelFactory.ChunkViewModel(thing, Properties.Count.ToString(), _appViewModel,
                        this, isreadonly);
                    Properties.Add(child);
                }

                break;
            }
            case DataBuffer { Data: null }:
                break;
            case DataBuffer db:
            {
                var pis = db.Data.GetType().GetProperties(s_defaultLookup);
                foreach (var pi in pis)
                {
                    var value = pi.GetValue(db.Data);
                    if (value is IRedType irt)
                    {
                        Properties.Add(
                            _chunkViewmodelFactory.ChunkViewModel(irt, pi.Name, _appViewModel, this, isreadonly));
                    }
                }

                break;
            }
            // fallback for non-RTTI data
            default:
            {
                switch (Data)
                {
                    case IBrowsableDictionary ibd:
                    {
                        var pns = ibd.GetPropertyNames();
                        foreach (var name in pns)
                        {
                            if (ibd.GetPropertyValue(name) is IRedType t)
                            {
                                Properties.Add(_chunkViewmodelFactory.ChunkViewModel(t, name, _appViewModel,
                                    this,
                                    isreadonly));
                            }
                        }

                        break;
                    }
                    case IList list:
                    {
                        foreach (var thing in list)
                        {
                            Properties.Add(_chunkViewmodelFactory.ChunkViewModel((IRedType)thing, "Element",
                                _appViewModel,
                                this, isreadonly));
                        }

                        break;
                    }
                    case Dictionary<string, object> dict:
                    {
                        foreach (var (name, thing) in dict)
                        {
                            Properties.Add(_chunkViewmodelFactory.ChunkViewModel((IRedType)thing, name, _appViewModel,
                                this, isreadonly));
                        }

                        break;
                    }
                    default:
                    {
                        var pis = Data.GetType().GetProperties(s_defaultLookup);
                        foreach (var pi in pis)
                        {
                            try
                            {
                                var value = Data is not null ? pi.GetValue(Data) : null;
                                if (value is IRedType irt)
                                {
                                    var childViewModel = _chunkViewmodelFactory.ChunkViewModel(irt, pi.Name,
                                        _appViewModel,
                                        this, isreadonly);
                                    if (childViewModel != null)
                                    {
                                        Properties.Add(childViewModel);
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                _loggerService?.Error(
                                    $"Failed to create child ChunkViewModel for property {pi.Name}: {ex.Message}");
                            }
                        }

                        break;
                    }
                }

                break;
            }
        }

        try
        {
            OnPropertyChanged(nameof(TVProperties));
        }
        catch (Exception ex)
        {
            _loggerService?.Error($"Failed to notify TVProperties changed at end of CalculateProperties: {ex.Message}");
        }
    }

    private void CalculateIsDefault()
    {
        IsDefault = Data is RedDummy;

        if (!IsDefault && Parent is not null && Data is not RedDummy &&
            GetPropertyByRedName(Parent.ResolvedPropertyType, PropertyName) is { } epi)
        {
            IsDefault = epi.IsDefault(ResolvedData);
        }

        IsDefault = IsDefault || ResolvedData switch
        {
            entSkinnedMeshComponent skinnedMeshComponent => string.IsNullOrEmpty(skinnedMeshComponent.Mesh.DepotPath
                                                                .GetResolvedText()) ||
                                                            skinnedMeshComponent.ChunkMask == 0,
            entMeshComponent meshComponent => string.IsNullOrEmpty(meshComponent.Mesh.DepotPath.GetResolvedText()) ||
                                              meshComponent.ChunkMask == 0,
            Multilayer_Layer layer => ((float)layer.Opacity) == 0.0,
            meshMeshAppearance app => app.ChunkMaterials.Count == 0,
            _ => IsDefault
        };
    }

    // TODO: This is obsolete with NodeIdxInParent - isn't it?

    /// <summary>
    /// Will return a ChunkViewModel if the node is an array and the index is valid
    /// </summary>
    /// <param name="index">numeric index of target node</param>
    /// <returns>ChunkViewModel or null</returns>
    public int GetIndexOf(ChunkViewModel child)
    {
        if (child.NodeIdxInParent > -1)
        {
            return child.NodeIdxInParent;
        }

        // It should never come to this now, should it?
        for (var i = 0; i < Properties.Count; i++)
        {
            if (ReferenceEquals(Properties[i], child))
            {
                child.NodeIdxInParent = i;
                return i;
            }
        }

        return -1;
    }

    public ChunkViewModel? GetChildNode(int index)
    {
        if (!IsArray)
        {
            return null;
        }

        if (Properties is not ObservableCollectionExtended<ChunkViewModel> children)
        {
            return null;
        }

        if (Properties.Count == 0)
        {
            CalculateProperties();
        }

        if (index >= children.Count)
        {
            return null;
        }

        return children[index];
    }

    public void RecalculateProperties(IRedType selectChild)
    {
        RecalculateProperties();

        if (!IsExpanded ||
            Properties.FirstOrDefault(p =>
                    p.Data is not RedDummy && p.Data.GetHashCode() == selectChild.GetHashCode()) is not
                ChunkViewModel prop)
        {
            return;
        }

        if (Tab is RDTDataViewModel dvm)
        {
            dvm.SelectedChunk = prop;
        }
    }

    public void RecalculateProperties()
    {
        PropertyCount = -1;
        // might not be needed
        _propertiesLoaded = false;
        var isExpanded = IsExpanded;

        CalculateProperties();
        CalculateDescriptor();
        CalculateValue();
        CalculateIsDefault();

        if (IsArray)
        {
            ReindexChildren();
        }

        OnPropertyChanged(nameof(Data));

        if (IsSelected)
        {
            RefreshContextMenuFlags();
        }
    }

    public IList<ReferenceSocket> Inputs
    {
        get => new List<ReferenceSocket>(new ReferenceSocket[] { Socket.NotNull() });
        set
        {
        }
    }


    //public ICommand OpenSelfCommand { get; private set; }
    //private bool CanOpenSelf() => RelativePath != CName.Empty && _tab == null;
    //private void ExecuteOpenSelf() => Locator.Current.GetService<AppViewModel>().NotNull().OpenFileFromDepotPath(RelativePath);

    public ChunkViewModel GetRootModel()
    {
        var result = this;
        while (result.Parent != null)
        {
            result = result.Parent;
        }

        return result;
    }

    /// <summary>
    /// Used to save expansion states. No need to calculate properties - anything not calculated is not expanded.
    /// </summary>
    /// <returns></returns>
    public IEnumerable<ChunkViewModel> GetAllProperties()
    {
        foreach (var property in Properties.ToList())
        {
            yield return property;

            foreach (var childProperty in property.GetAllProperties())
            {
                yield return childProperty;
            }
        }
    }

    public void NotifyChain(string property)
    {
        OnPropertyChanged(property);
        Parent?.NotifyChain(property);
    }

    public bool MightHaveChildren() => HasChildren() || IsArray;

    public bool HasChildren() => PropertyCount > 0;


    #endregion
}
