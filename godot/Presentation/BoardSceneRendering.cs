#nullable enable
using System.Text.Json.Nodes;

namespace Empire.Presentation;

/// <summary>Resolves the authored ground renderer and its matching coordinate registration together.</summary>
public sealed record BoardSceneRendering(BoardPlaneFactory Plane, BoardGroundFactory Ground)
{
    public static BoardSceneRendering Load(AuthoredScene scene, JsonObject registeredLevel, JsonObject registeredMap)
    {
        if (scene.PixelGroundPath is { } pixelPath)
        {
            if (scene.CartoonGroundPath is not null || scene.MiniatureScenePath is not null || scene.PaintedGroundPath is not null || scene.AssembledGroundPath is not null)
                throw new System.InvalidOperationException("A scene must select exactly one ground renderer.");
            var pixel = PresentationJson.Load<PixelGroundDocument>(pixelPath);
            return new(PixelGroundView.Plane, PixelGroundView.Factory(pixel));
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
