using TetherKeeper.Views;

namespace KeepAlive.Tests.Services;

/// <summary>
/// <see cref="UniformWrapLayout"/> を MAUI の計測と配置の入口から動かし、子が置かれる場所を検証する。
/// 列の数の計算は <see cref="UniformWrapGridTests"/> で確かめる。とくに書いていなければ、子は 50 × 20、間隔は 8、上限は 3 列。
/// </summary>
public class UniformWrapLayoutTests
{
    /// <summary>6 つを 3 列に並べたときの場所 (全体は 166 × 48)。</summary>
    private static readonly Rect[] ThreeColumns =
    [
        new(0, 0, 50, 20), new(58, 0, 50, 20), new(116, 0, 50, 20),
        new(0, 28, 50, 20), new(58, 28, 50, 20), new(116, 28, 50, 20),
    ];

    [Fact]
    public void MeasureAndArrange_PlacesChildrenInRows()
    {
        var layout = CreateLayout(6);

        Assert.Equal(new Size(166, 48), Measure(layout, 1000));
        Arrange(layout, new Rect(0, 0, 166, 48));

        Assert.Equal(ThreeColumns, GetFrames(layout));
    }

    [Fact]
    public void Arrange_WithoutMeasure_MeasuresWithBounds()
    {
        // MAUI は、使える大きさが 0 のときに計測を飛ばすが、配置は必ず呼ぶ
        var layout = CreateLayout(6);

        Arrange(layout, new Rect(0, 0, 166, 48));

        Assert.Equal(ThreeColumns, GetFrames(layout));
    }

    [Fact]
    public void Arrange_WithoutMeasure_FitsColumnsInBounds()
    {
        // 上限の 3 列ではなく、配置する幅に収まる 2 列になる
        var layout = CreateLayout(6);

        Arrange(layout, new Rect(0, 0, 108, 76));

        Assert.Equal(
            [
                new Rect(0, 0, 50, 20), new Rect(58, 0, 50, 20),
                new Rect(0, 28, 50, 20), new Rect(58, 28, 50, 20),
                new Rect(0, 56, 50, 20), new Rect(58, 56, 50, 20),
            ],
            GetFrames(layout));
    }

    [Fact]
    public void Arrange_SlightlyNarrowerThanMeasured_KeepsColumns()
    {
        // 画面の拡大率に合わせた丸めなどで、測ったときより少し狭い場所に配置されても、列の数を変えない
        var layout = CreateLayout(6);
        Measure(layout, 166);

        Arrange(layout, new Rect(0, 0, 165.5, 48));

        Assert.Equal(ThreeColumns, GetFrames(layout));
    }

    [Fact]
    public void Arrange_ChildrenAddedAfterEmptyMeasure_MeasuresWithBounds()
    {
        var layout = CreateLayout(0);
        Assert.Equal(Size.Zero, Measure(layout, 166));
        AddChildren(layout, 6);

        Arrange(layout, new Rect(0, 0, 166, 48));

        Assert.Equal(ThreeColumns, GetFrames(layout));
    }

    [Fact]
    public void Padding_IsAddedAroundChildren()
    {
        var layout = CreateLayout(6);
        layout.Padding = new Thickness(10, 20, 30, 40);

        Assert.Equal(new Size(206, 108), Measure(layout, 1000));
        Arrange(layout, new Rect(5, 7, 206, 108));

        // 配置する場所の左上 (5, 7) と、左と上の余白 (10, 20) だけずれる
        Assert.Equal(ThreeColumns.Select(frame => frame.Offset(15, 27)), GetFrames(layout));
    }

    [Theory]
    [InlineData(206, 166)] // 余白 40 を引いて、ちょうど 3 列
    [InlineData(205, 108)] // 余白を引くと 3 列に足りず、2 列
    public void Padding_ReducesWidthForColumns(double width, double contentWidth)
    {
        var layout = CreateLayout(6);
        layout.Padding = new Thickness(10, 0, 30, 0);

        Assert.Equal(contentWidth + 40, Measure(layout, width).Width);
    }

    [Fact]
    public void HiddenChildren_TakeNoPlace()
    {
        // 表示しない子は、場所を空けず、大きさも決めない (0 番目は、ほかの子より大きい)
        var layout = CreateLayout(0);
        layout.Add(new FixedSizeView(300, 200) { IsVisible = false });
        AddChildren(layout, 5);
        ((View)layout[3]).IsVisible = false;

        Assert.Equal(new Size(166, 48), Measure(layout, 1000));
        Arrange(layout, new Rect(0, 0, 166, 48));

        Assert.Equal(ThreeColumns.Take(4), GetFrames(layout));
    }

    [Fact]
    public void Children_GetSizeOfLargestChild()
    {
        // 幅と高さの一番大きい子が別でも、すべて 50 × 20 になる
        var layout = CreateLayout(0);
        layout.Add(new FixedSizeView(50, 10));
        layout.Add(new FixedSizeView(30, 20));
        layout.Add(new FixedSizeView(20, 5));

        Assert.Equal(new Size(166, 20), Measure(layout, 1000));
        Arrange(layout, new Rect(0, 0, 166, 20));

        Assert.Equal(ThreeColumns.Take(3), GetFrames(layout));
    }

    [Fact]
    public void WidthSmallerThanChild_ShrinksChildrenInOneColumn()
    {
        var layout = CreateLayout(2);

        Assert.Equal(new Size(30, 48), Measure(layout, 30));
        Arrange(layout, new Rect(0, 0, 30, 48));

        Assert.Equal([new Rect(0, 0, 30, 20), new Rect(0, 28, 30, 20)], GetFrames(layout));
    }

    private static UniformWrapLayout CreateLayout(int count)
    {
        var layout = new UniformWrapLayout { MaxColumns = 3, Spacing = 8 };
        AddChildren(layout, count);
        return layout;
    }

    private static void AddChildren(UniformWrapLayout layout, int count)
    {
        for (var i = 0; i < count; i++)
            layout.Add(new FixedSizeView(50, 20));
    }

    private static Size Measure(UniformWrapLayout layout, double width) =>
        ((ICrossPlatformLayout)layout).CrossPlatformMeasure(width, double.PositiveInfinity);

    private static void Arrange(UniformWrapLayout layout, Rect bounds) =>
        ((ICrossPlatformLayout)layout).CrossPlatformArrange(bounds);

    /// <summary>表示している子が置かれた場所。</summary>
    private static IEnumerable<Rect> GetFrames(UniformWrapLayout layout) =>
        layout.Where(child => child.Visibility == Visibility.Visible).Select(child => child.Frame);

    /// <summary>決まった大きさを返す子。使える幅が足りなければ、その幅に縮む。</summary>
    private sealed class FixedSizeView(double width, double height) : View
    {
        protected override Size MeasureOverride(double widthConstraint, double heightConstraint) =>
            new(Math.Min(width, widthConstraint), height);
    }
}
