using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using RuneterraVault.Core.LoL;

namespace RuneterraVault.Modules.Lol.Controls;

public partial class Model3DViewport : UserControl
{
    private DecodedModel? _currentModel;
    private DecodedTexture? _currentTexture;

    public Model3DViewport()
    {
        InitializeComponent();
    }

    public void SetModel(DecodedModel? model, DecodedTexture? texture = null)
    {
        _currentModel = model;
        _currentTexture = texture;
        RebuildScene();
    }

    public void Clear()
    {
        _currentModel = null;
        _currentTexture = null;
        ModelContainer.Content = null;
        StatsLabel.Text = "暂无模型";
    }

    private void RebuildScene()
    {
        if (_currentModel is null || _currentModel.Parts.Count == 0)
        {
            Clear();
            return;
        }

        Material material;
        if (WireframeToggle.IsChecked == true)
        {
            material = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(34, 211, 238)));
        }
        else if (_currentTexture is not null)
        {
            var bmp = BitmapSource.Create(
                _currentTexture.Width,
                _currentTexture.Height,
                96, 96,
                PixelFormats.Bgra32,
                null,
                RgbaToBgra(_currentTexture.Rgba),
                _currentTexture.Stride);
            bmp.Freeze();
            var brush = new ImageBrush(bmp)
            {
                ViewportUnits = BrushMappingMode.Absolute,
                TileMode = TileMode.Tile
            };
            material = new DiffuseMaterial(brush);
        }
        else
        {
            material = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(148, 163, 184)));
        }

        var group = new Model3DGroup();
        foreach (var part in _currentModel.Parts)
        {
            var mesh = new MeshGeometry3D();
            for (int i = 0; i < part.VertexCount; i++)
            {
                mesh.Positions.Add(new Point3D(
                    part.Positions[i * 3],
                    part.Positions[i * 3 + 2],
                    part.Positions[i * 3 + 1]));
                if (part.TexCoords.Length >= (i + 1) * 2)
                    mesh.TextureCoordinates.Add(new Point(part.TexCoords[i * 2], part.TexCoords[i * 2 + 1]));
                if (part.Normals.Length >= (i + 1) * 3)
                    mesh.Normals.Add(new Vector3D(part.Normals[i * 3], part.Normals[i * 3 + 2], part.Normals[i * 3 + 1]));
            }
            foreach (int idx in part.Indices)
                mesh.TriangleIndices.Add(idx);

            var geom = new GeometryModel3D(mesh, material) { BackMaterial = material };
            group.Children.Add(geom);
        }

        ModelContainer.Content = group;
        StatsLabel.Text = _currentModel.Summary + (_currentTexture is not null ? $" · 贴图 {_currentTexture.Width}×{_currentTexture.Height}" : "");
        FrameHeroCamera(group.Bounds);
    }

    private void FrameHeroCamera(Rect3D bounds)
    {
        if (bounds.IsEmpty || bounds.SizeX + bounds.SizeY + bounds.SizeZ <= 0.001)
        {
            Viewport.ZoomExtents(150);
            return;
        }
        var center = new Point3D(
            bounds.X + bounds.SizeX * 0.5,
            bounds.Y + bounds.SizeY * 0.5,
            bounds.Z + bounds.SizeZ * 0.52);
        var radius = Math.Max(bounds.SizeX, Math.Max(bounds.SizeY, bounds.SizeZ)) * 1.35;
        if (radius < 1) radius = 100;
        var pos = new Point3D(
            center.X + radius * 0.28,
            center.Y + radius * 1.12,
            center.Z + radius * 0.16);
        var look = new Vector3D(center.X - pos.X, center.Y - pos.Y, center.Z - pos.Z);
        if (Viewport.Camera is PerspectiveCamera cam)
        {
            cam.Position = pos;
            cam.LookDirection = look;
            cam.UpDirection = new Vector3D(0, 0, 1);
            cam.FieldOfView = 42;
        }
        else
        {
            Viewport.ZoomExtents(150);
        }
    }

    private static byte[] RgbaToBgra(byte[] rgba)
    {
        var bgra = new byte[rgba.Length];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            bgra[i] = rgba[i + 2];
            bgra[i + 1] = rgba[i + 1];
            bgra[i + 2] = rgba[i];
            bgra[i + 3] = rgba[i + 3];
        }
        return bgra;
    }

    private void WireframeToggle_Click(object sender, RoutedEventArgs e) => RebuildScene();

    private void ResetCamera_Click(object sender, RoutedEventArgs e)
    {
        if (ModelContainer.Content is Model3DGroup grp)
            FrameHeroCamera(grp.Bounds);
        else
            Viewport.ZoomExtents(250);
    }
}
