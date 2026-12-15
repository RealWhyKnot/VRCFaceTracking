using VRCFaceTracking.Core.Params.Expressions;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

public sealed class CalibrationData
{
    public IReadOnlyList<CalibrationParameter> Shapes
    {
        get;
        set => field = value is { Count: > 0 }
            ? [.. value.Take((int)UnifiedExpressions.Max).Select((shape, index) => shape ?? CreateShape(index))]
            : CreateShapes();
    } = CreateShapes();

    public CalibrationParameter EyeOpennessLeft
    {
        get;
        set => field = value ?? CreateEye("EyeOpennessLeft");
    } = CreateEye("EyeOpennessLeft");

    public CalibrationParameter EyeOpennessRight
    {
        get;
        set => field = value ?? CreateEye("EyeOpennessRight");
    } = CreateEye("EyeOpennessRight");

    internal IReadOnlyList<CalibrationParameter> GetTrackingShapes()
    {
        int count = Shapes.Count;
        if (count < (int)UnifiedExpressions.Max)
        {
            Shapes = [.. Shapes, .. Enumerable.Range(count, (int)UnifiedExpressions.Max - count).Select(CreateShape)];
        }

        return Shapes;
    }

    public void Clear()
    {
        Shapes = CreateShapes();
        EyeOpennessLeft = CreateEye("EyeOpennessLeft");
        EyeOpennessRight = CreateEye("EyeOpennessRight");
    }

    private static CalibrationParameter CreateEye(string name) => new() { Name = name };

    private static CalibrationParameter CreateShape(int index) => new() { Name = ((UnifiedExpressions)index).ToString() };

    private static CalibrationParameter[] CreateShapes()
    {
        var shapes = new CalibrationParameter[(int)UnifiedExpressions.Max];
        for (int i = 0; i < shapes.Length; i++)
        {
            shapes[i] = CreateShape(i);
        }

        return shapes;
    }
}
