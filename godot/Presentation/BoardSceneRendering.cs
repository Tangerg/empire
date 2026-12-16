#nullable enable
using System;
using System.Text.Json.Nodes;
using Godot;

namespace Empire.Presentation;

/// <summary>Resolves the authored ground renderer and its matching coordinate registration together.</summary>
public sealed record BoardSceneRendering(BoardPlaneFactory Plane, BoardGroundFactory Ground)
{
    public static Texture2D? LoadBackdrop(AuthoredScene scene)
    {
        var texture = scene.BackdropPath is { } path ? GD.Load<Texture2D>(path) : null;
        if (scene.BackdropPath is not null && texture is null)
            throw new InvalidOperationException($"Missing authored backdrop: {scene.BackdropPath}");
        if (scene.BackdropRegion is not { } region)
            return texture;
        if (texture is null || region.Length != 4
            || region[0] < 0 || region[1] < 0 || region[2] <= 0 || region[3] <= 0
            || region[0] + (long)region[2] > texture.GetWidth() || region[1] + (long)region[3] > texture.GetHeight())
            throw new InvalidOperationException("Backdrop region must lie within its authored texture.");
        return new AtlasTexture
        {
            Atlas = texture, Region = new Rect2(region[0], region[1], region[2], region[3]), FilterClip = true
        };
    }

    public static ShaderMaterial? LoadBackdropGrade(AuthoredScene scene)
    {
        if (scene.BackdropGradePath is not { } path)
            return null;
        if (scene.BackdropPath is null)
            throw new InvalidOperationException("A backdrop grade requires an authored backdrop.");
        return new ShaderMaterial
        {
            Shader = GD.Load<Shader>(path) ?? throw new InvalidOperationException($"Missing authored backdrop grade: {path}")
        };
    }

    public static BoardSceneRendering Load(AuthoredScene scene, JsonObject registeredLevel, JsonObject registeredMap)
    {
        if (scene.PixelGroundPath is { } pixelPath)
        {
            if (scene.CartoonGroundPath is not null || scene.MiniatureScenePath is not null || scene.PaintedGroundPath is not null || scene.AssembledGroundPath is not null)
                throw new System.InvalidOperationException("A scene must select exactly one ground renderer.");
            var pixel = PresentationJson.Load<PixelGroundDocument>(pixelPath);
            return new(pixel.CreatePlane, PixelGroundView.Factory(pixel));
        }
        if (scene.CartoonGroundPath is { } cartoonPath)
        {
            if (scene.MiniatureScenePath is not null || scene.PaintedGroundPath is not null || scene.AssembledGroundPath is not null)
                throw new System.InvalidOperationException("A scene must select exactly one ground renderer.");
            var cartoon = PresentationJson.Load<CartoonGroundDocument>(cartoonPath);
            return new(CartoonGroundView.Plane, CartoonGroundView.Factory(cartoon));
        }
        if (scene.AssembledGroundPath is { } assembledPath)
        {
            if (scene.PaintedGroundPath is not null)
                throw new System.InvalidOperationException("A scene must select exactly one ground renderer.");
            var assembled = PresentationJson.Load<AssembledGroundDocument>(assembledPath);
            assembled.ValidateLevel(registeredLevel);
            return new(assembled.CreatePlane, assembled.Factory(registeredMap));
        }
        if (scene.PaintedGroundPath is not { } path)
            return new(BoardPlane.Dimetric, TerrainView.Factory(WorldMaterialsManifest.Load()));
        var art = PresentationJson.Load<PaintedGroundDocument>(path);
        art.ValidateLevel(registeredLevel);
        return new(art.CreatePlane, art.Factory(registeredMap));
    }
}
