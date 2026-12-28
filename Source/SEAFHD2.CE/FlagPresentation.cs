using UnityEngine;
using Verse;

namespace SEAFHD2.CE
{
    /// <summary>Planted-only presentation contract; the carried weapon keeps its original graphic.</summary>
    public static class OneTrueFlagPresentation
    {
        public const float DrawSizeCells = 2.5f;
        public const float YawDegrees = -90f;
        public const float RootDrawOffsetX = 0.4541015625f;
        public const float RootDrawOffsetZ = 1.1279296875f;
    }

    /// <summary>Reuses the existing sprite with its shaft upright and its butt rooted at the cell.</summary>
    public sealed class Graphic_OneTrueFlagPlanted : Graphic_Single
    {
        // AngleFromRot is nonvirtual in the installed game. Disabling its Rot4
        // angle and supplying one fixed yaw to both native routes also covers
        // previously saved holders whose Rotation is not North.
        public override bool ShouldDrawRotated => false;

        // Native Graphic.WestFlipped defaults to DataAllowsFlip &&
        // !ShouldDrawRotated. Keep the fixed planted sprite's UVs identical
        // for every saved Rot4 and for the dynamic route's forced North.
        public override bool WestFlipped => false;
        public override bool EastFlipped => false;

        public override void Print(SectionLayer layer, Thing thing, float extraRotation)
            => base.Print(layer, thing, OneTrueFlagPresentation.YawDegrees);

        public override void DrawWorker(Vector3 loc, Rot4 rot, ThingDef thingDef, Thing thing, float extraRotation)
            => base.DrawWorker(loc, Rot4.North, thingDef, thing, OneTrueFlagPresentation.YawDegrees);

        // Native Graphic_Single.GetColoredVersion would return Graphic_Single
        // and lose this orientation when the holder receives a draw color.
        public override Graphic GetColoredVersion(Shader newShader, Color newColor, Color newColorTwo)
            => GraphicDatabase.Get<Graphic_OneTrueFlagPlanted>(path, newShader, drawSize,
                newColor, newColorTwo, data);
    }
}
