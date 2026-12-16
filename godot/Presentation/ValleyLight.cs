#nullable enable
using Godot;

namespace Empire.Presentation;

internal readonly record struct SunCaster(Sprite2D Sprite, Vector2 Foot);

/// <summary>
/// Orthographic light-space projection of the very triangles used for picking,
/// including their vertical banks, plus cut-outs at authored feet. Columns are
/// (sun blocker, mirrored blocker, local height). No second height map is authored.
/// Rebuilt with the terrain, not on an idle animation, command or camera movement.
/// </summary>
internal sealed class ValleyLight
{
    private static readonly Vector2 ShadowAxis = new(1.52f, -.44f);
    public static Vector3 Direction => new Vector3(-ShadowAxis.X, -ShadowAxis.Y, 1).Normalized();
    private const int Padding = 160;
    private const int Bias = 16;
    private readonly BoardProjection surface;
    private readonly Vector2 mirrorAxis;
    private readonly Vector2 horizontal;
    private readonly Vector2I size;
    private readonly byte[] pixels;

    private ValleyLight(BoardProjection projection, Vector2I extent)
    {
        surface = projection;
        var origin = projection.FlatGroundTransform.Origin;
        horizontal = projection.LogicalGroundPoint(origin + Vector2.Right);
        mirrorAxis = projection.LogicalGroundPoint(origin + Vector2.Down);
        size = extent * (int)BoardProjection.TileSize + new Vector2I(Padding * 2, Padding * 2);
        pixels = new byte[size.X * size.Y * 4];
    }

    internal static void Bind(ShaderMaterial shader, BoardProjection projection, Vector2I extent,
        IReadOnlyList<SunCaster> scenery, ShaderMaterial? standing)
    {
        var field = new ValleyLight(projection, extent);
        field.Render(scenery);
        using var image = Image.CreateFromData(field.size.X, field.size.Y, false, Image.Format.Rgba8, field.pixels);
        var texture = ImageTexture.CreateFromImage(image);
        void BindTerrain(ShaderMaterial material)
        {
            material.SetShaderParameter("relief", texture);
            material.SetShaderParameter("cast_axis", ShadowAxis);
            material.SetShaderParameter("light_border", (float)Padding);
            material.SetShaderParameter("height_bias", (float)Bias);
            material.SetShaderParameter("logical_size", (Vector2)extent * BoardProjection.TileSize);
        }
        BindTerrain(shader);
        shader.SetShaderParameter("mirror_axis", field.mirrorAxis);
        BindPlaneAxes(shader, projection);
        shader.SetShaderParameter("plane_tangent", field.horizontal);
        if (standing is null) return;
        BindTerrain(standing);
        standing.SetShaderParameter("horizontal_axis", field.horizontal);
        foreach (var (sprite, foot) in scenery)
            Receive(sprite, standing, projection, foot, sprite.Scale, false);
    }

    internal static void BindPlaneAxes(ShaderMaterial shader, BoardProjection projection)
    {
        var plane = projection.FlatGroundTransform;
        shader.SetShaderParameter("plane_origin", plane.Origin);
        shader.SetShaderParameter("plane_axis_x", new Vector2(plane.X.X, plane.Y.X));
        shader.SetShaderParameter("plane_axis_y", new Vector2(plane.X.Y, plane.Y.Y));
    }

    internal static void Receive(Sprite2D sprite, ShaderMaterial material, BoardProjection projection,
        Vector2 foot, Vector2 scale, bool actor)
    {
        var anchor = projection.SurfacePoint(foot, actor ? projection.ProjectActorContact(foot) : projection.Project(foot));
        if (sprite.Material != material) sprite.Material = material;
        sprite.SetInstanceShaderParameter("foot", new Vector4(anchor.X, anchor.Y, anchor.Z, actor ? 1 : 0));
        sprite.SetInstanceShaderParameter("source_scale", scale);
    }

    private void Render(IReadOnlyList<SunCaster> scenery)
    {
        foreach (var t in surface.Triangles)
            Face(surface.SurfacePoint(t.LogicalA, t.ProjectedA), surface.SurfacePoint(t.LogicalB, t.ProjectedB),
                surface.SurfacePoint(t.LogicalC, t.ProjectedC));
        foreach (var f in surface.Faces)
        {
            var a = surface.SurfacePoint(f.LogicalA, f.ProjectedA);
            var b = surface.SurfacePoint(f.LogicalB, f.ProjectedB);
            var c = surface.SurfacePoint(f.LogicalB, f.ProjectedC);
            var d = surface.SurfacePoint(f.LogicalA, f.ProjectedD);
            Face(a, b, c);
            Face(a, c, d);
        }
        // A cut-out is vertical in the same camera frame as its footprint.
        // Only the silhouette participates. Transparent holes in arches and
        // crowns admit light instead of dropping a rectangular sprite shadow.
        var masks = new Dictionary<ulong, (byte[] Data, int Width, int Height)>();
        foreach (var (sprite, foot) in scenery)
        {
            var key = sprite.Texture.GetInstanceId();
            if (!masks.TryGetValue(key, out var mask))
            {
                using var image = sprite.Texture.GetImage();
                if (image.IsCompressed()) image.Decompress();
                if (image.GetFormat() != Image.Format.Rgba8) image.Convert(Image.Format.Rgba8);
                mask = (image.GetData(), image.GetWidth(), image.GetHeight());
                masks.Add(key, mask);
            }
            var base3 = surface.SurfacePoint(foot, surface.Project(foot));
            var rect = sprite.GetRect();
            var scale = sprite.Scale.Abs();
            var start = new Vector2(base3.X, base3.Y) + Vector2.One * Padding;
            for (float z = .25f; z < -rect.Position.Y * scale.Y; z += .35f)
            {
                var v = (int)((-z / scale.Y - rect.Position.Y) / rect.Size.Y * mask.Height);
                if ((uint)v >= (uint)mask.Height) continue;
                var light = start + ShadowAxis * (base3.Z + z);
                var mirror = start + mirrorAxis * (base3.Z + z);
                var value = Encode(base3.Z + z);
                for (float x = .25f; x < rect.Size.X * scale.X; x += .5f)
                {
                    var u = (int)(x / (rect.Size.X * scale.X) * mask.Width);
                    if (sprite.FlipH) u = mask.Width - 1 - u;
                    if (mask.Data[(v * mask.Width + u) * 4 + 3] < 112) continue;
                    var offset = horizontal * (x + rect.Position.X * scale.X);
                    Plot(light + offset, 0, value);
                    Plot(mirror + offset, 1, value);
                }
            }
        }
    }

    private void Plot(Vector2 p, int channel, byte z)
    {
        if (p.X < 0 || p.Y < 0 || p.X >= size.X || p.Y >= size.Y) return;
        var index = ((int)p.Y * size.X + (int)p.X) * 4 + channel;
        if (pixels[index] < z) pixels[index] = z;
    }

    private static byte Encode(float z) => (byte)Math.Clamp((int)(z + Bias + .5f), 0, 255);

    private void Face(Vector3 a, Vector3 b, Vector3 c)
    {
        Raster(ShadowAxis, 0);
        Raster(mirrorAxis, 1);
        Raster(Vector2.Zero, 2);
        void Raster(Vector2 axis, int channel)
        {
            Vector2 Cast(Vector3 v) => new Vector2(v.X + Padding, v.Y + Padding) + axis * v.Z;
            var origin = Cast(a);
            var u = Cast(b) - origin;
            var v = Cast(c) - origin;
            var area = u.Cross(v);
            if (MathF.Abs(area) < .001f) return;
            var left = Math.Max(0, (int)(origin.X + Math.Min(0, Math.Min(u.X, v.X))));
            var right = Math.Min(size.X, (int)(origin.X + Math.Max(0, Math.Max(u.X, v.X))) + 1);
            var top = Math.Max(0, (int)(origin.Y + Math.Min(0, Math.Min(u.Y, v.Y))));
            var bottom = Math.Min(size.Y, (int)(origin.Y + Math.Max(0, Math.Max(u.Y, v.Y))) + 1);
            for (var y = top; y < bottom; y++)
            for (var x = left; x < right; x++)
            {
                var delta = new Vector2(x + .5f, y + .5f) - origin;
                var s = delta.Cross(v) / area;
                var t = u.Cross(delta) / area;
                if (s < -.0001f || t < -.0001f || s + t > 1.0001f) continue;
                var index = (y * size.X + x) * 4 + channel;
                var value = Encode(a.Z + (b.Z - a.Z) * s + (c.Z - a.Z) * t);
                if (pixels[index] < value) pixels[index] = value;
            }
        }
    }
}
