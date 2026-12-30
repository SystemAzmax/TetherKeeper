using KeepAlive.Core.Services;
using Microsoft.Maui.Layouts;

namespace TetherKeeper.Views;

/// <summary>
/// 子をすべて、一番大きい子と同じ大きさにして左から並べるレイアウト。
/// 幅が足りなければ、子を縮めずに列の数を減らして次の段に送る。
/// </summary>
/// <remarks>
/// Grid は幅が足りないと列の数を変えずに子を縮め、ボタンの文字が切れる。FlexLayout は子の幅をそろえない。
/// 言語や画面の幅が変わっても文字が切れないよう、両方の性質を持たせた
/// (StoreReleaseKit の UniformWrapPanel を MAUI に合わせて作り直したもの)。
/// </remarks>
public sealed class UniformWrapLayout : Layout
{
    /// <summary>列の数の上限 (1 以上)。</summary>
    public static readonly BindableProperty MaxColumnsProperty = BindableProperty.Create(
        nameof(MaxColumns), typeof(int), typeof(UniformWrapLayout), int.MaxValue,
        validateValue: (_, value) => (int)value >= 1,
        propertyChanged: OnLayoutPropertyChanged);

    /// <summary>子と子の間隔 (横と縦で同じ)。端には付けない。</summary>
    public static readonly BindableProperty SpacingProperty = BindableProperty.Create(
        nameof(Spacing), typeof(double), typeof(UniformWrapLayout), 0d,
        validateValue: (_, value) => (double)value is >= 0 and < double.PositiveInfinity,
        propertyChanged: OnLayoutPropertyChanged);

    public int MaxColumns
    {
        get => (int)GetValue(MaxColumnsProperty);
        set => SetValue(MaxColumnsProperty, value);
    }

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    protected override ILayoutManager CreateLayoutManager() => new UniformWrapLayoutManager(this);

    private static void OnLayoutPropertyChanged(BindableObject bindable, object oldValue, object newValue) =>
        ((UniformWrapLayout)bindable).InvalidateMeasure();
}

/// <summary><see cref="UniformWrapLayout"/> の大きさを決め、子を並べる。</summary>
internal sealed class UniformWrapLayoutManager(UniformWrapLayout layout) : LayoutManager(layout)
{
    // 大きさを決めたときの値を、並べるときにも使う (計算し直すと、小数の誤差で列の数が変わることがあるため)
    private UniformWrapGrid _grid;

    public override Size Measure(double widthConstraint, double heightConstraint)
    {
        var padding = Layout.Padding;
        var availableWidth = Math.Max(0, widthConstraint - padding.HorizontalThickness);
        double cellWidth = 0;
        double cellHeight = 0;
        var count = 0;
        foreach (var child in VisibleChildren())
        {
            // 1 列でも収まらない幅のときだけ、その幅に縮める
            var size = child.Measure(availableWidth, double.PositiveInfinity);
            cellWidth = Math.Max(cellWidth, size.Width);
            cellHeight = Math.Max(cellHeight, size.Height);
            count++;
        }

        _grid = new UniformWrapGrid(availableWidth, cellWidth, cellHeight, count, layout.MaxColumns, layout.Spacing);
        return new Size(
            ResolveConstraints(widthConstraint, Layout.Width, _grid.Width + padding.HorizontalThickness, Layout.MinimumWidth, Layout.MaximumWidth),
            ResolveConstraints(heightConstraint, Layout.Height, _grid.Height + padding.VerticalThickness, Layout.MinimumHeight, Layout.MaximumHeight));
    }

    public override Size ArrangeChildren(Rect bounds)
    {
        // 測る前に並べることがある (大きさが 0 の場所では、MAUI が測るのを飛ばす)。そのときは、並べる大きさで測る
        if (_grid.Columns == 0)
            Measure(bounds.Width, bounds.Height);

        var padding = Layout.Padding;
        var index = 0;
        foreach (var child in VisibleChildren())
        {
            var (x, y) = _grid.GetPosition(index++);
            child.Arrange(new Rect(
                bounds.Left + padding.Left + x,
                bounds.Top + padding.Top + y,
                _grid.CellWidth,
                _grid.CellHeight));
        }

        return new Size(_grid.Width + padding.HorizontalThickness, _grid.Height + padding.VerticalThickness)
            .AdjustForFill(bounds, Layout);
    }

    private IEnumerable<IView> VisibleChildren() => Layout.Where(child => child.Visibility != Visibility.Collapsed);
}
