namespace KeepAlive.Core.Services;

/// <summary>
/// 子をすべて同じ大きさにして左から並べ、幅が足りなければ列の数を減らして次の段に送る並べ方の計算。
/// 画面の部品 (TetherKeeper の UniformWrapLayout) から使う。テストできるように、UI に依存しない計算だけを Core に分けている。
/// </summary>
public readonly record struct UniformWrapGrid
{
    /// <summary>列の数を決めるときに、足りなくても収まるとみなす幅。小数の誤差で列が減るのを防ぐ。</summary>
    private const double WidthTolerance = 0.01;

    /// <param name="availableWidth">使える幅。決まりが無ければ <see cref="double.PositiveInfinity"/>。</param>
    /// <param name="cellWidth">1 つの子の幅 (一番大きい子の幅)。</param>
    /// <param name="cellHeight">1 つの子の高さ (一番大きい子の高さ)。</param>
    /// <param name="count">子の数。</param>
    /// <param name="maxColumns">列の数の上限 (1 以上)。</param>
    /// <param name="spacing">子と子の間隔 (横と縦で同じ)。端には付けない。</param>
    public UniformWrapGrid(double availableWidth, double cellWidth, double cellHeight, int count, int maxColumns, double spacing)
    {
        CellWidth = cellWidth;
        CellHeight = cellHeight;
        Spacing = spacing;
        if (count <= 0)
            return;

        var columnLimit = Math.Clamp(maxColumns, 1, count);
        var pitch = cellWidth + spacing;
        Columns = pitch > 0
            ? (int)Math.Clamp(Math.Floor((availableWidth + spacing + WidthTolerance) / pitch), 1, columnLimit)
            : columnLimit; // 子の幅も間隔も 0 のとき。0 で割ると列の数が決まらない
        Rows = (count + Columns - 1) / Columns;
    }

    public double CellWidth { get; }

    public double CellHeight { get; }

    public double Spacing { get; }

    /// <summary>列の数。子が無ければ 0。</summary>
    public int Columns { get; }

    /// <summary>段の数。子が無ければ 0。</summary>
    public int Rows { get; }

    /// <summary>全体の幅。</summary>
    public double Width => TotalLength(Columns, CellWidth);

    /// <summary>全体の高さ。</summary>
    public double Height => TotalLength(Rows, CellHeight);

    /// <summary>
    /// <paramref name="index"/> 番目 (0 から) の子の、左上の位置。
    /// 子が無い (列の数が 0) ときは、0 で割らないよう、すべて左上の端とする。
    /// </summary>
    public (double X, double Y) GetPosition(int index) =>
        Columns == 0
            ? (0, 0)
            : (index % Columns * (CellWidth + Spacing), index / Columns * (CellHeight + Spacing));

    private double TotalLength(int cells, double cellLength) =>
        cells == 0 ? 0 : (cells * cellLength) + ((cells - 1) * Spacing);
}
