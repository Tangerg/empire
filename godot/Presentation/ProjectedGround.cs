#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Empire.Core.Geometry;

namespace Empire.Presentation;

/// <summary>One rendered part. SelectionCell projects its pointer target; logical site ownership lives in BoardGroundView.Sites.</summary>
public sealed record TerrainDepthEntry(Node2D Node, Vector2 LogicalContact, int Layer, StandingVisual? Visual = null, Coord? SelectionCell = null);

/// <summary>Owns the logical ground viewport; projected polygons only borrow its texture.</summary>
internal sealed record CliffSurfaceMaterial(Texture2D Texture, Vector2 Period, IReadOnlySet<Coord> FieldTopCells, ShaderMaterial? Material = null);
internal sealed record GroundSurfaceRules(BoardProjection Projection, CliffSurfaceMaterial? Cliff);

internal partial class ProjectedGround : Node2D
{
    private const int LogicalDensity = 2;
    private SubViewport? _viewport;
    private Sprite2D? _flatMargin;
    private SubViewport? _waterMask;
    private ShaderMaterial? _waterMaterial;
    internal void LightSource(Vector2? foot) =>
        _waterMaterial?.SetShaderParameter("lantern", foot ?? new Vector2(-500,-500));
    private CanvasItemMaterial? _viewportBlend;
    private readonly List<Polygon2D> _surfaces = new();
    private BoardProjection? _projection;
    private bool _pixelArt;
    private CanvasItem.TextureFilterEnum SurfaceFilter => _pixelArt ? CanvasItem.TextureFilterEnum.Nearest : CanvasItem.TextureFilterEnum.Linear;
    private CliffSurfaceMaterial? _cliff;
    private readonly Dictionary<(Vector2 Logical, Vector2 Projected), Color> _shades = new();

    internal static ProjectedGround Create(GroundSurfaceRules rules, Node2D logicalGround, Vector2I size, (Node2D Mask, Shader Shader)? waterSurface = null, bool pixelArt = false,
        IReadOnlyList<SunCaster>? sunCasters = null, ShaderMaterial? standing = null, Texture2D? course = null, Texture2D? foam = null,
        ShaderMaterial? underBridge = null, FieldShaderBindings? instanceShaders = null)
    {
        var projection = rules.Projection;
        var result = new ProjectedGround { Name = "ProjectedGround", _cliff = rules.Cliff, _projection = projection, _pixelArt = pixelArt };
        try
        {
            result._viewport = new SubViewport
            {
                Name = "LogicalGround",
                Disable3D = true,
                TransparentBg = true,
                Size = size * (32 * LogicalDensity),
                RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
                RenderTargetClearMode = SubViewport.ClearMode.Always,
            };
            result.AddChild(result._viewport);
            // The transparent viewport has already composited its color with alpha.
            // Borrow it using premultiplied blending so scenic feathered edges do not acquire dark fringes.
            if (pixelArt) result._viewportBlend = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.PremultAlpha };
            logicalGround.Scale = Vector2.One * LogicalDensity;
            result._viewport.AddChild(logicalGround);
            if (waterSurface is { } water)
            {
                result._waterMask = new SubViewport
                {
                    Name = "WaterMask", Disable3D = true, TransparentBg = true,
                    Size = size * 32,
                    RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
                    RenderTargetClearMode = SubViewport.ClearMode.Always,
                };
                result.AddChild(result._waterMask);
                result._waterMask.AddChild(water.Mask);
                result._waterMaterial = new ShaderMaterial
                {
                    Shader = water.Shader
                };
                result._waterMaterial.SetShaderParameter("water_mask", result._waterMask.GetTexture());
                BindWaterFlow(result._waterMaterial);
                if (underBridge is not null)
                {
                    BindWaterFlow(underBridge);
                    ValleyLight.BindPlaneAxes(underBridge, projection);
                }

                void BindWaterFlow(ShaderMaterial material)
                {
                    material.SetShaderParameter("logical_size", (Vector2)size * BoardProjection.TileSize);
                    material.SetShaderParameter("has_course", course is not null);
                    if (course is not null) material.SetShaderParameter("river_course", course);
                    if (foam is not null) material.SetShaderParameter("river_foam", foam);
                }
                if (sunCasters is not null)
                    ValleyLight.Bind(result._waterMaterial, projection, size, sunCasters, standing, instanceShaders ?? new());
            }
            var normals = new Dictionary<(Vector2 Logical, Vector2 Projected), Vector3>();
            foreach (var triangle in projection.Triangles)
            {
                var a = result.SurfacePoint(triangle.LogicalA, triangle.ProjectedA);
                var b = result.SurfacePoint(triangle.LogicalB, triangle.ProjectedB);
                var c = result.SurfacePoint(triangle.LogicalC, triangle.ProjectedC);
                var normal = (b - a).Cross(c - a);
                if (normal.Z < 0)
                    normal = -normal;
                Accumulate(triangle.LogicalA, triangle.ProjectedA, normal);
                Accumulate(triangle.LogicalB, triangle.ProjectedB, normal);
                Accumulate(triangle.LogicalC, triangle.ProjectedC, normal);
            }
            void Accumulate(Vector2 logical, Vector2 projected, Vector3 normal)
            {
                var key = (logical, projected);
                normals[key] = normals.GetValueOrDefault(key) + normal;
            }
            var light = sunCasters is null ? new Vector3(-0.4f, -0.6f, 1).Normalized() : ValleyLight.Direction;
            Color Shade(Vector2 logical, Vector2 projected)
            {
                var normal = normals[(logical, projected)].Normalized();
                var strength = Math.Clamp(normal.Dot(light) / light.Z, 0.70f, 1.15f);
                return new Color(strength, strength, strength);
            }
            foreach (var key in normals.Keys)
                result._shades.Add(key, pixelArt && sunCasters is null ? Colors.White : Shade(key.Logical, key.Projected));
            result._projection = projection;
            projection.DepthPartitionsChanged += result.RebuildPartitions;
            result.RebuildPartitions();
            return result;
        }
        catch
        {
            result.Free();
            if (GodotObject.IsInstanceValid(logicalGround) && logicalGround.GetParent() is null)
                logicalGround.Free();
            if (waterSurface is { } surface && GodotObject.IsInstanceValid(surface.Mask) && surface.Mask.GetParent() is null)
                surface.Mask.Free();
            throw;
        }
    }

    internal void CoverFlatMargin(Transform2D projection)
    {
        if (_viewport is null || _flatMargin is not null)
            throw new InvalidOperationException("The logical ground can provide one flat scenic margin.");
        // The non-playable margin borrows the exact same authored ground
        // texture (including contacts, paths and material transitions).
        // Playable terrain still overlays it in canonical projected strips.
        // This avoids clipping scenery shadows at the logical board boundary.
        _flatMargin = new Sprite2D
        {
            Name = "LogicalScenicMargin",
            Texture = _viewport.GetTexture(),
            Centered = false,
            Transform = new Transform2D(projection.X / LogicalDensity,
                projection.Y / LogicalDensity, projection.Origin),
            TextureFilter = SurfaceFilter,
            ZAsRelative = false,
            ZIndex = -4096
        };
        AddChild(_flatMargin);
    }

    private void RebuildPartitions()
    {
        if (_projection is not { } projection || _viewport is null)
            return;
        var replacements = new List<Polygon2D>();
        try
        {
            var texture = _viewport.GetTexture();
            var stripIndex = 0;
            foreach (var strip in projection.DepthPartitions)
            {
                var vertices = new List<Vector2>();
                var uv = new List<Vector2>();
                var colors = new List<Color>();
                var indices = new Godot.Collections.Array();
                foreach (var patch in strip.Patches)
                {
                    var triangle = patch.Source;
                    var shadeA = _shades[(triangle.LogicalA, triangle.ProjectedA)];
                    var shadeB = _shades[(triangle.LogicalB, triangle.ProjectedB)];
                    var shadeC = _shades[(triangle.LogicalC, triangle.ProjectedC)];
                    var polygonIndices = new int[patch.Vertices.Count];
                    for (var index = 0; index < patch.Vertices.Count; index++)
                    {
                        var vertex = patch.Vertices[index];
                        polygonIndices[index] = vertices.Count;
                        vertices.Add(vertex.Projected);
                        uv.Add(vertex.Logical * LogicalDensity);
                        colors.Add(shadeA * vertex.SourceWeights.X
                            + shadeB * vertex.SourceWeights.Y + shadeC * vertex.SourceWeights.Z);
                    }
                    indices.Add(polygonIndices);
                }
                var polygon = new Polygon2D { Name = $"GroundStrip_{stripIndex++}", ZAsRelative = false };
                replacements.Add(polygon);
                polygon.Polygon = vertices.ToArray();
                polygon.Polygons = indices;
                polygon.UV = uv.ToArray();
                polygon.VertexColors = colors.ToArray();
                polygon.Texture = texture;
                polygon.Material = (Material?)_waterMaterial ?? _viewportBlend;
                polygon.TextureFilter = SurfaceFilter;
                polygon.ZIndex = projection.LayerAtDepth(strip.StartDepth, BoardDepthLayer.Surface);
            }
            if (_cliff is { } cliff)
                foreach (var group in projection.Faces.SelectMany(face => CliffLayers(face, cliff.FieldTopCells.Contains(face.HigherCell), _pixelArt)
                    .SelectMany(layer => projection.FacePatches(layer.Geometry)
                        .Select(patch => (Face: face, Patch: patch, layer.Tint)))).GroupBy(item => item.Patch.Depth))
                {
                    var vertices = new List<Vector2>();
                    var uv = new List<Vector2>();
                    var indices = new Godot.Collections.Array();
                    var colors = new List<Color>();
                    foreach (var (face, patch, tint) in group)
                    {
                        indices.Add(Enumerable.Range(vertices.Count, patch.Vertices.Count).ToArray());
                        vertices.AddRange(patch.Vertices.Select(vertex => vertex.Projected));
                        if (_waterMaterial is not null && _pixelArt)
                        {
                            // Cool contact occlusion below the stone lip, pale warm cap above it.
                            var normal = new Vector3(face.LowerCell.X - face.HigherCell.X, face.LowerCell.Y - face.HigherCell.Y, 0);
                            var incident = Mathf.Clamp(.5f + normal.Dot(ValleyLight.Direction) * .67f, 0, 1);
                            foreach (var v in patch.Vertices)
                            {
                                var offset = (v.Logical - face.LogicalA).Dot(face.LogicalB - face.LogicalA)
                                    / face.LogicalA.DistanceSquaredTo(face.LogicalB);
                                var cap = face.ProjectedA.Lerp(face.ProjectedB, offset).Y;
                                var toe = face.ProjectedD.Lerp(face.ProjectedC, offset).Y;
                                var depth = Mathf.Clamp((v.Projected.Y - cap) / Mathf.Max(1, toe - cap), 0, 1);
                                var shade = new Color(.68f,.78f,1.00f).Lerp(new Color(1.16f,1.04f,.91f), incident);
                                colors.Add(tint * shade.Lerp(new Color(.47f,.57f,.76f), depth * depth * .90f));
                            }
                        }
                        else colors.AddRange(Enumerable.Repeat(tint, patch.Vertices.Count));
                        var edge = face.LogicalB - face.LogicalA;
                        uv.AddRange(patch.Vertices.Select(vertex =>
                        {
                            var distance = (vertex.Logical - face.LogicalA).Dot(edge.Normalized());
                            var top = face.ProjectedA.Lerp(face.ProjectedB, distance / edge.Length());
                            var tangent = _pixelArt ? vertex.Logical.Dot(edge.Normalized()) : distance;
                            return new Vector2(tangent, vertex.Projected.Y - top.Y) / cliff.Period * cliff.Texture.GetSize();
                        }));
                    }
                    var polygon = new Polygon2D { Name = $"CliffStrip_{stripIndex++}", ZAsRelative = false };
                    replacements.Add(polygon);
                    polygon.Polygon = vertices.ToArray();
                    polygon.Polygons = indices;
                    polygon.UV = uv.ToArray();
                    polygon.Texture = cliff.Texture;
                    polygon.Material = cliff.Material;
                    polygon.VertexColors = colors.ToArray();
                    polygon.TextureRepeat = CanvasItem.TextureRepeatEnum.Enabled;
                    polygon.TextureFilter = SurfaceFilter;
                    polygon.ZIndex = projection.LayerAtDepth(group.Key, BoardDepthLayer.Surface);
                }

        }
        catch
        {
            foreach (var surface in replacements)
            {
                surface.Material = null;
                surface.Texture = null;
                surface.Free();
            }
            throw;
        }
        ClearSurfaces();
        foreach (var surface in replacements)
        {
            AddChild(surface);
            _surfaces.Add(surface);
        }
    }

    private static IEnumerable<(BoardSurfaceFace Geometry, Color Tint)> CliffLayers(BoardSurfaceFace face, bool fieldTop, bool organic)
    {
        var normal = new Vector2(face.LowerCell.X - face.HigherCell.X,
            face.LowerCell.Y - face.HigherCell.Y).Normalized();
        var light = new Vector2(-0.4f, -0.6f).Normalized();
        // The illustrated scene uses a clear sunlit face and a cool shaded face;
        // keep flat tops bright without lifting the entire relief into the same tonal band.
        var brightness = organic ? .79f + .25f * normal.Dot(new Vector2(-.66f, .75f)) : .88f + .16f * normal.Dot(light);
        if (!fieldTop)
        {
            yield return (face, new Color(brightness, brightness, brightness));
            yield break;
        }
        float Grass(Vector2 point) => organic ? 2.1f + 1.2f * Mathf.Sin(point.X * .17f + point.Y * .13f) + .5f * Mathf.Sin(point.X * .37f - point.Y * .29f) : 1.2f;
        float Soil(Vector2 point) => organic ? Grass(point) + 1.7f + 1.15f * Mathf.Sin(point.X * .11f - point.Y * .19f) : 3f;
        var grassA = face.ProjectedA + Vector2.Down * Math.Min(Grass(face.LogicalA), face.ProjectedD.Y - face.ProjectedA.Y);
        var grassB = face.ProjectedB + Vector2.Down * Math.Min(Grass(face.LogicalB), face.ProjectedC.Y - face.ProjectedB.Y);
        var soilA = face.ProjectedA + Vector2.Down * Math.Min(Soil(face.LogicalA), face.ProjectedD.Y - face.ProjectedA.Y);
        var soilB = face.ProjectedB + Vector2.Down * Math.Min(Soil(face.LogicalB), face.ProjectedC.Y - face.ProjectedB.Y);
        yield return (face with
        {
            ProjectedA = soilA,
            ProjectedB = soilB
        },
            new Color(brightness, brightness, brightness));
        yield return (face with
        {
            ProjectedA = grassA,
            ProjectedB = grassB,
            ProjectedC = soilB,
            ProjectedD = soilA
        },
            organic ? new Color(.78f, .61f, .42f) : new Color(.65f, .49f, .30f));
        yield return (face with
        {
            ProjectedC = grassB,
            ProjectedD = grassA
        },
            organic ? new Color(.88f, .98f, .57f) : new Color(.75f, .83f, .43f));
    }

    private void ClearSurfaces()
    {
        foreach (var surface in _surfaces)
            if (GodotObject.IsInstanceValid(surface))
            {
                surface.Material = null;
                surface.Texture = null;
                RemoveChild(surface);
                surface.Free();
            }
        _surfaces.Clear();
    }

    private Vector3 SurfacePoint(Vector2 logical, Vector2 projected) =>
        _projection!.SurfacePoint(logical, projected);

    public override void _Notification(int what)
    {
        if (what != NotificationPredelete)
            return;
        if (_projection is not null)
            _projection.DepthPartitionsChanged -= RebuildPartitions;
        _projection = null;
        ClearSurfaces();
        _shades.Clear();
        if (GodotObject.IsInstanceValid(_flatMargin))
            _flatMargin!.Texture = null;
        _flatMargin = null;
        if (GodotObject.IsInstanceValid(_viewport))
            _viewport!.Free();
        _viewport = null;
        _viewportBlend?.Dispose();
        _viewportBlend = null;
        if (_waterMaterial is not null)
        {
            _waterMaterial.SetShaderParameter("river_course", default(Variant));
            _waterMaterial.SetShaderParameter("water_mask", default(Variant));
            _waterMaterial.SetShaderParameter("relief", default(Variant));
            _waterMaterial.Dispose();
            _waterMaterial = null;
        }
        if (GodotObject.IsInstanceValid(_waterMask))
            _waterMask!.Free();
        _waterMask = null;
    }
}
