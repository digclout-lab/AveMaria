namespace RustServerManager.Panel;

/// <summary>Останні 10 хвилин одного показника, по точці кожні 3 секунди.</summary>
public class History
{
    public const int Seconds = 3, Capacity = 200;
    readonly Lock _lock = new();
    readonly Queue<double> _points = new();

    public void Add(double value)
    {
        lock (_lock)
        {
            _points.Enqueue(Math.Round(value, 1));
            if (_points.Count > Capacity) _points.Dequeue();
        }
    }

    public double[] Points { get { lock (_lock) return [.. _points]; } }
}
