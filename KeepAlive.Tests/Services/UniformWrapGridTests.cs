using KeepAlive.Core.Services;

namespace KeepAlive.Tests.Services;

/// <summary>
/// <see cref="UniformWrapGrid"/> の、列の数・全体の大きさ・位置を検証する。子の大きさは 50 × 20。
/// </summary>
public class UniformWrapGridTests
{
    [Theory]
    [InlineData(double.PositiveInfinity, 8, 3)] // 幅の決まりが無ければ、上限まで並べる
    [InlineData(1000, 8, 3)]
    [InlineData(166, 8, 3)] // ちょうど収まる幅 (50 × 3 + 8 × 2)
    [InlineData(165.999, 8, 3)] // 小数の誤差では列を減らさない
    [InlineData(165, 8, 2)]
    [InlineData(108, 8, 2)]
    [InlineData(107, 8, 1)]
    [InlineData(30, 8, 1)] // 1 つも収まらない幅
    [InlineData(0, 8, 1)]
    [InlineData(150, 0, 3)]
    [InlineData(149, 0, 2)]
    public void Columns_FitAvailableWidth(double width, double spacing, int columns)
    {
        // 5 つは、2 列でも 3 列でも割り切れない
        var grid = new UniformWrapGrid(width, 50, 20, count: 5, maxColumns: 3, spacing);

        var rows = (5 + columns - 1) / columns;
        Assert.Equal((columns, rows), (grid.Columns, grid.Rows));
        Assert.Equal((columns * 50) + ((columns - 1) * spacing), grid.Width);
        Assert.Equal((rows * 20) + ((rows - 1) * spacing), grid.Height);
        for (var i = 0; i < 5; i++)
            Assert.Equal((i % columns * (50 + spacing), i / columns * (20 + spacing)), grid.GetPosition(i));
    }

    [Fact]
    public void Positions_FillEachRowFromLeft()
    {
        // 6 つを 3 列と 2 列に並べた位置を、計算式ではなく値で確かめる
        var threeColumns = new UniformWrapGrid(166, 50, 20, count: 6, maxColumns: 3, spacing: 8);
        var twoColumns = new UniformWrapGrid(165, 50, 20, count: 6, maxColumns: 3, spacing: 8);

        Assert.Equal(
            [(0, 0), (58, 0), (116, 0), (0, 28), (58, 28), (116, 28)],
            Enumerable.Range(0, 6).Select(threeColumns.GetPosition));
        Assert.Equal(
            [(0, 0), (58, 0), (0, 28), (58, 28), (0, 56), (58, 56)],
            Enumerable.Range(0, 6).Select(twoColumns.GetPosition));
    }

    [Theory]
    [InlineData(6, 3, 2)]
    [InlineData(2, 2, 1)] // 子が上限より少なければ、子の数だけ並べる
    [InlineData(1, 1, 1)]
    public void Columns_DoNotExceedChildCount(int count, int columns, int rows)
    {
        var grid = new UniformWrapGrid(1000, 50, 20, count, maxColumns: 3, spacing: 8);

        Assert.Equal((columns, rows), (grid.Columns, grid.Rows));
    }

    [Fact]
    public void NoChildren_HasNoSize()
    {
        var grid = new UniformWrapGrid(200, 0, 0, count: 0, maxColumns: 3, spacing: 8);

        Assert.Equal((0d, 0d), (grid.Width, grid.Height));
    }

    [Fact]
    public void GetPosition_WithoutColumns_DoesNotDivideByZero()
    {
        // 子が無いときに計算したものと、一度も計算していないもの (既定値)
        var noChildren = new UniformWrapGrid(200, 50, 20, count: 0, maxColumns: 3, spacing: 8);
        var notCalculated = default(UniformWrapGrid);

        Assert.Equal((0d, 0d), noChildren.GetPosition(0));
        Assert.Equal((0d, 0d), noChildren.GetPosition(5));
        Assert.Equal((0d, 0d), notCalculated.GetPosition(5));
    }

    [Fact]
    public void ZeroCellWidthAndSpacing_DoesNotThrow()
    {
        var grid = new UniformWrapGrid(0, 0, 20, count: 5, maxColumns: 3, spacing: 0);

        Assert.Equal((3, 0d), (grid.Columns, grid.Width));
    }
}
