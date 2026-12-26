using System.IO;

namespace Widget.Services;

/// <summary>Daftar tugas dan jadwal pengingatnya. Setiap perubahan langsung disimpan. Hanya disentuh dari thread UI.</summary>
public sealed class TaskList(TimeProvider time, string path)
{
    public static readonly TimeSpan SnoozeTime = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan DoneStays = TimeSpan.FromHours(12); // Setelah itu yang selesai dibersihkan.

    private List<TaskItem> _items = [];
    private bool _isDamaged; // Berkasnya ada tetapi tidak terbaca, jadi jangan sampai tertimpa.

    /// <summary>Yang belum selesai lebih dulu, mulai dari tenggat terdekat.</summary>
    public IReadOnlyList<TaskItem> Items => _items;

    public DateTime Now => time.GetLocalNow().DateTime;

    /// <summary>Terjadi setiap kali daftarnya berubah.</summary>
    public event Action? Changed;

    /// <summary>Waktunya mengingatkan tugas ini.</summary>
    public event Action<TaskItem>? Reminding;

    public TaskItem? Find(Guid id) => _items.Find(item => item.Id == id);

    public void Load()
    {
        if (!File.Exists(path)) return;
        var saved = JsonFile.Read<List<TaskItem>>(path);
        _isDamaged = saved is null;
        _items = (saved ?? []).Where(item => item is not null && !string.IsNullOrWhiteSpace(item.Text)).DistinctBy(item => item.Id).ToList();
        Sort();
        Changed?.Invoke();
    }

    /// <summary>Menambahkan tugas baru, atau mengganti yang lama kalau Id-nya sudah ada.</summary>
    public void Put(TaskItem item)
    {
        var before = Find(item.Id);
        // Pengingat yang sudah disampaikan tidak diulang hanya karena teksnya diperbaiki.
        if (before is null || (before.Due, before.LeadMinutes, before.IsDone) != (item.Due, item.LeadMinutes, item.IsDone)) item = item.Schedule(Now);
        Replace(item);
        Save();
    }

    public void SetDone(Guid id, bool isDone)
    {
        if (Find(id) is { } item && item.IsDone != isDone) Put(item with { DoneAt = isDone ? Now : null });
    }

    public void Snooze(Guid id)
    {
        if (Find(id) is not { IsDone: false } item) return;
        Replace(item.Snooze(Now, SnoozeTime));
        Save();
    }

    public void Remove(Guid id)
    {
        if (_items.RemoveAll(item => item.Id == id) > 0) Save();
    }

    /// <summary>Dipanggil tiap detik. Pengingat yang terlewat, misalnya selama laptopnya mati, disampaikan sekarang.</summary>
    public void Tick()
    {
        var now = Now;
        var due = _items.Where(item => !item.IsDone && item.NextReminder <= now).ToList();
        var old = _items.RemoveAll(item => item.DoneAt < now - DoneStays);
        foreach (var item in due) Replace(item.Reminded(now));
        if (due.Count > 0 || old > 0) Save();
        foreach (var item in due) Reminding?.Invoke(item);
    }

    private void Replace(TaskItem item)
    {
        var index = _items.FindIndex(one => one.Id == item.Id);
        if (index < 0) _items.Add(item);
        else _items[index] = item;
    }

    private void Save()
    {
        Sort();
        if (_isDamaged) JsonFile.SetAside(path);
        _isDamaged = false;
        JsonFile.Write(path, _items);
        Changed?.Invoke();
    }

    // Pengurutannya mempertahankan urutan asal untuk yang tenggatnya sama atau tidak punya tenggat.
    private void Sort() => _items =
    [
        .. _items.Where(item => !item.IsDone).OrderBy(item => item.Due ?? DateTime.MaxValue),
        .. _items.Where(item => item.IsDone).OrderByDescending(item => item.DoneAt)
    ];
}
