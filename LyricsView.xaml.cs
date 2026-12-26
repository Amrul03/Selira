using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Widget.Services;

namespace Widget;

/// <summary>Satu baris di daftar lirik. Baris yang punya waktu bisa diklik untuk melompat ke sana.</summary>
public sealed class LyricRow(LyricLine line, bool canJump) : INotifyPropertyChanged
{
    private static readonly PropertyChangedEventArgs CurrentChanged = new(nameof(IsCurrent));
    private bool _isCurrent;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Text { get; } = line.Text.Length > 0 ? line.Text : canJump ? "♪" : " ";

    public TimeSpan Time => line.Time;

    public bool CanJump => canJump;

    public bool IsCurrent
    {
        get => _isCurrent;
        set
        {
            if (_isCurrent == value) return;
            _isCurrent = value;
            PropertyChanged?.Invoke(this, CurrentChanged);
        }
    }
}

/// <summary>Lirik di dalam panel. Baris yang sedang dinyanyikan selalu dibawa ke tempat yang sama.</summary>
public partial class LyricsView : UserControl
{
    private const double CurrentLineAt = 0.33; // Di atas tengah, supaya baris berikutnya lebih banyak terlihat.
    private const int OffsetStepMs = 100;

    private static readonly CultureInfo Indonesian = CultureInfo.GetCultureInfo("id-ID");

    private readonly Spring _scroll;
    private readonly DispatcherTimer _followAgain;
    private LyricsService _lyrics = null!; // Keduanya diisi oleh Attach.
    private MediaService _media = null!;
    private IReadOnlyList<LyricRow> _rows = [];

    public LyricsView()
    {
        InitializeComponent();
        _scroll = new Spring(1, at => Scroller.ScrollToVerticalOffset(at[0]));
        // Setelah digulir sendiri, daftarnya dibiarkan sebentar sebelum kembali mengikuti lagunya.
        _followAgain = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _followAgain.Tick += (_, _) =>
        {
            _followAgain.Stop();
            ScrollToCurrent(animate: true);
        };
        IsVisibleChanged += (_, _) =>
        {
            _followAgain.Stop();
            if (IsVisible) Dispatcher.BeginInvoke(() => ScrollToCurrent(animate: false), DispatcherPriority.Loaded);
        };
    }

    public void Attach(LyricsService lyrics, MediaService media)
    {
        _lyrics = lyrics;
        _media = media;
        _lyrics.Changed += Refresh;
        _lyrics.LineChanged += ShowLine;
        _media.Moved += ShowLine; // Petunjuknya hilang begitu posisi lagunya diketahui.
        Refresh();
    }

    private void Refresh()
    {
        _followAgain.Stop();
        _scroll.Stop();
        var lyrics = _lyrics.Lyrics;
        var isSynced = lyrics is { IsSynced: true };
        _rows = lyrics?.Lines.Select(line => new LyricRow(line, isSynced)).ToList() ?? [];
        LineList.ItemsSource = _rows;
        Page.Margin = isSynced ? new Thickness(0, 56, 0, 140) : new Thickness(0, 30, 0, 30);
        SetVisible(Timing, isSynced);
        ShowOffset();
        MarkLine();

        NoticeText.Text = _lyrics.Status switch
        {
            LyricsStatus.Missing => "Lirik lagu ini belum ada di LRCLIB",
            LyricsStatus.Instrumental => "Lagu ini instrumental",
            LyricsStatus.Failed => "Lirik belum bisa dimuat",
            LyricsStatus.Ready => "",
            _ => "Mencari lirik…"
        };
        SetVisible(Notice, lyrics is null);
        SetVisible(Scroller, lyrics is not null);
        SetVisible(RetryButton, _lyrics.Status == LyricsStatus.Failed);
        Scroller.ScrollToTop();
        ScrollToCurrent(animate: false);
        Motion.Appear(lyrics is null ? Notice : Scroller, y: 14);
    }

    private void ShowLine()
    {
        MarkLine();
        if (!_followAgain.IsEnabled) ScrollToCurrent(animate: true);
    }

    private void MarkLine()
    {
        for (var i = 0; i < _rows.Count; i++) _rows[i].IsCurrent = i == _lyrics.Line;
        Hint.Text = _lyrics.Lyrics is { IsSynced: false } ? "Lirik tanpa penanda waktu. Gulir untuk membaca sisanya."
            : _media.Clock.Position is null ? "Klik baris yang sedang dinyanyikan supaya liriknya mengikuti lagu."
            : "";
        SetVisible(Hint, Hint.Text.Length > 0);
    }

    private void ScrollToCurrent(bool animate)
    {
        if (!IsVisible || _lyrics.Lyrics is not { IsSynced: true }) return;
        UpdateLayout(); // Letak barisnya belum diketahui kalau daftarnya baru saja diganti.
        if (LineList.ItemContainerGenerator.ContainerFromIndex(Math.Max(_lyrics.Line, 0)) is not FrameworkElement row) return;
        var middle = row.TranslatePoint(new Point(0, row.ActualHeight / 2), Page).Y + Page.Margin.Top;
        var target = Math.Clamp(middle - Scroller.ViewportHeight * CurrentLineAt, 0, Scroller.ScrollableHeight);
        if (!_scroll.IsMoving) _scroll.JumpTo(Scroller.VerticalOffset);
        if (animate) _scroll.MoveTo(Spring.Pace.Smooth, target);
        else _scroll.JumpTo(target);
    }

    private static void SetVisible(UIElement element, bool visible) =>
        element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    private void PauseFollowing()
    {
        _scroll.Stop();
        _followAgain.Stop();
        _followAgain.Start();
    }

    private void Scroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e) => PauseFollowing();

    private void Scroller_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End) PauseFollowing();
    }

    private void Line_Click(object sender, RoutedEventArgs e)
    {
        _followAgain.Stop();
        var position = ((LyricRow)((Button)sender).DataContext).Time - _lyrics.Offset;
        _ = _media.SeekAsync(position > TimeSpan.Zero ? position : TimeSpan.Zero);
    }

    private void Sooner_Click(object sender, RoutedEventArgs e) => ChangeOffset(OffsetStepMs);

    private void Later_Click(object sender, RoutedEventArgs e) => ChangeOffset(-OffsetStepMs);

    private void ChangeOffset(int milliseconds)
    {
        _lyrics.ChangeOffset(milliseconds);
        ShowOffset();
    }

    private void ShowOffset() => OffsetText.Text = _lyrics.Offset.TotalSeconds.ToString("+0.0;−0.0;0", Indonesian) + " dtk";

    private void Retry_Click(object sender, RoutedEventArgs e) => _lyrics.Retry();
}
