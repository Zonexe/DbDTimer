using System.Windows;
using System.Windows.Controls;
using DbDTimer.Core.Models;
using DbDTimer.Infrastructure.Capture;

namespace DbDTimer.App.Views;

/// <summary>Полупрозрачное окно для выделения области HUD мышью (учитывает DPI и несколько мониторов).</summary>
public partial class CalibrationWindow : Window
{
    private const int MinSelectionSize = 10;

    private System.Windows.Point _startPoint;
    private bool _isDragging;

    public CalibrationWindow()
    {
        InitializeComponent();

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
    }

    public HudRegion? SelectedRegion { get; private set; }

    protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _startPoint = e.GetPosition(OverlayCanvas);
        _isDragging = true;
        SelectionRect.Visibility = Visibility.Visible;
        UpdateSelectionRect(_startPoint, _startPoint);
        CaptureMouse();
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_isDragging)
        {
            return;
        }

        UpdateSelectionRect(_startPoint, e.GetPosition(OverlayCanvas));
    }

    protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        ReleaseMouseCapture();

        var endPoint = e.GetPosition(OverlayCanvas);
        double left = Math.Min(_startPoint.X, endPoint.X);
        double top = Math.Min(_startPoint.Y, endPoint.Y);
        double right = Math.Max(_startPoint.X, endPoint.X);
        double bottom = Math.Max(_startPoint.Y, endPoint.Y);

        // PointToScreen переводит DIP-координаты окна в физические пиксели виртуального экрана.
        System.Windows.Point screenTopLeft = PointToScreen(new System.Windows.Point(left, top));
        System.Windows.Point screenBottomRight = PointToScreen(new System.Windows.Point(right, bottom));

        int width = (int)Math.Round(screenBottomRight.X - screenTopLeft.X);
        int height = (int)Math.Round(screenBottomRight.Y - screenTopLeft.Y);

        if (width < MinSelectionSize || height < MinSelectionSize)
        {
            SelectionRect.Visibility = Visibility.Collapsed;
            return;
        }

        var (screenWidth, screenHeight) = ScreenRegionFrameSource.GetVirtualScreenSize();
        SelectedRegion = new HudRegion(
            (int)Math.Round(screenTopLeft.X),
            (int)Math.Round(screenTopLeft.Y),
            width,
            height,
            screenWidth,
            screenHeight);

        DialogResult = true;
        Close();
    }

    protected override void OnKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            DialogResult = false;
            Close();
        }
    }

    private void UpdateSelectionRect(System.Windows.Point a, System.Windows.Point b)
    {
        double x = Math.Min(a.X, b.X);
        double y = Math.Min(a.Y, b.Y);
        double width = Math.Abs(b.X - a.X);
        double height = Math.Abs(b.Y - a.Y);

        Canvas.SetLeft(SelectionRect, x);
        Canvas.SetTop(SelectionRect, y);
        SelectionRect.Width = width;
        SelectionRect.Height = height;
    }
}
