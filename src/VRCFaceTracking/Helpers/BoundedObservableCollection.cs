using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace VRCFaceTracking.Helpers;

internal sealed class BoundedObservableCollection<T> : ObservableCollection<T>
{
    private const int IncrementalBatchThreshold = 16;

    private static readonly PropertyChangedEventArgs CountChangedArgs = new(nameof(Count));
    private static readonly PropertyChangedEventArgs IndexerChangedArgs = new("Item[]");
    private static readonly NotifyCollectionChangedEventArgs ResetArgs = new(NotifyCollectionChangedAction.Reset);

    public BoundedObservableCollection(int capacity)
    {
        Capacity = capacity;
    }

    public int Capacity { get; }

    public void AddRange(IReadOnlyList<T> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        if (Count + items.Count <= Capacity && items.Count <= IncrementalBatchThreshold)
        {
            for (int i = 0; i < items.Count; i++)
            {
                Add(items[i]);
            }

            return;
        }

        if (items.Count >= Capacity)
        {
            ResetWith(items);
            return;
        }

        CheckReentrancy();
        int overflow = Count + items.Count - Capacity;
        if (overflow > 0)
        {
            if (Items is List<T> list)
            {
                list.RemoveRange(0, overflow);
            }
            else
            {
                for (int i = 0; i < overflow; i++)
                {
                    Items.RemoveAt(0);
                }
            }
        }

        for (int i = 0; i < items.Count; i++)
        {
            Items.Add(items[i]);
        }

        NotifyReset();
    }

    public void ResetWith(IReadOnlyList<T> items)
    {
        CheckReentrancy();
        Items.Clear();
        int start = Math.Max(0, items.Count - Capacity);
        for (int i = start; i < items.Count; i++)
        {
            Items.Add(items[i]);
        }

        NotifyReset();
    }

    protected override void InsertItem(int index, T item)
    {
        base.InsertItem(index, item);
        while (Count > Capacity)
        {
            RemoveAt(0);
        }
    }

    private void NotifyReset()
    {
        OnPropertyChanged(CountChangedArgs);
        OnPropertyChanged(IndexerChangedArgs);
        OnCollectionChanged(ResetArgs);
    }
}
