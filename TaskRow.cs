using System.ComponentModel;
using Widget.Services;

namespace Widget;

/// <summary>Satu baris di daftar tugas.</summary>
public sealed class TaskRow(Guid id) : INotifyPropertyChanged
{
    public Guid Id { get; } = id;

    public string Text { get; private set; } = "";

    public string Due { get; private set; } = "";

    public bool IsLate { get; private set; }

    public bool IsDone { get; private set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Show(TaskItem item, DateTime now)
    {
        var (due, isLate) = (item.IsDone ? "" : item.DescribeDue(now), item.IsLate(now));
        if ((item.Text, due, isLate, item.IsDone) == (Text, Due, IsLate, IsDone)) return;
        (Text, Due, IsLate, IsDone) = (item.Text, due, isLate, item.IsDone);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}
