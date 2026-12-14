using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ExplorerHelper.Models;
using ExplorerHelper.ViewModels;

namespace ExplorerHelper.Controls;

/// <summary>
/// Dating-app style triage: one file at a time as a swipeable card (drag, arrow keys, or the
/// big ✗/✓ buttons), plus a review screen showing both piles. Nothing touches the disk while
/// swiping — flags accumulate on the entries and the commit happens in one shot at the end
/// (via <see cref="MainViewModel.CommitTriage"/>).
/// </summary>
public partial class TriageView : UserControl
{
    private MainViewModel _vm = null!;
    private List<FileEntry> _deck = [];
    private int _index;

    /// <summary>Indexes of cards already acted on, for Backspace-rewind.</summary>
    private readonly Stack<int> _history = new();

    private bool _dragging;
    private bool _animating;
    private Point _dragStart;

    // The card's two preview panes: _front is on show, _back holds the next card, loaded
    // while hidden so advancing is a swap rather than a cold load.
    private PreviewPane _front = null!;
    private PreviewPane _back = null!;

    /// <summary>Raised when the overlay should close (Exit, Esc, or after a commit).</summary>
    public event EventHandler? CloseRequested;

    public static readonly DependencyProperty PileTileWidthProperty = DependencyProperty.Register(
        nameof(PileTileWidth), typeof(double), typeof(TriageView), new PropertyMetadata(150.0));

    public static readonly DependencyProperty PileThumbHeightProperty = DependencyProperty.Register(
        nameof(PileThumbHeight), typeof(double), typeof(TriageView), new PropertyMetadata(100.0));

    /// <summary>Width of one review-pile tile, set so the tiles fill the pile at any window size.</summary>
    public double PileTileWidth
    {
        get => (double)GetValue(PileTileWidthProperty);
        set => SetValue(PileTileWidthProperty, value);
    }

    /// <summary>Height of a pile tile's thumbnail, two thirds of its width.</summary>
    public double PileThumbHeight
    {
        get => (double)GetValue(PileThumbHeightProperty);
        set => SetValue(PileThumbHeightProperty, value);
    }

    public TriageView()
    {
        InitializeComponent();

        _front = CardPreviewA;
        _back = CardPreviewB;
        foreach (var pane in new[] { CardPreviewA, CardPreviewB })
        {
            // Swiping the card owns the mouse here, so a scrub slider can't coexist (issue #19).
            pane.EnableVideoTimeline = false;
            pane.ContentChanged += (s, _) =>
            {
                if (ReferenceEquals(s, _front))
                    FitCardToContent();
            };
        }
    }

    /// <summary>Releases every file handle both card panes hold (issue #1).</summary>
    private void ClearPreviews()
    {
        CardPreviewA.Clear();
        CardPreviewB.Clear();
    }

    /// <summary>
    /// Opens the overlay over the given view-model. The deck is a snapshot of the current
    /// (filtered, sorted) file list — folders never get cards. Starts at the first unmarked
    /// file so a resumed session picks up where it left off.
    /// </summary>
    public void Open(MainViewModel vm, bool startInReview = false)
    {
        _vm = vm;
        _deck = vm.Files.Where(f => !f.IsDirectory).ToList();
        _history.Clear();
        _index = _deck.FindIndex(f => f.Flag == TriageFlag.None);

        Visibility = Visibility.Visible;
        // Marks made in the list have no deck behind them, so the toolbar opens straight onto the
        // piles; "Back to deck" still works because the deck was snapshotted above either way.
        if (startInReview)
            ShowReviewState();
        else
            ShowDeckState();
        Focus();
    }

    /// <summary>
    /// User-initiated exit (Exit button or Esc). Leaving the deck no longer throws the marks away:
    /// they live in the session and follow you between folders (issue #43), so closing here is
    /// just putting the deck down. The toolbar pill keeps the pending count in view, and discarding
    /// is the explicit button next to it.
    /// </summary>
    private void RequestExit() => Close();

    private void Close()
    {
        ClearPreviews();
        Visibility = Visibility.Collapsed;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private FileEntry? Current => _index >= 0 && _index < _deck.Count ? _deck[_index] : null;

    // --- Deck state -------------------------------------------------------------------

    /// <summary>Shows the deck, landing on the current card or the done panel.</summary>
    private void ShowDeckState()
    {
        ReviewPanel.Visibility = Visibility.Collapsed;
        DeckPanel.Visibility = Visibility.Visible;

        // Past the end (or fresh open with everything already marked): jump to the first
        // unmarked card — review may have sent items back to the deck — else stay done.
        if (Current is null)
            _index = _deck.FindIndex(f => f.Flag == TriageFlag.None);

        if (Current is null)
            ShowDone();
        else
            ShowCard();
    }

    private void ShowCard()
    {
        DonePanel.Visibility = Visibility.Collapsed;
        Card.Visibility = Visibility.Visible;
        DeckButtons.Visibility = Visibility.Visible;

        ResetCardTransforms();

        var entry = Current!;
        ProgressText.Text = $"File {_index + 1} of {_deck.Count}";
        CardName.Text = entry.Name;
        CardDetail.Text = $"{entry.Extension} · {entry.SizeDisplay} · modified {entry.ModifiedDisplay}";

        if (ReferenceEquals(_back.Entry, entry))
        {
            // The next card was loaded out of sight: bring it forward and start it playing.
            (_front, _back) = (_back, _front);
            _front.Visibility = Visibility.Visible;
            _back.Visibility = Visibility.Hidden;
            _front.Activate();
        }
        else if (!ReferenceEquals(_front.Entry, entry))
        {
            _front.Show(entry);
        }
        FitCardToContent();

        var next = _index + 1 < _deck.Count ? _deck[_index + 1] : null;
        NextCardHint.Visibility = next is null ? Visibility.Collapsed : Visibility.Visible;
        NextCardThumb.Source = next?.Thumbnail;
        PreloadNext(next);
    }

    /// <summary>
    /// Loads the next card into the hidden pane once the current one has drawn, so the swipe
    /// after this one lands on a finished preview instead of a blank card filling in (the
    /// flicker you saw when triaging fast). A video opens paused and silent until it's in front.
    /// </summary>
    private void PreloadNext(FileEntry? next)
    {
        if (ReferenceEquals(_back.Entry, next))
            return;
        _back.Clear(); // the old front: let go of its file before the next one opens
        if (next is null)
            return;
        var back = _back;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            // Skip if the deck moved on (or the overlay closed) before this ran.
            if (ReferenceEquals(back, _back) && Visibility == Visibility.Visible
                && Current is { } current && _index + 1 < _deck.Count
                && ReferenceEquals(_deck[_index + 1], next) && !ReferenceEquals(current, next))
                back.Show(next, autoplay: false);
        });
    }

    /// <summary>
    /// A photo or a video gets the whole card area. A file shown as an icon and caption gets a
    /// card the size it would have in a modest window, centred, rather than a full-screen slab
    /// with a speck in the middle; its caption is in the pane, so the card's own is hidden.
    /// </summary>
    private void FitCardToContent()
    {
        var captionOnly = _front.IsCaptionOnly;
        Card.MaxWidth = captionOnly ? PreviewSizing.CompactCardMaxWidth : double.PositiveInfinity;
        Card.MaxHeight = captionOnly ? PreviewSizing.CompactCardMaxHeight : double.PositiveInfinity;
        NextCardHint.MaxWidth = captionOnly ? PreviewSizing.CompactCardMaxWidth - 64 : double.PositiveInfinity;
        NextCardHint.MaxHeight = captionOnly ? PreviewSizing.CompactCardMaxHeight : double.PositiveInfinity;
        CardCaption.Visibility = captionOnly ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowDone()
    {
        ClearPreviews();
        Card.Visibility = Visibility.Collapsed;
        NextCardHint.Visibility = Visibility.Collapsed;
        DeckButtons.Visibility = Visibility.Collapsed;
        DonePanel.Visibility = Visibility.Visible;

        ProgressText.Text = _deck.Count == 0 ? "No files to triage" : $"{_deck.Count} files reviewed";
        DoneSummary.Text = _deck.Count == 0
            ? "This folder has no files matching the current filters."
            : $"✓ {_vm.KeepCount} keep · ✗ {_vm.RejectCount} reject · {_vm.UnmarkedFileCount} unmarked";
    }

    private void Decide(TriageFlag flag)
    {
        if (_animating || Current is not { } entry)
            return;

        if (flag == TriageFlag.None)
        {
            Advance(); // skip: no mark, just move on
            return;
        }

        // Slam the stamp on, let it linger for a beat, then fly the card off screen and
        // mark/advance. The hold gives the stamp visual impact before the card leaves.
        _animating = true;
        var direction = flag == TriageFlag.Keep ? 1 : -1;
        var stamp = flag == TriageFlag.Keep ? KeepStamp : RejectStamp;
        var stampScale = flag == TriageFlag.Keep ? KeepStampScale : RejectStampScale;
        stamp.Opacity = 1;

        // Overshoot-and-settle "pop" so the stamp punches in rather than just appearing.
        var pop = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(200))
        {
            From = 1.6,
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.7 },
        };
        stampScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, pop);
        stampScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, pop);

        var hold = TimeSpan.FromMilliseconds(160);
        var distance = Math.Max(ActualWidth, 800);
        var duration = TimeSpan.FromMilliseconds(180);
        var slide = new DoubleAnimation(direction * distance, duration)
        {
            BeginTime = hold,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
        };
        slide.Completed += (_, _) =>
        {
            _animating = false;
            _vm.SetFlag(entry, flag);
            Advance();
        };
        CardRotate.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty,
            new DoubleAnimation(direction * 24, duration) { BeginTime = hold });
        Card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, duration) { BeginTime = hold });
        CardTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, slide);
    }

    private void Advance()
    {
        _history.Push(_index);
        _index++;
        if (Current is null)
            ShowDone();
        else
            ShowCard();
    }

    private void Rewind()
    {
        if (_animating || _history.Count == 0)
            return;
        _index = _history.Pop();
        _vm.SetFlag(_deck[_index], TriageFlag.None); // un-decide the card we're returning to
        ShowCard();
    }

    /// <summary>Clears any running/leftover animations and puts the card back at rest.</summary>
    private void ResetCardTransforms()
    {
        CardTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);
        CardTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
        CardRotate.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, null);
        Card.BeginAnimation(OpacityProperty, null);
        CardTranslate.X = 0;
        CardTranslate.Y = 0;
        CardRotate.Angle = 0;
        Card.Opacity = 1;
        KeepStampScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, null);
        KeepStampScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, null);
        RejectStampScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, null);
        RejectStampScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, null);
        KeepStamp.Opacity = 0;
        RejectStamp.Opacity = 0;
    }

    private void OpenCurrent()
    {
        if (Current is { } entry)
            Process.Start(new ProcessStartInfo(entry.FullPath) { UseShellExecute = true });
    }

    // --- Drag-to-swipe ----------------------------------------------------------------

    private double SwipeThreshold => Math.Max(Card.ActualWidth / 4, 80);

    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_animating || Current is null)
            return;
        _dragging = true;
        _dragStart = e.GetPosition(this);
        Card.CaptureMouse();
    }

    private void Card_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging)
            return;
        var pos = e.GetPosition(this);
        var dx = pos.X - _dragStart.X;
        var dy = pos.Y - _dragStart.Y;

        CardTranslate.X = dx;
        CardTranslate.Y = dy * 0.2; // a little vertical give, like the real thing
        CardRotate.Angle = dx / 20;

        var strength = Math.Min(Math.Abs(dx) / SwipeThreshold, 1.0);
        KeepStamp.Opacity = dx > 0 ? strength : 0;
        RejectStamp.Opacity = dx < 0 ? strength : 0;
    }

    private void Card_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging)
            return;
        _dragging = false;
        Card.ReleaseMouseCapture();

        var dx = CardTranslate.X;
        if (dx > SwipeThreshold)
            Decide(TriageFlag.Keep);
        else if (dx < -SwipeThreshold)
            Decide(TriageFlag.Reject);
        else
            SpringBack();
    }

    private void SpringBack()
    {
        var duration = TimeSpan.FromMilliseconds(250);
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 };
        CardTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty,
            new DoubleAnimation(0, duration) { EasingFunction = ease });
        CardTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new DoubleAnimation(0, duration) { EasingFunction = ease });
        CardRotate.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty,
            new DoubleAnimation(0, duration) { EasingFunction = ease });
        KeepStamp.Opacity = 0;
        RejectStamp.Opacity = 0;
    }

    // --- Keyboard ---------------------------------------------------------------------

    private void Root_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Arrow keys would otherwise move focus between the buttons — triage owns them.
        var inDeck = DeckPanel.Visibility == Visibility.Visible;
        switch (e.Key)
        {
            case Key.Escape:
                RequestExit();
                e.Handled = true;
                break;
            case Key.Left when inDeck:
                Decide(TriageFlag.Reject);
                e.Handled = true;
                break;
            case Key.Right when inDeck:
                Decide(TriageFlag.Keep);
                e.Handled = true;
                break;
            case Key.Down when inDeck:
                Decide(TriageFlag.None);
                e.Handled = true;
                break;
            case Key.Back when inDeck:
            case Key.Z when inDeck && (Keyboard.Modifiers & ModifierKeys.Control) != 0:
                Rewind();
                e.Handled = true;
                break;
            case Key.Enter when inDeck:
                OpenCurrent();
                e.Handled = true;
                break;
        }
    }

    // --- Buttons ----------------------------------------------------------------------

    private void Keep_Click(object sender, RoutedEventArgs e) => Decide(TriageFlag.Keep);
    private void Reject_Click(object sender, RoutedEventArgs e) => Decide(TriageFlag.Reject);
    private void Skip_Click(object sender, RoutedEventArgs e) => Decide(TriageFlag.None);
    private void Rewind_Click(object sender, RoutedEventArgs e) => Rewind();
    private void Exit_Click(object sender, RoutedEventArgs e) => RequestExit();

    // --- Review state -----------------------------------------------------------------

    private void Review_Click(object sender, RoutedEventArgs e) => ShowReviewState();

    private void BackToDeck_Click(object sender, RoutedEventArgs e) => ShowDeckState();

    private void ShowReviewState()
    {
        ClearPreviews(); // a playing video must not keep running under the review screen
        DeckPanel.Visibility = Visibility.Collapsed;
        ReviewPanel.Visibility = Visibility.Visible;
        RefreshReviewState();
    }

    private void RefreshReviewState()
    {
        UnmarkedStrip.Visibility = _vm.UnmarkedFileCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        UnmarkedText.Text = $"{_vm.UnmarkedFileCount} file(s) not decided yet — they stay untouched unless you keep going.";
        CommitButton.IsEnabled = _vm.KeepCount + _vm.RejectCount > 0;
        CommitButton.Content = $"Commit  (✗ {_vm.RejectCount} reject · ✓ {_vm.KeepCount} keep)";
    }

    private static FileEntry? EntryOf(object sender) =>
        (sender as FrameworkElement)?.DataContext as FileEntry;

    private void SwapPile_Click(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is { } entry)
        {
            _vm.SetFlag(entry, entry.Flag == TriageFlag.Keep ? TriageFlag.Reject : TriageFlag.Keep);
            RefreshReviewState();
        }
    }

    private void UnflagItem_Click(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is { } entry)
        {
            _vm.SetFlag(entry, TriageFlag.None);
            RefreshReviewState();
        }
    }

    private void PileItem_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && EntryOf(sender) is { } entry)
            Process.Start(new ProcessStartInfo(entry.FullPath) { UseShellExecute = true });
    }

    // --- Sizing -----------------------------------------------------------------------

    private bool? _compact;

    /// <summary>
    /// In a small window the deck gives its room to the card: smaller round buttons, tighter
    /// margins, and no shortcut line. At full size everything returns to the designed sizes.
    /// </summary>
    private void Root_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = PreviewSizing.IsCompactDeck(ActualWidth, ActualHeight);
        if (compact == _compact)
            return;
        _compact = compact;

        SizeRound(RejectButton, compact ? 52 : 68, compact ? 20 : 26);
        SizeRound(KeepButton, compact ? 52 : 68, compact ? 20 : 26);
        SizeRound(RewindButton, compact ? 38 : 48, compact ? 15 : 18);
        SizeRound(SkipButton, compact ? 38 : 48, compact ? 15 : 18);
        var gap = compact ? 12 : 20;
        RejectButton.Margin = KeepButton.Margin = SkipButton.Margin = new Thickness(gap, 0, 0, 0);
        ShortcutHint.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        DeckButtons.Margin = compact ? new Thickness(0, 6, 0, 8) : new Thickness(0, 10, 0, 12);
        CardArea.Margin = compact ? new Thickness(8, 0, 8, 0) : new Thickness(24, 4, 24, 4);
        Card.Margin = compact ? new Thickness(8, 6, 8, 6) : new Thickness(24, 12, 24, 12);
        NextCardHint.Margin = compact ? new Thickness(32, 20, 32, 0) : new Thickness(56, 32, 56, 0);

        static void SizeRound(Wpf.Ui.Controls.Button button, double size, double font)
        {
            button.Width = button.Height = size;
            button.CornerRadius = new CornerRadius(size / 2);
            button.FontSize = font;
        }
    }

    /// <summary>The KEEP and REJECT stamps scale with the card, so they never overrun a small one.</summary>
    private void Card_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var k = PreviewSizing.StampScale(Card.ActualWidth);
        KeepStamp.LayoutTransform = new ScaleTransform(k, k);
        RejectStamp.LayoutTransform = new ScaleTransform(k, k);
        KeepStamp.Margin = new Thickness(96 * k, 72 * k, 0, 0);
        RejectStamp.Margin = new Thickness(0, 72 * k, 96 * k, 0);
    }

    /// <summary>
    /// Sizes the pile tiles so they fill each pile edge to edge: more columns as the window
    /// grows, rather than a fixed 132 px column with the rest of the pile left empty.
    /// </summary>
    private void PileScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Both piles share one tile size so they line up. Leave room for the scrollbar.
        var available = Math.Min(KeepScroll.ActualWidth, RejectScroll.ActualWidth) - 18;
        var width = PreviewSizing.PileTileWidth(available);
        if (Math.Abs(width - PileTileWidth) < 0.5)
            return;
        PileTileWidth = width;
        PileThumbHeight = Math.Round(width * 2 / 3);
    }

    // --- Commit -----------------------------------------------------------------------

    private void Commit_Click(object sender, RoutedEventArgs e)
    {
        // The dialog, the handle release and the commit itself are shared with the toolbar's
        // pending-marks pill; the overlay only adds closing itself afterwards.
        TriageCommitFlow.Run(_vm, Window.GetWindow(this)!, ClearPreviews, Close);
    }
}
