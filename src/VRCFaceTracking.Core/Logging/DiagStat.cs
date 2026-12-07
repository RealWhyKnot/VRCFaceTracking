namespace VRCFaceTracking.Core.Logging;

public sealed class DiagStat
{
    private readonly double[] _samples;
    private double[] _scratch = [];
    private int _count;
    private int _next;
    private double _sum;

    public DiagStat(int capacity = 4096)
    {
        _samples = new double[capacity];
    }

    public int Count
    {
        get; private set;
    }

    public double Max { get; private set; }

    public double Mean => Count == 0 ? 0 : _sum / Count;

    public void Add(double value)
    {
        Count++;
        _sum += value;
        if (value > Max)
        {
            Max = value;
        }

        _samples[_next] = value;
        _next = (_next + 1) % _samples.Length;
        if (_count < _samples.Length)
        {
            _count++;
        }
    }

    public (double p50, double p99) Percentiles()
    {
        if (_count == 0)
        {
            return (0, 0);
        }

        if (_scratch.Length < _count)
        {
            _scratch = new double[Math.Min(_samples.Length, Math.Max(_count, _scratch.Length * 2))];
        }

        Array.Copy(_samples, _scratch, _count);
        Array.Sort(_scratch, 0, _count);
        return (_scratch[_count / 2], _scratch[Math.Min(_count - 1, (int)(_count * 0.99))]);
    }

    public void Reset()
    {
        _count = 0;
        _next = 0;
        Max = 0;
        _sum = 0;
        Count = 0;
    }
}
