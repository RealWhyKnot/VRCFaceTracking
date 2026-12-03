using VRCFaceTracking.Core.Params.Expressions;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

public sealed class CalibrationData
{
    public IReadOnlyList<CalibrationParameter> Shapes { get; set; } = CreateShapes();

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

    public void Clear()
    {
        Shapes = CreateShapes();
        EyeOpennessLeft = CreateEye("EyeOpennessLeft");
        EyeOpennessRight = CreateEye("EyeOpennessRight");
    }

    private static CalibrationParameter CreateEye(string name) => new() { Name = name };

    private static CalibrationParameter[] CreateShapes()
    {
        var shapes = new CalibrationParameter[(int)UnifiedExpressions.Max];
        for (int i = 0; i < shapes.Length; i++)
        {
            shapes[i] = new CalibrationParameter { Name = ((UnifiedExpressions)i).ToString() };
        }

        return shapes;
    }
}
