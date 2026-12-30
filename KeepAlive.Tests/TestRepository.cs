namespace KeepAlive.Tests;

/// <summary>テストから参照できないファイル (画面の文言、文書、マニフェスト) を、リポジトリから直接読むための場所。</summary>
internal static class TestRepository
{
    /// <summary>リポジトリのルートからの相対パスを、フルパスにする。</summary>
    public static string GetPath(string relativePath) => Path.Combine(Root, relativePath);

    /// <summary>リポジトリのルート (テストの出力フォルダからさかのぼって、TetherKeeper.slnx のあるフォルダ)。</summary>
    private static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "TetherKeeper.slnx")))
                return directory.FullName;
        }

        throw new InvalidOperationException("TetherKeeper.slnx が見つかりません。");
    }
}
