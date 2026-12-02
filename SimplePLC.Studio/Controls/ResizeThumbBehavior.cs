using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Nodify;
using SimplePLC.Studio.ViewModels;

namespace SimplePLC.Studio.Controls;

/// <summary>
/// Hướng kéo giãn kích thước của cạnh hoặc góc trên Group Frame / Comment Note.
/// </summary>
public enum ResizeDirection
{
    Right,
    Bottom,
    Left,
    Top,
    BottomRight
}

/// <summary>
/// Attached behavior cho phép kéo giãn kích thước từ cả 4 cạnh (Trái, Phải, Trên, Dưới) và góc dưới phải của Group hoặc Comment.
/// Chặn PreviewMouseLeftButtonDown/Move/Up để Nodify.ItemContainer không giành thao tác kéo vị trí khối.
/// </summary>
public static class ResizeThumbBehavior
{
    private static Thumb? _activeThumb;
    private static Point _startScreenPos;
    private static double _startWidth;
    private static double _startHeight;
    private static Point _startLocation;

    /// <summary>
    /// Bật chế độ kéo giãn kích thước cho Thumb gắn vào GraphNodeViewModel (Group hoặc Comment).
    /// </summary>
    public static readonly DependencyProperty EnableNodeResizeProperty =
        DependencyProperty.RegisterAttached(
            "EnableNodeResize",
            typeof(bool),
            typeof(ResizeThumbBehavior),
            new PropertyMetadata(false, OnEnableNodeResizeChanged));

    /// <summary>
    /// Hướng kéo giãn của Thumb (mặc định BottomRight).
    /// </summary>
    public static readonly DependencyProperty DirectionProperty =
        DependencyProperty.RegisterAttached(
            "Direction",
            typeof(ResizeDirection),
            typeof(ResizeThumbBehavior),
            new PropertyMetadata(ResizeDirection.BottomRight));

    public static bool GetEnableNodeResize(DependencyObject obj) => (bool)obj.GetValue(EnableNodeResizeProperty);
    public static void SetEnableNodeResize(DependencyObject obj, bool value) => obj.SetValue(EnableNodeResizeProperty, value);

    public static ResizeDirection GetDirection(DependencyObject obj) => (ResizeDirection)obj.GetValue(DirectionProperty);
    public static void SetDirection(DependencyObject obj, ResizeDirection value) => obj.SetValue(DirectionProperty, value);

    private static void OnEnableNodeResizeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Thumb thumb) return;

        thumb.PreviewMouseLeftButtonDown -= OnPreviewMouseLeftButtonDown;
        thumb.PreviewMouseMove -= OnPreviewMouseMove;
        thumb.PreviewMouseLeftButtonUp -= OnPreviewMouseLeftButtonUp;
        thumb.LostMouseCapture -= OnLostMouseCapture;

        if ((bool)e.NewValue)
        {
            thumb.PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
            thumb.PreviewMouseMove += OnPreviewMouseMove;
            thumb.PreviewMouseLeftButtonUp += OnPreviewMouseLeftButtonUp;
            thumb.LostMouseCapture += OnLostMouseCapture;
        }
    }

    private static NodifyEditor? FindEditor(DependencyObject element)
    {
        for (var cur = element; cur != null; cur = VisualTreeHelper.GetParent(cur))
        {
            if (cur is NodifyEditor editor)
                return editor;
        }
        return null;
    }

    private static void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Thumb thumb) return;

        if (thumb.DataContext is GroupNodeViewModel group && !group.IsCollapsed)
        {
            _startWidth = group.Width;
            _startHeight = group.Height;
            _startLocation = group.Location;
        }
        else if (thumb.DataContext is CommentNodeViewModel comment)
        {
            _startWidth = comment.Width;
            _startHeight = comment.Height;
            _startLocation = comment.Location;
        }
        else
        {
            return;
        }

        _activeThumb = thumb;
        var editor = FindEditor(thumb);
        _startScreenPos = editor != null ? e.GetPosition(editor) : e.GetPosition(System.Windows.Application.Current?.MainWindow);
        thumb.CaptureMouse();
        e.Handled = true;
    }

    private static void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not Thumb thumb || !ReferenceEquals(_activeThumb, thumb) || !thumb.IsMouseCaptured)
            return;

        var editor = FindEditor(thumb);
        var currentPos = editor != null ? e.GetPosition(editor) : e.GetPosition(System.Windows.Application.Current?.MainWindow);
        double zoom = editor != null && editor.ViewportZoom > 0.05 ? editor.ViewportZoom : 1.0;

        double dx = (currentPos.X - _startScreenPos.X) / zoom;
        double dy = (currentPos.Y - _startScreenPos.Y) / zoom;
        var dir = GetDirection(thumb);

        if (thumb.DataContext is GroupNodeViewModel group && !group.IsCollapsed)
        {
            ApplyResize(dir, dx, dy, 260, 110,
                out double newW, out double newH, out Point newLoc);
            group.SuppressMemberMoveOnLocationChange = true;
            try
            {
                group.Location = newLoc;
                group.Width = newW;
                group.Height = newH;
            }
            finally
            {
                group.SuppressMemberMoveOnLocationChange = false;
            }
            e.Handled = true;
        }
        else if (thumb.DataContext is CommentNodeViewModel comment)
        {
            ApplyResize(dir, dx, dy, 160, 70,
                out double newW, out double newH, out Point newLoc);
            comment.Location = newLoc;
            comment.Width = newW;
            comment.Height = newH;
            e.Handled = true;
        }
    }

    private static void ApplyResize(
        ResizeDirection dir,
        double dx,
        double dy,
        double minW,
        double minH,
        out double newW,
        out double newH,
        out Point newLoc)
    {
        newW = _startWidth;
        newH = _startHeight;
        newLoc = _startLocation;

        switch (dir)
        {
            case ResizeDirection.Right:
                newW = Math.Max(minW, _startWidth + dx);
                break;
            case ResizeDirection.Bottom:
                newH = Math.Max(minH, _startHeight + dy);
                break;
            case ResizeDirection.BottomRight:
                newW = Math.Max(minW, _startWidth + dx);
                newH = Math.Max(minH, _startHeight + dy);
                break;
            case ResizeDirection.Left:
            {
                double clampedDx = Math.Min(dx, _startWidth - minW);
                newW = _startWidth - clampedDx;
                newLoc = new Point(_startLocation.X + clampedDx, _startLocation.Y);
                break;
            }
            case ResizeDirection.Top:
            {
                double clampedDy = Math.Min(dy, _startHeight - minH);
                newH = _startHeight - clampedDy;
                newLoc = new Point(_startLocation.X, _startLocation.Y + clampedDy);
                break;
            }
        }
    }

    private static void OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Thumb thumb || !ReferenceEquals(_activeThumb, thumb))
            return;

        _activeThumb = null;
        if (thumb.IsMouseCaptured)
        {
            thumb.ReleaseMouseCapture();
        }
        e.Handled = true;
    }

    private static void OnLostMouseCapture(object sender, MouseEventArgs e)
    {
        if (ReferenceEquals(_activeThumb, sender))
        {
            _activeThumb = null;
        }
    }
}
