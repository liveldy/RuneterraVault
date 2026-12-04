using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using RuneterraVault.Core.LoL;
using SysVec3 = System.Numerics.Vector3;

namespace RuneterraVault.Modules.Lol.Controls;

public sealed record TextureChoice(string DisplayName, string FullPath);

public sealed record AnimationChoice(string DisplayName, string EntryPath);

public sealed class SubmeshDebugRow : INotifyPropertyChanged
{
    private bool _isVisible;
    private string _selectedTexturePath;

    public SubmeshDebugRow(
        string name,
        bool isVisible,
        bool isInitiallyHidden,
        bool isVfxHidden,
        int vertexCount,
        int triangleCount,
        string selectedTexturePath,
        IReadOnlyList<TextureChoice> availableTextures)
    {
        Name = name;
        _isVisible = isVisible;
        IsInitiallyHidden = isInitiallyHidden;
        IsVfxHidden = isVfxHidden;
        StatsText = isInitiallyHidden
            ? $"{vertexCount}V · {triangleCount}F · 默认隐藏"
            : (isVfxHidden ? $"{vertexCount}V · {triangleCount}F · VFX辅助" : $"{vertexCount}V · {triangleCount}F");
        _selectedTexturePath = selectedTexturePath;
        AvailableTextures = availableTextures;
    }

    public string Name { get; }
    public bool IsInitiallyHidden { get; }
    public bool IsVfxHidden { get; }
    public string StatsText { get; }
    public IReadOnlyList<TextureChoice> AvailableTextures { get; }

    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (_isVisible == value) return;
            _isVisible = value;
            OnPropertyChanged();
        }
    }

    public string SelectedTexturePath
    {
        get => _selectedTexturePath;
        set
        {
            if (_selectedTexturePath == value) return;
            _selectedTexturePath = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? prop = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

public partial class Model3DViewport : UserControl
{
    private DecodedModel? _currentModel;
    private DecodedTexture? _defaultTexture;
    private Dictionary<string, DecodedTexture> _submeshTextures = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _submeshTexturePaths = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _initialHidden = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _vfxHidden = new(StringComparer.OrdinalIgnoreCase);
    private RigSkeleton? _rig;
    private Func<string, DecodedTexture?>? _textureLoader;
    private Func<string, IAnimationEvaluator?>? _animationLoader;
    private IAnimationEvaluator? _currentAnim;
    private SkinnedPoseResult? _currentPose;

    private readonly Dictionary<string, Material> _materialCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MeshGeometry3D> _activeMeshes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _submeshNormalBias = new(StringComparer.OrdinalIgnoreCase);
    private readonly ObservableCollection<SubmeshDebugRow> _submeshRows = new();
    private readonly DispatcherTimer _animTimer;
    private readonly Stopwatch _frameClock = new();

    private readonly ScaleTransform3D _scaleTransform = new(1, 1, 1);
    private readonly AxisAngleRotation3D _yawRotation = new(new Vector3D(0, 1, 0), 0);
    private readonly Transform3DGroup _modelTransform = new();

    private bool _isPlaying;
    private float _animTime;
    private double _playbackSpeed = 1.0;
    private bool _suppressSliderEvent;
    private bool _suppressSelectionEvent;
    private bool _suppressSubmeshEvent;

    public Model3DViewport()
    {
        InitializeComponent();

        _modelTransform.Children.Add(_scaleTransform);
        _modelTransform.Children.Add(new RotateTransform3D(_yawRotation));
        ModelRoot.Transform = _modelTransform;
        WireframeLines.Transform = _modelTransform;
        BoneLines.Transform = _modelTransform;
        BoneJointPoints.Transform = _modelTransform;

        SubmeshListControl.ItemsSource = _submeshRows;

        _animTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _animTimer.Tick += AnimTimer_Tick;

        Unloaded += (_, _) => StopAnimation();
    }

    public void SetModel(DecodedModel? model, DecodedTexture? texture = null) =>
        SetSkinScene(model, texture);

    public void SetSkinScene(
        DecodedModel? model,
        DecodedTexture? defaultTexture = null,
        IReadOnlyDictionary<string, DecodedTexture>? submeshTextures = null,
        IReadOnlyDictionary<string, string>? submeshTexturePaths = null,
        IReadOnlySet<string>? initialHiddenSubmeshes = null,
        RigSkeleton? rig = null,
        IReadOnlyList<TextureChoice>? availableTextures = null,
        Func<string, DecodedTexture?>? textureLoader = null,
        IReadOnlyList<AnimationChoice>? animationChoices = null,
        Func<string, IAnimationEvaluator?>? animationLoader = null,
        IReadOnlySet<string>? vfxHiddenSubmeshes = null)
    {
        StopAnimation();
        _currentModel = model;
        _defaultTexture = defaultTexture;
        _submeshTextures = submeshTextures is not null
            ? new Dictionary<string, DecodedTexture>(submeshTextures, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, DecodedTexture>(StringComparer.OrdinalIgnoreCase);
        _submeshTexturePaths = submeshTexturePaths is not null
            ? new Dictionary<string, string>(submeshTexturePaths, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        _initialHidden = initialHiddenSubmeshes is not null
            ? new HashSet<string>(initialHiddenSubmeshes, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _vfxHidden = vfxHiddenSubmeshes is not null
            ? new HashSet<string>(vfxHiddenSubmeshes, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _rig = rig;
        _textureLoader = textureLoader;
        _animationLoader = animationLoader;
        _currentAnim = null;
        _currentPose = null;
        _animTime = 0f;
        _materialCache.Clear();
        _submeshNormalBias.Clear();
        StopAnimation();

        // Populate Submesh Debug Rows
        _suppressSubmeshEvent = true;
        try
        {
            _submeshRows.Clear();
            var texOptions = new List<TextureChoice> { new("（默认基础贴图）", "") };
            if (availableTextures is not null) texOptions.AddRange(availableTextures);

            if (model is not null)
            {
                bool showHiddenByDefault = ChkShowHiddenSubmeshes.IsChecked == true;
                bool showVfxByDefault = ChkShowVfxSubmeshes.IsChecked == true;
                foreach (var part in model.Parts)
                {
                    bool hidden = _initialHidden.Contains(part.Name);
                    bool vfxHidden = !hidden && _vfxHidden.Contains(part.Name);
                    _submeshTexturePaths.TryGetValue(part.Name, out var assignedTex);
                    if (!string.IsNullOrEmpty(assignedTex) && !texOptions.Any(x => string.Equals(x.FullPath, assignedTex, StringComparison.OrdinalIgnoreCase)))
                    {
                        var disp = assignedTex.StartsWith("wadhash://", StringComparison.OrdinalIgnoreCase)
                            ? assignedTex
                            : System.IO.Path.GetFileName(assignedTex);
                        texOptions.Add(new TextureChoice(disp, assignedTex));
                    }

                    bool vis = (!hidden || showHiddenByDefault) && (!vfxHidden || showVfxByDefault);
                    _submeshRows.Add(new SubmeshDebugRow(
                        part.Name,
                        isVisible: vis,
                        isInitiallyHidden: hidden,
                        isVfxHidden: vfxHidden,
                        part.VertexCount,
                        part.TriangleCount,
                        assignedTex ?? "",
                        texOptions));
                }
            }
            SubmeshHeaderText.Text = $"子网格 ({_submeshRows.Count})";
        }
        finally
        {
            _suppressSubmeshEvent = false;
        }

        // Populate Animations Bar and default to best idle animation
        int defaultAnimIdx = 0;
        _suppressSelectionEvent = true;
        try
        {
            var animList = new List<AnimationChoice> { new("绑定姿态 (Bind Pose)", "") };
            if (animationChoices is not null) animList.AddRange(animationChoices);
            AnimSelector.ItemsSource = animList;
            defaultAnimIdx = PickDefaultIdleIndex(animList);

            if (defaultAnimIdx > 0 && _rig is not null && _rig.Joints.Count > 0 && _animationLoader is not null)
            {
                _currentAnim = _animationLoader.Invoke(animList[defaultAnimIdx].EntryPath);
            }

            if (_currentAnim is not null)
            {
                AnimSelector.SelectedIndex = defaultAnimIdx;
                AnimTimelineSlider.Minimum = 0;
                AnimTimelineSlider.Maximum = Math.Max(0.05, _currentAnim.Duration);
                AnimTimelineSlider.Value = 0;
                AnimTimeText.Text = $"0.00 / {_currentAnim.Duration:F2}s";
            }
            else
            {
                AnimSelector.SelectedIndex = 0;
                AnimTimelineSlider.Minimum = 0;
                AnimTimelineSlider.Maximum = 1;
                AnimTimelineSlider.Value = 0;
                AnimTimeText.Text = "Bind Pose";
            }
            AnimationBar.Visibility = _rig is not null && _rig.Joints.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _suppressSelectionEvent = false;
        }

        // Reset transforms cleanly for new model, then build idle pose BEFORE refitting camera
        YawSlider.Value = 0;
        ScaleSlider.Value = 1.0;

        RebuildScene(refitCamera: true);

        if (_currentAnim is not null && _currentAnim.Duration > 0.01f)
        {
            _isPlaying = true;
            PlayPauseBtn.Content = "暂停";
            _frameClock.Restart();
            _animTimer.Start();
        }
    }

    private static int PickDefaultIdleIndex(IReadOnlyList<AnimationChoice> animList)
    {
        int fallbackIdle = 0;
        for (int i = 1; i < animList.Count; i++)
        {
            var n = animList[i].DisplayName.ToLowerInvariant();
            bool isTransitionOrDeath = n.Contains("death", StringComparison.Ordinal) ||
                                       n.Contains("toidle", StringComparison.Ordinal) ||
                                       n.Contains("to_idle", StringComparison.Ordinal) ||
                                       n.Contains("idlein", StringComparison.Ordinal) ||
                                       n.Contains("idleout", StringComparison.Ordinal);
            if ((n is "idle" or "idle1" or "idle01" or "idle_01" or "idle_base" or "idle1_base") ||
                (n.StartsWith("idle", StringComparison.Ordinal) && !isTransitionOrDeath))
            {
                return i;
            }
            if (fallbackIdle == 0 && n.Contains("idle", StringComparison.Ordinal) && !isTransitionOrDeath)
                fallbackIdle = i;
        }
        return fallbackIdle;
    }

    private void RebuildScene(bool refitCamera)
    {
        ModelRoot.Content = null;
        _activeMeshes.Clear();
        WireframeLines.Points.Clear();
        BoneLines.Points.Clear();
        BoneJointPoints.Points.Clear();

        if (_currentModel is null || _currentModel.Parts.Count == 0)
        {
            HudInfoText.Text = "尚未加载模型";
            return;
        }

        bool showMesh = ChkShowMesh.IsChecked != false;
        bool showSkeleton = ChkShowSkeleton.IsChecked == true;
        bool doubleSided = ChkDoubleSided.IsChecked != false;
        bool forceOpaque = ChkForceOpaqueAlpha.IsChecked == true;
        bool flipV = ChkFlipV.IsChecked == true;
        bool invertNormals = ChkInvertNormals.IsChecked == true;
        bool wireOverlay = ChkShowWireOverlay.IsChecked == true;
        string shadingMode = (ShadingModeCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "LitTextured";

        _currentPose = _rig is not null
            ? ModelService.EvaluateSkinPose(_currentModel, _rig, _currentAnim, _animTime)
            : new SkinnedPoseResult(_currentModel.Parts, Array.Empty<SysVec3>(), Array.Empty<(int, int)>());

        var visibleSet = _submeshRows.Where(r => r.IsVisible).Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (showMesh && shadingMode != "Wireframe")
        {
            var group = new Model3DGroup();
            var opaqueGeos = new List<GeometryModel3D>();
            var transparentGeos = new List<GeometryModel3D>();

            foreach (var part in _currentPose.Parts)
            {
                if (!visibleSet.Contains(part.Name) || part.VertexCount == 0 || part.Indices.Length == 0)
                    continue;

                var mat = ResolveSubmeshMaterial(part.Name, shadingMode, forceOpaque, out bool isAlphaOverlay);
                bool isFacialDecal = isAlphaOverlay && IsFacialOverlaySubmesh(part.Name);
                double bias = isFacialDecal
                    ? 0.18
                    : 0.0;
                _submeshNormalBias[part.Name] = bias;
                var mesh = BuildMeshGeometry(part, flipV, invertNormals, bias);
                _activeMeshes[part.Name] = mesh;

                var geo = new GeometryModel3D(mesh, mat)
                {
                    BackMaterial = (doubleSided && !isFacialDecal) ? mat : null
                };
                if (isAlphaOverlay)
                    transparentGeos.Add(geo);
                else
                    opaqueGeos.Add(geo);
            }
            foreach (var geo in opaqueGeos) group.Children.Add(geo);
            foreach (var geo in transparentGeos) group.Children.Add(geo);
            ModelRoot.Content = group;
        }

        if (wireOverlay || shadingMode == "Wireframe")
            UpdateWireframeVisual(_currentPose, visibleSet);

        if (showSkeleton && _rig is not null)
            UpdateSkeletonVisual(_currentPose);

        var hiddenCount = _submeshRows.Count(r => !r.IsVisible);
        var rigSummary = _rig is not null ? $" · {_rig.Joints.Count} 骨骼" : "";
        HudInfoText.Text = hiddenCount > 0
            ? $"{_currentModel.Summary}{rigSummary} · 隐藏 {hiddenCount}"
            : $"{_currentModel.Summary}{rigSummary}";

        if (refitCamera)
            ApplyCameraPreset(CameraPreset.ThreeQuarter);
    }

    private static MeshGeometry3D BuildMeshGeometry(ModelMeshPart part, bool flipV, bool invertNormals, double normalBias = 0.0)
    {
        var mesh = new MeshGeometry3D();
        int vc = part.VertexCount;
        bool hasNorms = part.Normals.Length == part.Positions.Length;

        var positions = new Point3DCollection(vc);
        for (int i = 0; i < vc; i++)
        {
            double px = part.Positions[i * 3];
            double py = part.Positions[i * 3 + 1];
            double pz = part.Positions[i * 3 + 2];
            if (normalBias != 0.0 && hasNorms)
            {
                double nx = part.Normals[i * 3];
                double ny = part.Normals[i * 3 + 1];
                double nz = part.Normals[i * 3 + 2];
                double nLen = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (nLen > 1e-4)
                {
                    px += nx / nLen * normalBias;
                    py += ny / nLen * normalBias;
                    pz += nz / nLen * normalBias;
                }
            }
            positions.Add(new Point3D(px, py, pz));
        }
        mesh.Positions = positions;

        var texCoords = new PointCollection(vc);
        for (int i = 0; i < vc; i++)
        {
            float u = part.TexCoords[i * 2];
            float v = part.TexCoords[i * 2 + 1];
            texCoords.Add(new Point(u, flipV ? 1.0 - v : v));
        }
        mesh.TextureCoordinates = texCoords;

        if (part.Normals.Length == part.Positions.Length)
        {
            var normals = new Vector3DCollection(vc);
            float sign = invertNormals ? -1f : 1f;
            for (int i = 0; i < vc; i++)
                normals.Add(new Vector3D(part.Normals[i * 3] * sign, part.Normals[i * 3 + 1] * sign, part.Normals[i * 3 + 2] * sign));
            mesh.Normals = normals;
        }

        var indices = new Int32Collection(part.Indices.Length);
        if (invertNormals)
        {
            for (int i = 0; i + 2 < part.Indices.Length; i += 3)
            {
                indices.Add(part.Indices[i]);
                indices.Add(part.Indices[i + 2]);
                indices.Add(part.Indices[i + 1]);
            }
        }
        else
        {
            foreach (int idx in part.Indices) indices.Add(idx);
        }
        mesh.TriangleIndices = indices;
        return mesh;
    }

    private void UpdateDeformedPoseOnly()
    {
        if (_currentModel is null || _rig is null) return;
        _currentPose = ModelService.EvaluateSkinPose(_currentModel, _rig, _currentAnim, _animTime);

        bool invertNormals = ChkInvertNormals.IsChecked == true;
        float sign = invertNormals ? -1f : 1f;

        foreach (var part in _currentPose.Parts)
        {
            if (!_activeMeshes.TryGetValue(part.Name, out var mesh)) continue;
            int vc = part.VertexCount;
            bool hasNorms = part.Normals.Length == part.Positions.Length;
            _submeshNormalBias.TryGetValue(part.Name, out double bias);

            var pos = new Point3DCollection(vc);
            for (int i = 0; i < vc; i++)
            {
                double px = part.Positions[i * 3];
                double py = part.Positions[i * 3 + 1];
                double pz = part.Positions[i * 3 + 2];
                if (bias != 0.0 && hasNorms)
                {
                    double nx = part.Normals[i * 3];
                    double ny = part.Normals[i * 3 + 1];
                    double nz = part.Normals[i * 3 + 2];
                    double nLen = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    if (nLen > 1e-4)
                    {
                        px += nx / nLen * bias;
                        py += ny / nLen * bias;
                        pz += nz / nLen * bias;
                    }
                }
                pos.Add(new Point3D(px, py, pz));
            }
            mesh.Positions = pos;

            if (hasNorms)
            {
                var norm = new Vector3DCollection(vc);
                for (int i = 0; i < vc; i++)
                    norm.Add(new Vector3D(part.Normals[i * 3] * sign, part.Normals[i * 3 + 1] * sign, part.Normals[i * 3 + 2] * sign));
                mesh.Normals = norm;
            }
        }

        if (ChkShowWireOverlay.IsChecked == true || ((ShadingModeCombo.SelectedItem as ComboBoxItem)?.Tag as string) == "Wireframe")
            UpdateWireframeVisual(_currentPose, _submeshRows.Where(r => r.IsVisible).Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase));

        if (ChkShowSkeleton.IsChecked == true)
            UpdateSkeletonVisual(_currentPose);
    }

    private Material ResolveSubmeshMaterial(string submeshName, string shadingMode, bool forceOpaque, out bool isAlphaOverlay)
    {
        isAlphaOverlay = false;
        if (shadingMode == "Clay")
        {
            return new MaterialGroup
            {
                Children =
                {
                    new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(186, 198, 214))),
                    new SpecularMaterial(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), 24)
                }
            };
        }

        DecodedTexture? tex = null;
        if (!_submeshTextures.TryGetValue(submeshName, out tex))
            tex = _defaultTexture;
        tex ??= _defaultTexture;

        if (tex is null)
            return new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(148, 163, 184)));

        _submeshTexturePaths.TryGetValue(submeshName, out var texPath);
        // Preserve alpha on genuine facial decals (Eye_Base/Mouth_Base/eyelashes) and stencil cutouts,
        // while forcing opaque on emissive-alpha armor textures (e.g. Kayle).
        bool preserveCutout = ShouldPreserveAlphaCutout(submeshName, texPath, tex);
        isAlphaOverlay = preserveCutout;
        bool effectiveOpaque = forceOpaque && !preserveCutout;

        var cacheKey = $"{submeshName}|{shadingMode}|{effectiveOpaque}|{tex.Width}x{tex.Height}|{tex.Rgba.Length}";
        if (_materialCache.TryGetValue(cacheKey, out var cached))
            return cached;

        var pixels = ConvertTextureBytes(tex.Rgba, effectiveOpaque);
        var fmt = effectiveOpaque ? PixelFormats.Bgra32 : PixelFormats.Pbgra32;
        var bmp = BitmapSource.Create(tex.Width, tex.Height, 96, 96, fmt, null, pixels, tex.Stride);
        bmp.Freeze();

        var brush = new ImageBrush(bmp)
        {
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, 1, 1),
            ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
            Viewbox = new Rect(0, 0, 1, 1),
            Stretch = Stretch.Fill,
            TileMode = TileMode.Tile
        };
        brush.Freeze();

        Material mat = shadingMode == "UnlitTextured"
            ? new EmissiveMaterial(brush)
            : new DiffuseMaterial(brush);
        mat.Freeze();
        _materialCache[cacheKey] = mat;
        return mat;
    }

    private static bool IsFacialOverlaySubmesh(string submeshName)
    {
        var sm = submeshName.ToLowerInvariant();
        return StaticMaterialInfo.IsFacialSubmeshName(submeshName) ||
               sm.Contains("smear", StringComparison.Ordinal) ||
               sm.Contains("shadowplane", StringComparison.Ordinal);
    }

    private static bool IsAlphaCutoutTexturePath(string? texPath)
    {
        if (string.IsNullOrEmpty(texPath)) return false;
        if (StaticMaterialInfo.IsFaceDecalTexture(texPath)) return true;
        var tp = texPath.ToLowerInvariant();
        return tp.Contains("eyebrow", StringComparison.Ordinal) ||
               tp.Contains("blush", StringComparison.Ordinal) ||
               tp.Contains("smear", StringComparison.Ordinal) ||
               tp.Contains("shadowplane", StringComparison.Ordinal) ||
               tp.Contains("wingalpha", StringComparison.Ordinal) ||
               tp.Contains("foliage", StringComparison.Ordinal) ||
               tp.Contains("leaves", StringComparison.Ordinal) ||
               tp.Contains("_alpha", StringComparison.Ordinal);
    }

    private static bool ShouldPreserveAlphaCutout(string submeshName, string? texPath, DecodedTexture tex)
    {
        if (IsTinyBlankTexture(tex)) return true;

        int pixelCount = tex.Width * tex.Height;
        int step = Math.Max(1, pixelCount / 4096);
        int sampled = 0, lowAlpha = 0, midAlpha = 0;
        for (int p = 0; p < pixelCount; p += step)
        {
            int idx = p * 4;
            if (idx + 3 >= tex.Rgba.Length) break;
            sampled++;
            byte a = tex.Rgba[idx + 3];
            if (a < 16) lowAlpha++;
            else if (a <= 230) midAlpha++;
        }

        bool hasAnyTransparency = sampled > 0 && (lowAlpha > 0 || midAlpha > 0);
        bool hasSoftMidAlpha = sampled >= 32 && (midAlpha * 1.0 / sampled) >= 0.025;
        bool hasDecalCutout = sampled >= 32 &&
                              (lowAlpha * 1.0 / sampled) >= 0.12 &&
                              lowAlpha < sampled * 0.99 &&
                              midAlpha > 0;

        bool hasResolvedName = !string.IsNullOrEmpty(texPath) &&
                               !texPath.StartsWith("wadhash://", StringComparison.OrdinalIgnoreCase);

        if (IsAlphaCutoutTexturePath(texPath))
            return hasAnyTransparency;

        if (IsFacialOverlaySubmesh(submeshName))
        {
            // Never turn solid _hair / _head / _body head submeshes transparent just by submesh name.
            if (hasResolvedName)
                return hasSoftMidAlpha;
            return hasDecalCutout || hasSoftMidAlpha;
        }

        var sm = submeshName.ToLowerInvariant();
        if (sm.Contains("wingalpha", StringComparison.Ordinal) ||
            sm.Contains("wing_alpha", StringComparison.Ordinal) ||
            sm.Contains("hairalpha", StringComparison.Ordinal) ||
            sm.Contains("hair_alpha", StringComparison.Ordinal) ||
            sm.Contains("fur_alpha", StringComparison.Ordinal) ||
            sm.Contains("veil", StringComparison.Ordinal) ||
            sm.Contains("flower", StringComparison.Ordinal) ||
            sm.Contains("leaves", StringComparison.Ordinal) ||
            sm.Contains("leaf_", StringComparison.Ordinal) ||
            sm.Contains("petal", StringComparison.Ordinal) ||
            sm.EndsWith("_vfx", StringComparison.Ordinal))
        {
            return true;
        }

        return hasSoftMidAlpha;
    }

    private void UpdateWireframeVisual(SkinnedPoseResult pose, IReadOnlySet<string> visibleSet)
    {
        var pts = new Point3DCollection();
        const int maxWireTriangles = 18000;
        int drawn = 0;

        foreach (var part in pose.Parts)
        {
            if (!visibleSet.Contains(part.Name) || part.VertexCount == 0) continue;
            for (int i = 0; i + 2 < part.Indices.Length && drawn < maxWireTriangles; i += 3, drawn++)
            {
                int i0 = part.Indices[i], i1 = part.Indices[i + 1], i2 = part.Indices[i + 2];
                if ((uint)i0 >= (uint)part.VertexCount || (uint)i1 >= (uint)part.VertexCount || (uint)i2 >= (uint)part.VertexCount)
                    continue;

                var p0 = new Point3D(part.Positions[i0 * 3], part.Positions[i0 * 3 + 1], part.Positions[i0 * 3 + 2]);
                var p1 = new Point3D(part.Positions[i1 * 3], part.Positions[i1 * 3 + 1], part.Positions[i1 * 3 + 2]);
                var p2 = new Point3D(part.Positions[i2 * 3], part.Positions[i2 * 3 + 1], part.Positions[i2 * 3 + 2]);
                pts.Add(p0); pts.Add(p1);
                pts.Add(p1); pts.Add(p2);
                pts.Add(p2); pts.Add(p0);
            }
        }
        WireframeLines.Points = pts;
    }

    private void UpdateSkeletonVisual(SkinnedPoseResult pose)
    {
        var linePts = new Point3DCollection(pose.BoneSegments.Length * 2);
        var jointPts = new Point3DCollection(pose.JointWorldPositions.Length);

        foreach (var jp in pose.JointWorldPositions)
            jointPts.Add(new Point3D(jp.X, jp.Y, jp.Z));

        foreach (var (pIdx, cIdx) in pose.BoneSegments)
        {
            var a = pose.JointWorldPositions[pIdx];
            var b = pose.JointWorldPositions[cIdx];
            linePts.Add(new Point3D(a.X, a.Y, a.Z));
            linePts.Add(new Point3D(b.X, b.Y, b.Z));
        }

        BoneLines.Points = linePts;
        BoneJointPoints.Points = jointPts;
    }

    private static byte[] ConvertTextureBytes(byte[] rgba, bool forceOpaque)
    {
        var bgra = new byte[rgba.Length];
        if (forceOpaque)
        {
            for (int i = 0; i < rgba.Length; i += 4)
            {
                bgra[i] = rgba[i + 2];
                bgra[i + 1] = rgba[i + 1];
                bgra[i + 2] = rgba[i];
                bgra[i + 3] = 255;
            }
        }
        else
        {
            for (int i = 0; i < rgba.Length; i += 4)
            {
                byte a = rgba[i + 3];
                bgra[i] = (byte)((rgba[i + 2] * a + 127) / 255);
                bgra[i + 1] = (byte)((rgba[i + 1] * a + 127) / 255);
                bgra[i + 2] = (byte)((rgba[i] * a + 127) / 255);
                bgra[i + 3] = a;
            }
        }
        return bgra;
    }

    private enum CameraPreset { ThreeQuarter, Front, Side, Back }

    private void ApplyCameraPreset(CameraPreset preset)
    {
        if (_currentModel is null) return;
        var center = _currentModel.Center;
        var size = _currentModel.Size;
        double radius = Math.Max(40, Math.Sqrt(size.X * size.X + size.Y * size.Y + size.Z * size.Z));
        double dist = radius * 1.48;

        var offset = preset switch
        {
            CameraPreset.Front => new Vector3D(0, dist * 0.14, dist),
            CameraPreset.Side => new Vector3D(dist, dist * 0.14, 0),
            CameraPreset.Back => new Vector3D(0, dist * 0.14, -dist),
            _ => new Vector3D(dist * 0.34, dist * 0.22, dist * 0.91)
        };

        var target = new Point3D(center.X, center.Y, center.Z);
        if (Viewport.Camera is PerspectiveCamera cam)
        {
            cam.Position = target + offset;
            cam.LookDirection = -offset;
            cam.UpDirection = new Vector3D(0, 1, 0);
            cam.NearPlaneDistance = Math.Max(4.0, dist * 0.14);
            cam.FarPlaneDistance = Math.Max(800, dist * 5.0);
        }
    }

    private void AnimTimer_Tick(object? sender, EventArgs e)
    {
        if (!_isPlaying || _currentAnim is null || _currentAnim.Duration <= 0f) return;

        float elapsed = (float)_frameClock.Elapsed.TotalSeconds;
        _frameClock.Restart();
        _animTime += elapsed * (float)_playbackSpeed;
        if (_animTime > _currentAnim.Duration)
            _animTime %= _currentAnim.Duration;

        _suppressSliderEvent = true;
        AnimTimelineSlider.Value = _animTime;
        _suppressSliderEvent = false;
        AnimTimeText.Text = $"{_animTime:F2} / {_currentAnim.Duration:F2}s";

        UpdateDeformedPoseOnly();
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_currentAnim is null)
        {
            if (AnimSelector.Items.Count > 1)
                AnimSelector.SelectedIndex = 1;
            if (_currentAnim is null) return;
        }

        if (_isPlaying)
        {
            StopAnimation();
        }
        else
        {
            _isPlaying = true;
            PlayPauseBtn.Content = "暂停";
            _frameClock.Restart();
            _animTimer.Start();
        }
    }

    private void StopAnimation()
    {
        _isPlaying = false;
        _animTimer.Stop();
        _frameClock.Reset();
        if (PlayPauseBtn is not null)
            PlayPauseBtn.Content = "播放";
    }

    private void ResetPose_Click(object sender, RoutedEventArgs e)
    {
        StopAnimation();
        _animTime = 0f;
        _suppressSliderEvent = true;
        AnimTimelineSlider.Value = 0;
        _suppressSliderEvent = false;
        if (_currentAnim is not null)
            AnimTimeText.Text = $"0.00 / {_currentAnim.Duration:F2}s";
        UpdateDeformedPoseOnly();
    }

    private void AnimSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionEvent || !IsLoaded) return;
        StopAnimation();

        if (AnimSelector.SelectedItem is not AnimationChoice choice || string.IsNullOrEmpty(choice.EntryPath))
        {
            _currentAnim = null;
            _animTime = 0f;
            AnimTimelineSlider.Maximum = 1;
            AnimTimelineSlider.Value = 0;
            AnimTimeText.Text = "Bind Pose";
            RebuildScene(refitCamera: false);
            return;
        }

        _currentAnim = _animationLoader?.Invoke(choice.EntryPath);
        _animTime = 0f;
        if (_currentAnim is not null)
        {
            _suppressSliderEvent = true;
            AnimTimelineSlider.Minimum = 0;
            AnimTimelineSlider.Maximum = Math.Max(0.05, _currentAnim.Duration);
            AnimTimelineSlider.Value = 0;
            _suppressSliderEvent = false;
            AnimTimeText.Text = $"0.00 / {_currentAnim.Duration:F2}s";
            UpdateDeformedPoseOnly();

            // Automatically start playing selected clip for instant visual feedback
            _isPlaying = true;
            PlayPauseBtn.Content = "暂停";
            _frameClock.Restart();
            _animTimer.Start();
        }
    }

    private void AnimTimelineSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressSliderEvent || _currentAnim is null) return;
        _animTime = (float)e.NewValue;
        AnimTimeText.Text = $"{_animTime:F2} / {_currentAnim.Duration:F2}s";
        UpdateDeformedPoseOnly();
    }

    private void SpeedSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SpeedSelector.SelectedItem is ComboBoxItem item &&
            double.TryParse(item.Tag?.ToString(), System.Globalization.CultureInfo.InvariantCulture, out var sp))
        {
            _playbackSpeed = sp;
        }
    }

    private void InspectorToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (InspectorPanel is null) return;
        InspectorPanel.Visibility = InspectorToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void DebugOption_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        RebuildScene(refitCamera: false);
    }

    private static bool IsTinyBlankTexture(DecodedTexture tex)
    {
        if (tex.Width > 8 || tex.Height > 8) return false;
        for (int i = 3; i < tex.Rgba.Length; i += 4)
            if (tex.Rgba[i] != 0) return false;
        return true;
    }

    private void ShowHiddenSubmeshes_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        bool showInit = ChkShowHiddenSubmeshes.IsChecked == true;
        bool showVfx = ChkShowVfxSubmeshes.IsChecked == true;
        foreach (var r in _submeshRows)
        {
            if (r.IsInitiallyHidden && r.IsVfxHidden) r.IsVisible = showInit && showVfx;
            else if (r.IsInitiallyHidden) r.IsVisible = showInit;
            else if (r.IsVfxHidden) r.IsVisible = showVfx;
        }
        RebuildScene(refitCamera: false);
    }

    private void GridAxisOption_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        GroundGrid.Visible = ChkShowGrid.IsChecked != false;
        Viewport.ShowCoordinateSystem = ChkShowAxis.IsChecked == true;
    }

    private void TransformSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        if (ReferenceEquals(sender, YawSlider))
        {
            _yawRotation.Angle = e.NewValue;
            if (YawValueText is not null) YawValueText.Text = $"{e.NewValue:F0}°";
        }
        else if (ReferenceEquals(sender, ScaleSlider))
        {
            _scaleTransform.ScaleX = e.NewValue;
            _scaleTransform.ScaleY = e.NewValue;
            _scaleTransform.ScaleZ = e.NewValue;
            if (ScaleValueText is not null) ScaleValueText.Text = $"{e.NewValue:F2}x";
        }
    }

    private void SubmeshVisibility_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _suppressSubmeshEvent) return;
        RebuildScene(refitCamera: false);
    }

    private void SubmeshTexture_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _suppressSubmeshEvent || sender is not ComboBox cb || cb.DataContext is not SubmeshDebugRow row) return;
        if (string.IsNullOrEmpty(row.SelectedTexturePath))
        {
            _submeshTextures.Remove(row.Name);
        }
        else if (_textureLoader?.Invoke(row.SelectedTexturePath) is { } loaded)
        {
            _submeshTextures[row.Name] = loaded;
        }
        _materialCache.Clear();
        RebuildScene(refitCamera: false);
    }

    private void FitView_Click(object sender, RoutedEventArgs e) => ApplyCameraPreset(CameraPreset.ThreeQuarter);
    private void FrontView_Click(object sender, RoutedEventArgs e) => ApplyCameraPreset(CameraPreset.Front);
    private void SideView_Click(object sender, RoutedEventArgs e) => ApplyCameraPreset(CameraPreset.Side);
    private void BackView_Click(object sender, RoutedEventArgs e) => ApplyCameraPreset(CameraPreset.Back);
}
