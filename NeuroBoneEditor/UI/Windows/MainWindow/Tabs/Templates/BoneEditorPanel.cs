using Dalamud.Plugin.Services;
using Dalamud.Plugin;
using NeuroBoneEditor.Features;
using NeuroBoneEditor.Armatures.Data;
using NeuroBoneEditor.Configuration.Data;
using NeuroBoneEditor.Core.Data;
using NeuroBoneEditor.Core.Helpers;
using NeuroBoneEditor.Game.Services;
using NeuroBoneEditor.GameData.Extensions;
using NeuroBoneEditor.Templates;
using NeuroBoneEditor.Templates.Data;
using NeuroBoneEditor.UI.Windows.Controls;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace NeuroBoneEditor.UI.Windows.MainWindow.Tabs.Templates;

/// <summary>The bone editor. The class is cut in files: this one starts and stops it, the others have the part they are named after.</summary>
public partial class BoneEditorPanel
{
    private static readonly Vector4 AxisXHeaderColor = new(0.80f, 0.28f, 0.28f, 0.32f);
    private static readonly Vector4 AxisYHeaderColor = new(0.35f, 0.72f, 0.35f, 0.28f);
    private static readonly Vector4 AxisZHeaderColor = new(0.32f, 0.52f, 0.95f, 0.34f);

    private static readonly Vector4 AxisXCellColor = new(0.80f, 0.28f, 0.28f, 0.03f);
    private static readonly Vector4 AxisYCellColor = new(0.35f, 0.72f, 0.35f, 0.03f);
    private static readonly Vector4 AxisZCellColor = new(0.32f, 0.52f, 0.95f, 0.03f);
    private static readonly Vector4 AxisXEditedCellColor = new(0.80f, 0.28f, 0.28f, 0.18f);
    private static readonly Vector4 AxisYEditedCellColor = new(0.35f, 0.72f, 0.35f, 0.16f);
    private static readonly Vector4 AxisZEditedCellColor = new(0.32f, 0.52f, 0.95f, 0.18f);

    //private readonly TemplateFileSystemSelector _templateFileSystemSelector;
    private readonly TemplateFileSystem _fileSystem;
    private readonly TemplateEditorManager _editorManager;
    private readonly PluginConfiguration _configuration;
    private readonly GameObjectService _gameObjectService;
    private readonly ActorAssignmentUi _actorAssignmentUi;
    private readonly PopupSystem _popupSystem;
    private readonly Logger _logger;
    private readonly BulletproofHighlightManager _highlightManager;

    private BoneAttribute _editingAttribute;
    private int _precision;

    private bool _isShowLiveBones;
    private bool _isMirrorModeEnabled;

    private Dictionary<BoneData.BoneFamily, bool> _groupExpandedState = new();

    private bool _openSavePopup;

    private bool _isUnlocked = false;

    private string _boneSearch = string.Empty;

    private float _propagateButtonXPos = 0;
    private float _parentRowScreenPosY = 0;

    // favorite bone stuff
    private HashSet<string> _favoriteBones;

    private string? _pendingClipboardText;
    private string? _pendingImportText;
    public bool HasChanges => _editorManager.HasChanges;
    public bool IsEditorActive => _editorManager.IsEditorActive;
    public bool IsEditorPaused => _editorManager.IsEditorPaused;
    public bool IsCharacterFound => _editorManager.IsCharacterFound;

    public BoneEditorPanel(
        // TemplateFileSystemSelector templateFileSystemSelector,
        TemplateFileSystem fileSystem,
        TemplateEditorManager editorManager,
        PluginConfiguration configuration,
        GameObjectService gameObjectService,
        ActorAssignmentUi actorAssignmentUi,
        PopupSystem popupSystem,
        Logger logger,
        IObjectTable objectTable,
        IGameGui gameGui,
        IDalamudPluginInterface pi,
        IServiceProvider services,
        BodyColors bodyColors)
    {
        //   _templateFileSystemSelector = templateFileSystemSelector;
        _fileSystem = fileSystem;
        _editorManager = editorManager;
        _configuration = configuration;
        _gameObjectService = gameObjectService;
        _actorAssignmentUi = actorAssignmentUi;
        _popupSystem = popupSystem;
        _logger = logger;
        _modelPi = pi;
        _modelServices = services;
        _bodyColors = bodyColors;
        _highlightManager = new BulletproofHighlightManager(objectTable, gameGui, pi, m => _logger.Error(m), GetEditedCharacterAddress);

        _isShowLiveBones = configuration.EditorConfiguration.ShowLiveBones;
        _isMirrorModeEnabled = configuration.EditorConfiguration.BoneMirroringEnabled;
        _precision = configuration.EditorConfiguration.EditorValuesPrecision;
        _editingAttribute = configuration.EditorConfiguration.EditorMode;
        _favoriteBones = new HashSet<string>(_configuration.EditorConfiguration.FavoriteBones);
    }

    public bool EnableEditor(Template template)
    {
        if (_editorManager.EnableEditor(template))
        {
            //_editorManager.SetLimitLookupToOwned(_configuration.EditorConfiguration.LimitLookupToOwnedObjects);
            // Editing always starts on the live pose, whatever still pose was picked before.
            _viewPose = null;
            return true;
        }

        return false;
    }

    public bool DisableEditor()
    {
        if (!_editorManager.HasChanges)
            return _editorManager.DisableEditor();

        if (_editorManager.HasChanges && !IsEditorActive)
            throw new Exception("Invalid state in BoneEditorPanel: has changes but editor is not active");

        _openSavePopup = true;

        return false;
    }
}
