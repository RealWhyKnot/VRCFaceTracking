using VRCFaceTracking.Core.Params.Data;

namespace VRCFaceTracking.Core.Params.Expressions.Legacy.Lip;

internal static class UnifiedSRanMapper
{
    private static readonly Func<UnifiedTrackingData, float>[] ShapeTable = CreateShapeTable();

    private static Func<UnifiedTrackingData, float>[] CreateShapeTable()
    {
        var table = new Func<UnifiedTrackingData, float>[(int)SRanipal_LipShape_v2.Max + 1];
        PopulateJawAndMouthShapes(table);
        PopulateCheekAndTongueShapes(table);
        return table;
    }

    private static void PopulateJawAndMouthShapes(Func<UnifiedTrackingData, float>[] table)
    {
        table[(int)SRanipal_LipShape_v2.JawRight] = exp => exp.Shapes[(int)UnifiedExpressions.JawRight].Weight;
        table[(int)SRanipal_LipShape_v2.JawLeft] = exp => exp.Shapes[(int)UnifiedExpressions.JawLeft].Weight;
        table[(int)SRanipal_LipShape_v2.JawForward] = exp => exp.Shapes[(int)UnifiedExpressions.JawForward].Weight;
        table[(int)SRanipal_LipShape_v2.JawOpen] = exp => Math.Min(1, Math.Max(0, exp.Shapes[(int)UnifiedExpressions.JawOpen].Weight - exp.Shapes[(int)UnifiedExpressions.MouthClosed].Weight));
        table[(int)SRanipal_LipShape_v2.MouthApeShape] = exp => exp.Shapes[(int)UnifiedExpressions.MouthClosed].Weight;

        table[(int)SRanipal_LipShape_v2.MouthUpperRight] = exp => exp.Shapes[(int)UnifiedExpressions.MouthUpperRight].Weight;
        table[(int)SRanipal_LipShape_v2.MouthUpperLeft] = exp => exp.Shapes[(int)UnifiedExpressions.MouthUpperLeft].Weight;
        table[(int)SRanipal_LipShape_v2.MouthLowerRight] = exp => exp.Shapes[(int)UnifiedExpressions.MouthLowerRight].Weight;
        table[(int)SRanipal_LipShape_v2.MouthLowerLeft] = exp => exp.Shapes[(int)UnifiedExpressions.MouthLowerLeft].Weight;

        table[(int)SRanipal_LipShape_v2.MouthUpperOverturn] = exp => (exp.Shapes[(int)UnifiedExpressions.LipFunnelUpperLeft].Weight + exp.Shapes[(int)UnifiedExpressions.LipFunnelUpperRight].Weight) / 2.0f;
        table[(int)SRanipal_LipShape_v2.MouthLowerOverturn] = exp => (exp.Shapes[(int)UnifiedExpressions.LipFunnelLowerLeft].Weight + exp.Shapes[(int)UnifiedExpressions.LipFunnelLowerRight].Weight) / 2.0f;

        table[(int)SRanipal_LipShape_v2.MouthPout] = exp =>
            (exp.Shapes[(int)UnifiedExpressions.LipPuckerUpperLeft].Weight + exp.Shapes[(int)UnifiedExpressions.LipPuckerUpperRight].Weight +
            exp.Shapes[(int)UnifiedExpressions.LipPuckerLowerLeft].Weight + exp.Shapes[(int)UnifiedExpressions.LipPuckerLowerRight].Weight) / 4.0f;

        table[(int)SRanipal_LipShape_v2.MouthSmileRight] = exp =>
        {
            float smile = GetSimpleShape(exp, UnifiedSimpleExpressions.MouthSmileRight);
            float dimple = exp.Shapes[(int)UnifiedExpressions.MouthDimpleRight].Weight;
            return smile > dimple ? smile : dimple;
        };
        table[(int)SRanipal_LipShape_v2.MouthSmileLeft] = exp =>
        {
            float smile = GetSimpleShape(exp, UnifiedSimpleExpressions.MouthSmileLeft);
            float dimple = exp.Shapes[(int)UnifiedExpressions.MouthDimpleLeft].Weight;
            return smile > dimple ? smile : dimple;
        };
        table[(int)SRanipal_LipShape_v2.MouthSadRight] = exp =>
        {
            float frown = (exp.Shapes[(int)UnifiedExpressions.MouthFrownRight].Weight + exp.Shapes[(int)UnifiedExpressions.MouthFrownLeft].Weight) / 2.0f;
            float stretch = exp.Shapes[(int)UnifiedExpressions.MouthStretchRight].Weight;
            return Math.Max(0, (frown > stretch ? frown : stretch) - GetTransformedShape(SRanipal_LipShape_v2.MouthSmileRight, exp));
        };
        table[(int)SRanipal_LipShape_v2.MouthSadLeft] = exp =>
        {
            float frown = (exp.Shapes[(int)UnifiedExpressions.MouthFrownRight].Weight + exp.Shapes[(int)UnifiedExpressions.MouthFrownLeft].Weight) / 2.0f;
            float stretch = exp.Shapes[(int)UnifiedExpressions.MouthStretchLeft].Weight;
            return Math.Max(0, (frown > stretch ? frown : stretch) - GetTransformedShape(SRanipal_LipShape_v2.MouthSmileLeft, exp));
        };
    }

    private static void PopulateCheekAndTongueShapes(Func<UnifiedTrackingData, float>[] table)
    {
        table[(int)SRanipal_LipShape_v2.CheekPuffLeft] = exp => exp.Shapes[(int)UnifiedExpressions.CheekPuffLeft].Weight;
        table[(int)SRanipal_LipShape_v2.CheekPuffRight] = exp => exp.Shapes[(int)UnifiedExpressions.CheekPuffRight].Weight;
        table[(int)SRanipal_LipShape_v2.CheekSuck] = exp => (exp.Shapes[(int)UnifiedExpressions.CheekSuckLeft].Weight + exp.Shapes[(int)UnifiedExpressions.CheekSuckRight].Weight) / 2.0f;

        table[(int)SRanipal_LipShape_v2.MouthUpperUpRight] = exp =>
            (float)Math.Max(0,
                exp.Shapes[(int)UnifiedExpressions.MouthUpperUpRight].Weight +
                ((1f - exp.Shapes[(int)UnifiedExpressions.LipPuckerUpperRight].Weight) * exp.Shapes[(int)UnifiedExpressions.LipFunnelUpperRight].Weight));
        table[(int)SRanipal_LipShape_v2.MouthUpperUpLeft] = exp =>
            (float)Math.Max(0,
                exp.Shapes[(int)UnifiedExpressions.MouthUpperUpLeft].Weight +
                ((1f - exp.Shapes[(int)UnifiedExpressions.LipPuckerUpperLeft].Weight) * exp.Shapes[(int)UnifiedExpressions.LipFunnelUpperLeft].Weight));
        table[(int)SRanipal_LipShape_v2.MouthLowerDownRight] = exp =>
            Math.Max(0,
                exp.Shapes[(int)UnifiedExpressions.MouthLowerDownRight].Weight +
                ((1f - exp.Shapes[(int)UnifiedExpressions.LipPuckerLowerRight].Weight) * exp.Shapes[(int)UnifiedExpressions.LipFunnelLowerRight].Weight));
        table[(int)SRanipal_LipShape_v2.MouthLowerDownLeft] = exp =>
            Math.Max(0,
                exp.Shapes[(int)UnifiedExpressions.MouthLowerDownLeft].Weight +
                ((1f - exp.Shapes[(int)UnifiedExpressions.LipPuckerLowerLeft].Weight) * exp.Shapes[(int)UnifiedExpressions.LipFunnelLowerLeft].Weight));

        table[(int)SRanipal_LipShape_v2.MouthUpperInside] = exp =>
            (float)Math.Max(0, (exp.Shapes[(int)UnifiedExpressions.LipSuckUpperLeft].Weight + exp.Shapes[(int)UnifiedExpressions.LipSuckUpperRight].Weight) / 2.0f);
        table[(int)SRanipal_LipShape_v2.MouthLowerInside] = exp =>
            (float)Math.Max(0, (exp.Shapes[(int)UnifiedExpressions.LipSuckLowerLeft].Weight + exp.Shapes[(int)UnifiedExpressions.LipSuckLowerRight].Weight) / 2.0f);

        table[(int)SRanipal_LipShape_v2.MouthLowerOverlay] = exp => exp.Shapes[(int)UnifiedExpressions.MouthRaiserLower].Weight;

        table[(int)SRanipal_LipShape_v2.TongueLongStep1] = exp => Math.Min(1f, exp.Shapes[(int)UnifiedExpressions.TongueOut].Weight * 2.0f);
        table[(int)SRanipal_LipShape_v2.TongueLongStep2] = exp => Math.Min(1f, Math.Max(0, (exp.Shapes[(int)UnifiedExpressions.TongueOut].Weight * 2.0f) - 1f));

        table[(int)SRanipal_LipShape_v2.TongueDown] = exp => exp.Shapes[(int)UnifiedExpressions.TongueDown].Weight;
        table[(int)SRanipal_LipShape_v2.TongueUp] = exp => exp.Shapes[(int)UnifiedExpressions.TongueUp].Weight;
        table[(int)SRanipal_LipShape_v2.TongueRight] = exp => exp.Shapes[(int)UnifiedExpressions.TongueRight].Weight;
        table[(int)SRanipal_LipShape_v2.TongueLeft] = exp => exp.Shapes[(int)UnifiedExpressions.TongueLeft].Weight;
        table[(int)SRanipal_LipShape_v2.TongueRoll] = exp => exp.Shapes[(int)UnifiedExpressions.TongueRoll].Weight;

        table[(int)SRanipal_LipShape_v2.TongueUpLeftMorph] = _ => 0.0f;
        table[(int)SRanipal_LipShape_v2.TongueUpRightMorph] = _ => 0.0f;
        table[(int)SRanipal_LipShape_v2.TongueDownLeftMorph] = _ => 0.0f;
        table[(int)SRanipal_LipShape_v2.TongueDownRightMorph] = _ => 0.0f;

        table[(int)SRanipal_LipShape_v2.Max] = _ => 0.0f;
    }

    public static float GetTransformedShape(SRanipal_LipShape_v2 sr_shape, UnifiedTrackingData expData) =>
        ShapeTable[(int)sr_shape].Invoke(expData);

    private static float GetSimpleShape(UnifiedTrackingData data, UnifiedSimpleExpressions expression) =>
        UnifiedSimplifier.Evaluate(expression, data);
}
